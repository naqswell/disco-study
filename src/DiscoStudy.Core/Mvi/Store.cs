using System;
using System.Collections.Generic;
using System.Threading;

namespace DiscoStudy.Core.Mvi
{
    /// <summary>Pure state transition: the next state from the current state and a message.</summary>
    public delegate TState Reducer<TState, in TMsg>(TState state, TMsg msg);

    /// <summary>
    /// What an executor can do while handling an intent or an action: read the current state,
    /// send a message to the reducer, forward an action back to the executor, or publish a
    /// one-off label. Safe to call from any thread.
    /// </summary>
    public interface IStoreContext<out TState, in TMsg, in TAction, in TLabel>
    {
        TState State { get; }

        /// <summary>Executor -> Message -> Reducer: the only way to change state (applied immediately).</summary>
        void Send(TMsg msg);

        /// <summary>Executor -> Action -> Store -> Executor: forwarded back to the action handler (never the reducer).</summary>
        void Forward(TAction action);

        /// <summary>Executor -> Label -> outside world: one-off side effect, not cached.</summary>
        void Publish(TLabel label);
    }

    /// <summary>A store: a single source of truth for state, fed with intents, observed by a view.</summary>
    public interface IStore<out TState, in TIntent, out TLabel> : IDisposable
    {
        TState State { get; }

        void Dispatch(TIntent intent);

        /// <summary>Subscribes to state changes. The current state is emitted immediately.</summary>
        IDisposable Observe(Action<TState> onState);

        /// <summary>Subscribes to one-off labels. Labels are not cached.</summary>
        IDisposable ObserveLabels(Action<TLabel> onLabel);
    }

    /// <summary>
    /// Minimal MVI store following MVIKotlin 4.x (arkivanov/MVIKotlin). Unidirectional data flow
    /// with separate channels:
    /// <code>
    ///   Intent  -> Executor -> Message -> Reducer -> State -> View
    ///   Executor -> Label -> side effect (ObserveLabels)
    ///   Executor -> Action -> Store -> Executor.action handler (Forward)
    /// </code>
    /// Messages only reach the reducer; actions only reach the executor's action handler (never
    /// the reducer); labels only reach label observers. Reducers are pure, executors own side effects.
    /// </summary>
    /// <remarks>
    /// <para>Like MVIKotlin on the main thread, everything is synchronous and re-entrant: a
    /// message sent with <c>context.Send</c> is reduced before the call returns, so the executor
    /// sees the new state right away; <c>Forward</c> runs the action handler immediately and
    /// <c>Publish</c> delivers labels immediately (through the <c>post</c> scheduler).</para>
    /// <para>MVIKotlin requires the main thread for all of this; this store keeps the same
    /// single-at-a-time ordering itself: <c>Dispatch</c>, <c>Send</c>, <c>Forward</c> and
    /// <c>Publish</c> are thread-safe and may be called from any thread (e.g. after an async call
    /// completes), serialised by one re-entrant lock.</para>
    /// <para>State and label observers are always invoked through <c>post</c>. The default is
    /// immediate (synchronous); the plugin passes a main-thread scheduler instead, so observers
    /// never touch Unity UI from a background thread.</para>
    /// </remarks>
    public sealed class Store<TState, TIntent, TAction, TMsg, TLabel> : IStore<TState, TIntent, TLabel>
    {
        private readonly object _gate = new object();
        private readonly Reducer<TState, TMsg> _reducer;
        private readonly Action<TIntent, IStoreContext<TState, TMsg, TAction, TLabel>>? _executeIntent;
        private readonly Action<TAction, IStoreContext<TState, TMsg, TAction, TLabel>>? _executeAction;
        private readonly Action<Action> _post;
        private readonly List<Action<TState>> _stateObservers = new List<Action<TState>>();
        private readonly List<Action<TLabel>> _labelObservers = new List<Action<TLabel>>();
        private readonly IStoreContext<TState, TMsg, TAction, TLabel> _context;

        private TState _state;
        private bool _disposed;

        public Store(
            TState initialState,
            Reducer<TState, TMsg> reducer,
            Action<TIntent, IStoreContext<TState, TMsg, TAction, TLabel>>? executeIntent = null,
            Action<TAction, IStoreContext<TState, TMsg, TAction, TLabel>>? executeAction = null,
            Action<Action>? post = null)
        {
            _state = initialState;
            _reducer = reducer ?? throw new ArgumentNullException(nameof(reducer));
            _executeIntent = executeIntent;
            _executeAction = executeAction;
            _post = post ?? (action => action());
            _context = new Context(this);
        }

        public TState State
        {
            get
            {
                lock (_gate)
                {
                    return _state;
                }
            }
        }

        /// <summary>View -> Store -> Executor: deliver an intent to the executor.</summary>
        public void Dispatch(TIntent intent)
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _executeIntent?.Invoke(intent, _context);
            }
        }

        public IDisposable Observe(Action<TState> onState)
        {
            if (onState == null)
            {
                throw new ArgumentNullException(nameof(onState));
            }

            lock (_gate)
            {
                if (_disposed)
                {
                    return Subscription.None;
                }

                _stateObservers.Add(onState);
                var current = _state;
                try
                {
                    _post(() => onState(current));
                }
                catch
                {
                    _stateObservers.Remove(onState);
                    throw;
                }
            }

            return new Subscription(() =>
            {
                lock (_gate)
                {
                    _stateObservers.Remove(onState);
                }
            });
        }

        public IDisposable ObserveLabels(Action<TLabel> onLabel)
        {
            if (onLabel == null)
            {
                throw new ArgumentNullException(nameof(onLabel));
            }

            lock (_gate)
            {
                if (_disposed)
                {
                    return Subscription.None;
                }

                _labelObservers.Add(onLabel);
            }

            return new Subscription(() =>
            {
                lock (_gate)
                {
                    _labelObservers.Remove(onLabel);
                }
            });
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _stateObservers.Clear();
                _labelObservers.Clear();
            }
        }

        /// <summary>Executor -> Message -> Reducer -> State -> observers (re-entrant, synchronous).</summary>
        private void SendMessage(TMsg msg)
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                var previous = _state;
                _state = _reducer(previous, msg);
                if (!EqualityComparer<TState>.Default.Equals(previous, _state))
                {
                    // Snapshot: an observer may subscribe or unsubscribe during its callback
                    // (inline post runs synchronously), which must not mutate the loop.
                    var state = _state;
                    var observers = _stateObservers.ToArray();
                    foreach (var observer in observers)
                    {
                        var target = observer;
                        _post(() => target(state));
                    }
                }
            }
        }

        /// <summary>Executor -> Action -> Store -> Executor.action handler (never the reducer).</summary>
        private void ForwardAction(TAction action)
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _executeAction?.Invoke(action, _context);
            }
        }

        /// <summary>Executor -> Label -> current label observers (one-off, not cached).</summary>
        private void Publish(TLabel label)
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                // Snapshot: a label observer may unsubscribe during its callback.
                var observers = _labelObservers.ToArray();
                foreach (var observer in observers)
                {
                    var target = observer;
                    _post(() => target(label));
                }
            }
        }

        private sealed class Context : IStoreContext<TState, TMsg, TAction, TLabel>
        {
            private readonly Store<TState, TIntent, TAction, TMsg, TLabel> _store;

            public Context(Store<TState, TIntent, TAction, TMsg, TLabel> store)
            {
                _store = store;
            }

            public TState State => _store.State;

            public void Send(TMsg msg) => _store.SendMessage(msg);

            public void Forward(TAction action) => _store.ForwardAction(action);

            public void Publish(TLabel label) => _store.Publish(label);
        }

        private sealed class Subscription : IDisposable
        {
            public static readonly Subscription None = new Subscription(null);

            private Action? _dispose;

            public Subscription(Action? dispose)
            {
                _dispose = dispose;
            }

            public void Dispose()
            {
                Interlocked.Exchange(ref _dispose, null)?.Invoke();
            }
        }
    }
}

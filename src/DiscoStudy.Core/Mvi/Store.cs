using System;
using System.Collections.Generic;
using System.Threading;

namespace DiscoStudy.Core.Mvi
{
    /// <summary>Pure state transition: the next state from the current state and an action.</summary>
    public delegate TState Reducer<TState, in TAction>(TState state, TAction action);

    /// <summary>
    /// What a side effect can do while handling an intent or an action: read the current
    /// state, send an action to the reducer, or publish a one-off label. Safe to call from
    /// any thread.
    /// </summary>
    public interface IStoreContext<out TState, in TAction, in TLabel>
    {
        TState State { get; }

        void Send(TAction action);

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
    /// Minimal MVI store in the spirit of MVIKotlin: unidirectional data flow
    /// (view -> intent -> executor -> action -> reducer -> state -> view), pure reducers
    /// and side effects handled by <c>executeIntent</c> / <c>executeAction</c>.
    /// </summary>
    /// <remarks>
    /// <para><c>Dispatch</c>, <c>context.Send</c> and <c>context.Publish</c> are thread-safe and may be
    /// called from any thread (e.g. after an async call completes). Events are processed one at a
    /// time in order.</para>
    /// <para>State and label observers are always invoked through <c>post</c>. The default is
    /// immediate (synchronous); the plugin passes a main-thread scheduler instead, so observers
    /// never touch Unity UI from a background thread.</para>
    /// </remarks>
    public sealed class Store<TState, TIntent, TAction, TLabel> : IStore<TState, TIntent, TLabel>
    {
        private readonly object _gate = new object();
        private readonly Reducer<TState, TAction> _reducer;
        private readonly Action<TIntent, IStoreContext<TState, TAction, TLabel>>? _executeIntent;
        private readonly Action<TAction, IStoreContext<TState, TAction, TLabel>>? _executeAction;
        private readonly Action<Action> _post;
        private readonly Queue<Event> _events = new Queue<Event>();
        private readonly List<Action<TState>> _stateObservers = new List<Action<TState>>();
        private readonly List<Action<TLabel>> _labelObservers = new List<Action<TLabel>>();
        private readonly IStoreContext<TState, TAction, TLabel> _context;

        private TState _state;
        private bool _draining;
        private bool _disposed;

        public Store(
            TState initialState,
            Reducer<TState, TAction> reducer,
            Action<TIntent, IStoreContext<TState, TAction, TLabel>>? executeIntent = null,
            Action<TAction, IStoreContext<TState, TAction, TLabel>>? executeAction = null,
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

        public void Dispatch(TIntent intent)
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _events.Enqueue(Event.ForIntent(intent));
            }

            Drain();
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
                _post(() => onState(current));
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
                _events.Clear();
                _stateObservers.Clear();
                _labelObservers.Clear();
            }
        }

        private void Send(TAction action)
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _events.Enqueue(Event.ForAction(action));
            }

            Drain();
        }

        private void Publish(TLabel label)
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                foreach (var observer in _labelObservers)
                {
                    var target = observer;
                    _post(() => target(label));
                }
            }
        }

        private void Drain()
        {
            lock (_gate)
            {
                if (_draining || _disposed)
                {
                    return;
                }

                _draining = true;
                try
                {
                    while (_events.Count > 0 && !_disposed)
                    {
                        var next = _events.Dequeue();
                        if (next.IsAction)
                        {
                            ExecuteAction(next.Action);
                        }
                        else
                        {
                            _executeIntent?.Invoke(next.Intent, _context);
                        }
                    }
                }
                finally
                {
                    _draining = false;
                }
            }
        }

        private void ExecuteAction(TAction action)
        {
            _executeAction?.Invoke(action, _context);

            var previous = _state;
            _state = _reducer(previous, action);
            if (!EqualityComparer<TState>.Default.Equals(previous, _state))
            {
                foreach (var observer in _stateObservers)
                {
                    var target = observer;
                    var state = _state;
                    _post(() => target(state));
                }
            }
        }

        private readonly struct Event
        {
            private Event(TIntent intent, TAction action, bool isAction)
            {
                Intent = intent;
                Action = action;
                IsAction = isAction;
            }

            public TIntent Intent { get; }

            public TAction Action { get; }

            public bool IsAction { get; }

            public static Event ForIntent(TIntent intent) => new Event(intent, default!, false);

            public static Event ForAction(TAction action) => new Event(default!, action, true);
        }

        private sealed class Context : IStoreContext<TState, TAction, TLabel>
        {
            private readonly Store<TState, TIntent, TAction, TLabel> _store;

            public Context(Store<TState, TIntent, TAction, TLabel> store)
            {
                _store = store;
            }

            public TState State => _store.State;

            public void Send(TAction action) => _store.Send(action);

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

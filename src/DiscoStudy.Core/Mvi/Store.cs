using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace DiscoStudy.Core.Mvi
{
    /// <summary>Pure state transition: the next state from the current state and a message.</summary>
    public delegate TState Reducer<TState, in TMsg>(TState state, TMsg msg);

    /// <summary>
    /// What an executor can do while handling an intent or an action: read the current
    /// state, send a message to the reducer, forward an action back to the executor, or
    /// publish a one-off label. Safe to call from any thread.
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

        /// <summary>
        /// Runs <paramref name="body"/> under the store lock with the current state, so an async
        /// executor can check the state, apply side effects and send its message atomically with
        /// respect to other dispatches and completions. Returns false without running the body
        /// when the store is disposed. The body must not block.
        /// </summary>
        bool Synchronized(Func<TState, bool> body);
    }

    /// <summary>A store: a single source of truth for state, fed with intents, observed by a view.</summary>
    public interface IStore<out TState, in TIntent, out TLabel> : IDisposable
    {
        TState State { get; }

        void Dispatch(TIntent intent);

        /// <summary>Subscribes to state changes. The current state is emitted immediately through <c>post</c>.</summary>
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
    /// <para>Like MVIKotlin on the main thread, state changes are synchronous and re-entrant: a
    /// message sent with <c>context.Send</c> is reduced before the call returns, so the executor
    /// sees the new state right away; <c>Forward</c> runs the action handler immediately. Observer
    /// notifications and labels are queued in emission order and delivered through a single
    /// <c>post</c> drain: when <c>post</c> runs inline they arrive immediately; when it queues
    /// them (background thread in the plugin) they arrive on the next drain. Re-entrant
    /// notifications triggered from an observer are appended and delivered after the current
    /// notification, so observers never see an older state or label after a newer one.</para>
    /// <para>MVIKotlin requires the main thread for all of this; this store keeps the same
    /// single-at-a-time ordering itself: <c>Dispatch</c>, <c>Send</c>, <c>Forward</c>,
    /// <c>Publish</c> and <c>Synchronized</c> are serialised by one re-entrant lock and may be
    /// called from any thread (e.g. after an async call completes). Observer callbacks are never
    /// invoked off the thread that runs <c>post</c>.</para>
    /// <para>An observer exception does not stop the other observers or the notification queue
    /// from being drained. If no <c>onObserverError</c> handler was supplied, the first exception
    /// is rethrown after the current drain; the plugin supplies a handler that logs it, so a view
    /// error never interrupts the executor half-way.</para>
    /// </remarks>
    public sealed class Store<TState, TIntent, TAction, TMsg, TLabel> : IStore<TState, TIntent, TLabel>
    {
        private readonly object _gate = new object();
        private readonly Reducer<TState, TMsg> _reducer;
        private readonly Action<TIntent, IStoreContext<TState, TMsg, TAction, TLabel>>? _executeIntent;
        private readonly Action<TAction, IStoreContext<TState, TMsg, TAction, TLabel>>? _executeAction;
        private readonly Action<Action> _post;
        private readonly Action<Exception>? _onObserverError;
        private readonly List<StateObserver> _stateObservers = new List<StateObserver>();
        private readonly List<LabelObserver> _labelObservers = new List<LabelObserver>();
        private readonly Queue<Notification> _notifications = new Queue<Notification>();
        private readonly IStoreContext<TState, TMsg, TAction, TLabel> _context;

        private TState _state;
        private bool _drainingNotifications;
        private bool _disposed;

        public Store(
            TState initialState,
            Reducer<TState, TMsg> reducer,
            Action<TIntent, IStoreContext<TState, TMsg, TAction, TLabel>>? executeIntent = null,
            Action<TAction, IStoreContext<TState, TMsg, TAction, TLabel>>? executeAction = null,
            Action<Action>? post = null,
            Action<Exception>? onObserverError = null)
        {
            _state = initialState;
            _reducer = reducer ?? throw new ArgumentNullException(nameof(reducer));
            _executeIntent = executeIntent;
            _executeAction = executeAction;
            _post = post ?? (action => action());
            _onObserverError = onObserverError;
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

            var entry = new StateObserver(onState);
            lock (_gate)
            {
                if (_disposed)
                {
                    return Subscription.None;
                }

                _stateObservers.Add(entry);
                var current = _state;
                try
                {
                    _post(() =>
                    {
                        lock (_gate)
                        {
                            if (_disposed || !entry.Active)
                            {
                                return;
                            }

                            var error = InvokeObserver(() => onState(current));
                            if (error != null)
                            {
                                ExceptionDispatchInfo.Capture(error).Throw();
                            }
                        }
                    });
                }
                catch
                {
                    entry.Active = false;
                    _stateObservers.Remove(entry);
                    throw;
                }
            }

            return new Subscription(() =>
            {
                lock (_gate)
                {
                    entry.Active = false;
                    _stateObservers.Remove(entry);
                }
            });
        }

        public IDisposable ObserveLabels(Action<TLabel> onLabel)
        {
            if (onLabel == null)
            {
                throw new ArgumentNullException(nameof(onLabel));
            }

            var entry = new LabelObserver(onLabel);
            lock (_gate)
            {
                if (_disposed)
                {
                    return Subscription.None;
                }

                _labelObservers.Add(entry);
            }

            return new Subscription(() =>
            {
                lock (_gate)
                {
                    entry.Active = false;
                    _labelObservers.Remove(entry);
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
                _notifications.Clear();
                foreach (var observer in _stateObservers)
                {
                    observer.Active = false;
                }

                foreach (var observer in _labelObservers)
                {
                    observer.Active = false;
                }

                _stateObservers.Clear();
                _labelObservers.Clear();
            }
        }

        public bool Synchronized(Func<TState, bool> body)
        {
            if (body == null)
            {
                throw new ArgumentNullException(nameof(body));
            }

            lock (_gate)
            {
                if (_disposed)
                {
                    return false;
                }

                return body(_state);
            }
        }

        /// <summary>Executor -> Message -> Reducer -> State -> queued observers (re-entrant, synchronous).</summary>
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
                    if (_stateObservers.Count > 0)
                    {
                        _notifications.Enqueue(Notification.ForState(_state, _stateObservers.ToArray()));
                        PostDrain();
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

                if (_labelObservers.Count > 0)
                {
                    _notifications.Enqueue(Notification.ForLabel(label, _labelObservers.ToArray()));
                    PostDrain();
                }
            }
        }

        private void PostDrain()
        {
            _post(DrainNotifications);
        }

        /// <summary>
        /// Delivers queued state/label notifications in emission order. Re-entrant calls (an
        /// observer dispatching or publishing) only append to the queue; the active drain picks
        /// them up after the current notification has reached every observer.
        /// </summary>
        private void DrainNotifications()
        {
            lock (_gate)
            {
                if (_drainingNotifications)
                {
                    return;
                }

                if (_disposed)
                {
                    _notifications.Clear();
                    return;
                }

                _drainingNotifications = true;
                Exception? firstError = null;
                try
                {
                    while (_notifications.Count > 0)
                    {
                        if (_disposed)
                        {
                            _notifications.Clear();
                            break;
                        }

                        var next = _notifications.Dequeue();
                        if (next.Kind == NotificationKind.State)
                        {
                            NotifyState(next, ref firstError);
                        }
                        else
                        {
                            NotifyLabel(next, ref firstError);
                        }
                    }
                }
                finally
                {
                    _drainingNotifications = false;
                }

                if (firstError != null)
                {
                    ExceptionDispatchInfo.Capture(firstError).Throw();
                }
            }
        }

        private void NotifyState(Notification notification, ref Exception? firstError)
        {
            var observers = notification.StateObservers!;
            foreach (var observer in observers)
            {
                if (_disposed)
                {
                    _notifications.Clear();
                    return;
                }

                if (!observer.Active)
                {
                    continue;
                }

                var error = InvokeObserver(() => observer.Callback(notification.State));
                if (error != null && firstError == null)
                {
                    firstError = error;
                }
            }
        }

        private void NotifyLabel(Notification notification, ref Exception? firstError)
        {
            var observers = notification.LabelObservers!;
            foreach (var observer in observers)
            {
                if (_disposed)
                {
                    _notifications.Clear();
                    return;
                }

                if (!observer.Active)
                {
                    continue;
                }

                var error = InvokeObserver(() => observer.Callback(notification.Label));
                if (error != null && firstError == null)
                {
                    firstError = error;
                }
            }
        }

        private Exception? InvokeObserver(Action callback)
        {
            try
            {
                callback();
                return null;
            }
            catch (Exception e)
            {
                if (_onObserverError != null)
                {
                    try
                    {
                        _onObserverError(e);
                    }
                    catch
                    {
                        // An error reporter must never break observer notification.
                    }

                    return null;
                }

                return e;
            }
        }

        private enum NotificationKind
        {
            State,
            Label,
        }

        private readonly struct Notification
        {
            private Notification(
                NotificationKind kind,
                TState state,
                TLabel label,
                StateObserver[]? stateObservers,
                LabelObserver[]? labelObservers)
            {
                Kind = kind;
                State = state;
                Label = label;
                StateObservers = stateObservers;
                LabelObservers = labelObservers;
            }

            public NotificationKind Kind { get; }

            public TState State { get; }

            public TLabel Label { get; }

            public StateObserver[]? StateObservers { get; }

            public LabelObserver[]? LabelObservers { get; }

            public static Notification ForState(TState state, StateObserver[] observers) =>
                new Notification(NotificationKind.State, state, default!, observers, null);

            public static Notification ForLabel(TLabel label, LabelObserver[] observers) =>
                new Notification(NotificationKind.Label, default!, label, null, observers);
        }

        private sealed class StateObserver
        {
            public StateObserver(Action<TState> callback)
            {
                Callback = callback;
            }

            public Action<TState> Callback { get; }

            public bool Active { get; set; } = true;
        }

        private sealed class LabelObserver
        {
            public LabelObserver(Action<TLabel> callback)
            {
                Callback = callback;
            }

            public Action<TLabel> Callback { get; }

            public bool Active { get; set; } = true;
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

            public bool Synchronized(Func<TState, bool> body) => _store.Synchronized(body);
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

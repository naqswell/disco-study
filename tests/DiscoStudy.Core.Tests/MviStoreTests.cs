using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DiscoStudy.Core.Mvi;
using Xunit;

namespace DiscoStudy.Core.Tests
{
    /// <summary>Tests for the generic MVI store (Intent -> Executor -> Message -> Reducer; Action; Label).</summary>
    public class MviStoreTests
    {
        private sealed class Add
        {
            public Add(int amount)
            {
                Amount = amount;
            }

            public int Amount { get; }
        }

        private sealed class Kick
        {
        }

        private static void DrainQueue(Queue<Action> queue)
        {
            while (queue.Count > 0)
            {
                queue.Dequeue()();
            }
        }

        private static async Task CompleteAsync(IStoreContext<int, int, int, string> context, Task<int> result)
        {
            var value = await result.ConfigureAwait(false);
            context.Send(value);
            context.Publish("done:" + value);
        }

        [Fact]
        public void Intent_goes_to_executor_then_message_goes_to_reducer_and_observers_get_state()
        {
            using var store = new Store<int, Add, Add, Add, string>(
                0,
                (state, msg) => state + msg.Amount,
                (intent, context) => context.Send(new Add(intent.Amount)));

            var states = new List<int>();
            using var subscription = store.Observe(states.Add);

            Assert.Equal(0, store.State);
            Assert.Equal(new[] { 0 }, states);

            store.Dispatch(new Add(2));
            store.Dispatch(new Add(3));

            Assert.Equal(5, store.State);
            Assert.Equal(new[] { 0, 2, 5 }, states);
        }

        [Fact]
        public void Disposing_a_subscription_stops_notifications()
        {
            using var store = new Store<int, Add, Add, Add, string>(
                0,
                (state, msg) => state + msg.Amount,
                (intent, context) => context.Send(new Add(intent.Amount)));

            var states = new List<int>();
            var subscription = store.Observe(states.Add);

            store.Dispatch(new Add(2));
            subscription.Dispose();
            store.Dispatch(new Add(3));

            Assert.Equal(5, store.State);
            Assert.Equal(new[] { 0, 2 }, states);
        }

        [Fact]
        public void Messages_reach_only_the_reducer_and_never_the_action_handler()
        {
            var handled = new List<int>();
            using var store = new Store<int, Add, Add, Add, string>(
                0,
                (state, msg) => state + msg.Amount,
                (intent, context) => context.Send(new Add(intent.Amount * 10)),
                (action, context) => handled.Add(action.Amount));

            var states = new List<int>();
            store.Observe(states.Add);

            store.Dispatch(new Add(2));

            Assert.Empty(handled); // Send(msg) is the message channel: reducer only
            Assert.Equal(20, store.State);
            Assert.Equal(new[] { 0, 20 }, states);
        }

        [Fact]
        public void Forwarded_actions_reach_only_the_executor_action_handler_which_then_sends_messages()
        {
            var handled = new List<int>();
            using var store = new Store<int, Add, Add, Add, string>(
                0,
                (state, msg) => state + msg.Amount,
                (intent, context) => context.Forward(new Add(intent.Amount * 10)),
                (action, context) =>
                {
                    handled.Add(action.Amount);
                    if (action.Amount == 20)
                    {
                        context.Send(new Add(action.Amount));
                        context.Send(new Add(1));
                    }
                });

            var states = new List<int>();
            store.Observe(states.Add);

            store.Dispatch(new Add(2));

            // Forward(20) -> executeAction(20) -> Send(20), Send(1) -> reducer.
            // The two messages never go back through executeAction.
            Assert.Equal(new[] { 20 }, handled);
            Assert.Equal(21, store.State);
            Assert.Equal(new[] { 0, 20, 21 }, states);
        }

        [Fact]
        public void Labels_reach_only_current_observers()
        {
            using var store = new Store<int, Kick, int, int, string>(
                0,
                (state, msg) => state,
                (intent, context) => context.Publish("ping"));

            var labels = new List<string>();

            store.Dispatch(new Kick());
            var subscription = store.ObserveLabels(labels.Add);
            store.Dispatch(new Kick());
            subscription.Dispose();
            store.Dispatch(new Kick());

            Assert.Equal(new[] { "ping" }, labels);
        }

        [Fact]
        public async Task Background_messages_are_processed_and_callbacks_are_posted_through_the_scheduler()
        {
            var queue = new Queue<Action>();
            var states = new List<int>();
            var labels = new List<string>();
            var completion = new TaskCompletionSource<int>();
            Task? sideEffect = null;

            using var store = new Store<int, Kick, int, int, string>(
                0,
                (state, msg) => state + msg,
                (intent, context) => sideEffect = CompleteAsync(context, completion.Task),
                null,
                queue.Enqueue);

            store.Observe(states.Add);
            store.ObserveLabels(labels.Add);
            Assert.Empty(states);
            DrainQueue(queue);
            Assert.Equal(new[] { 0 }, states);

            store.Dispatch(new Kick());
            Assert.NotNull(sideEffect);
            Assert.Equal(0, store.State);

            await Task.Run(() => completion.SetResult(5));
            await sideEffect!;

            Assert.Equal(5, store.State);
            Assert.Equal(new[] { 0 }, states);
            Assert.Empty(labels);

            DrainQueue(queue);
            Assert.Equal(new[] { 0, 5 }, states);
            Assert.Equal(new[] { "done:5" }, labels);
        }

        [Fact]
        public async Task Dispatch_is_thread_safe()
        {
            using var store = new Store<int, Add, Add, Add, string>(
                0,
                (state, msg) => state + msg.Amount,
                (intent, context) => context.Send(intent));

            var workers = new Task[4];
            for (var i = 0; i < workers.Length; i++)
            {
                workers[i] = Task.Run(() =>
                {
                    for (var n = 0; n < 500; n++)
                    {
                        store.Dispatch(new Add(1));
                    }
                });
            }

            await Task.WhenAll(workers);

            Assert.Equal(2000, store.State);
        }

        [Fact]
        public void State_observer_can_unsubscribe_during_notification()
        {
            using var store = new Store<int, Add, Add, Add, string>(
                0,
                (state, msg) => state + msg.Amount,
                (intent, context) => context.Send(intent));

            var states = new List<int>();
            IDisposable? subscription = null;
            subscription = store.Observe(state =>
            {
                states.Add(state);
                if (state == 1)
                {
                    subscription?.Dispose();
                }
            });

            store.Dispatch(new Add(1));
            store.Dispatch(new Add(1));

            Assert.Equal(new[] { 0, 1 }, states);
        }

        [Fact]
        public void State_observer_can_subscribe_during_notification()
        {
            using var store = new Store<int, Add, Add, Add, string>(
                0,
                (state, msg) => state + msg.Amount,
                (intent, context) => context.Send(intent));

            var first = new List<int>();
            var second = new List<int>();
            IDisposable? secondSubscription = null;
            store.Observe(state =>
            {
                first.Add(state);
                if (state == 1 && secondSubscription == null)
                {
                    secondSubscription = store.Observe(second.Add);
                }
            });

            store.Dispatch(new Add(1));
            store.Dispatch(new Add(1));

            Assert.Equal(new[] { 0, 1, 2 }, first);
            Assert.Equal(new[] { 1, 2 }, second);
            secondSubscription?.Dispose();
        }

        [Fact]
        public void Label_observer_can_unsubscribe_during_delivery()
        {
            using var store = new Store<int, Kick, int, int, string>(
                0,
                (state, msg) => state,
                (intent, context) => context.Publish("ping"));

            var labels = new List<string>();
            IDisposable? subscription = null;
            subscription = store.ObserveLabels(label =>
            {
                labels.Add(label);
                subscription?.Dispose();
            });

            store.Dispatch(new Kick());
            store.Dispatch(new Kick());

            Assert.Equal(new[] { "ping" }, labels);
        }

        [Fact]
        public void Throwing_initial_callback_does_not_leave_the_observer_registered()
        {
            using var store = new Store<int, Add, Add, Add, string>(
                0,
                (state, msg) => state + msg.Amount,
                (intent, context) => context.Send(intent));

            var calls = 0;
            Assert.Throws<InvalidOperationException>(() => store.Observe(_ =>
            {
                calls++;
                throw new InvalidOperationException("boom");
            }));

            store.Dispatch(new Add(1));

            Assert.Equal(1, calls);
            Assert.Equal(1, store.State);
        }

        [Fact]
        public void Executor_exception_releases_the_lock_and_the_store_keeps_working()
        {
            using var store = new Store<int, Add, Add, Add, string>(
                0,
                (state, msg) => state + msg.Amount,
                (intent, context) =>
                {
                    if (intent.Amount == 1)
                    {
                        throw new InvalidOperationException("boom");
                    }

                    context.Send(intent);
                });

            Assert.Throws<InvalidOperationException>(() => store.Dispatch(new Add(1)));
            Assert.Equal(0, store.State);

            store.Dispatch(new Add(3));
            Assert.Equal(3, store.State);
        }

        [Fact]
        public void Disposed_store_ignores_later_events()
        {
            IStoreContext<int, int, int, string>? context = null;
            var states = new List<int>();
            var labels = new List<string>();
            var store = new Store<int, Kick, int, int, string>(
                0,
                (state, msg) => state + msg,
                (intent, ctx) => context = ctx);

            store.Observe(states.Add);
            store.ObserveLabels(labels.Add);
            store.Dispatch(new Kick());
            store.Dispose();

            store.Dispatch(new Kick());
            context!.Send(10);
            context.Forward(20);
            context.Publish("late");

            Assert.Equal(0, store.State);
            Assert.Equal(new[] { 0 }, states);
            Assert.Empty(labels);
        }
    }
}

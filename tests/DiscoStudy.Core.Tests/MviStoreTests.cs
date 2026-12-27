using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DiscoStudy.Core.Mvi;
using Xunit;

namespace DiscoStudy.Core.Tests
{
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

        private static async Task CompleteAsync(IStoreContext<int, int, string> context, Task<int> result)
        {
            var value = await result.ConfigureAwait(false);
            context.Send(value);
            context.Publish("done:" + value);
        }

        [Fact]
        public void Reducer_drives_state_and_notifies_observers()
        {
            using var store = new Store<int, Add, Add, string>(
                0,
                (state, action) => state + action.Amount,
                (intent, context) => context.Send(action: new Add(intent.Amount)));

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
            using var store = new Store<int, Add, Add, string>(
                0,
                (state, action) => state + action.Amount,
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
        public void ExecuteAction_handles_actions_and_can_chain_follow_up_actions()
        {
            var handled = new List<int>();
            using var store = new Store<int, Add, Add, string>(
                0,
                (state, action) => state + action.Amount,
                (intent, context) => context.Send(new Add(intent.Amount * 10)),
                (action, context) =>
                {
                    handled.Add(action.Amount);
                    if (action.Amount == 20)
                    {
                        context.Send(new Add(1));
                    }
                });

            var states = new List<int>();
            store.Observe(states.Add);

            store.Dispatch(new Add(2));

            Assert.Equal(new[] { 20, 1 }, handled);
            Assert.Equal(21, store.State);
            Assert.Equal(new[] { 0, 20, 21 }, states);
        }

        [Fact]
        public void Labels_reach_only_current_observers()
        {
            using var store = new Store<int, Kick, int, string>(
                0,
                (state, action) => state,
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
        public async Task Background_actions_are_processed_and_callbacks_are_posted_through_the_scheduler()
        {
            var queue = new Queue<Action>();
            var states = new List<int>();
            var labels = new List<string>();
            var completion = new TaskCompletionSource<int>();
            Task? sideEffect = null;

            using var store = new Store<int, Kick, int, string>(
                0,
                (state, action) => state + action,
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
            using var store = new Store<int, Add, Add, string>(
                0,
                (state, action) => state + action.Amount,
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
        public void Disposed_store_ignores_later_events()
        {
            IStoreContext<int, int, string>? context = null;
            var states = new List<int>();
            var labels = new List<string>();
            var store = new Store<int, Kick, int, string>(
                0,
                (state, action) => state + action,
                (intent, ctx) => context = ctx);

            store.Observe(states.Add);
            store.ObserveLabels(labels.Add);
            store.Dispatch(new Kick());
            store.Dispose();

            store.Dispatch(new Kick());
            context!.Send(10);
            context.Publish("late");

            Assert.Equal(0, store.State);
            Assert.Equal(new[] { 0 }, states);
            Assert.Empty(labels);
        }
    }
}

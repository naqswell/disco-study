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
        public void Reentrant_dispatch_from_a_state_observer_notifies_every_observer_in_order()
        {
            using var store = new Store<int, Add, Add, Add, string>(
                0,
                (state, msg) => state + msg.Amount,
                (intent, context) => context.Send(intent));

            var first = new List<int>();
            var second = new List<int>();
            store.Observe(state =>
            {
                first.Add(state);
                if (state == 1)
                {
                    store.Dispatch(new Add(10));
                }
            });
            store.Observe(second.Add);

            store.Dispatch(new Add(1));

            Assert.Equal(new[] { 0, 1, 11 }, first);
            Assert.Equal(new[] { 0, 1, 11 }, second);
        }

        [Fact]
        public void Reentrant_publish_from_a_label_observer_keeps_order_for_every_observer()
        {
            IStoreContext<int, int, int, string>? captured = null;
            using var store = new Store<int, Kick, int, int, string>(
                0,
                (state, msg) => state,
                (intent, context) =>
                {
                    captured = context;
                    context.Publish("one");
                });

            var first = new List<string>();
            var second = new List<string>();
            store.ObserveLabels(label =>
            {
                first.Add(label);
                if (label == "one")
                {
                    captured!.Publish("two");
                }
            });
            store.ObserveLabels(second.Add);

            store.Dispatch(new Kick());

            Assert.Equal(new[] { "one", "two" }, first);
            Assert.Equal(new[] { "one", "two" }, second);
        }

        [Fact]
        public void Label_observer_can_subscribe_during_delivery()
        {
            using var store = new Store<int, Kick, int, int, string>(
                0,
                (state, msg) => state,
                (intent, context) => context.Publish("ping"));

            var first = new List<string>();
            var second = new List<string>();
            IDisposable? secondSubscription = null;
            store.ObserveLabels(label =>
            {
                first.Add(label);
                if (secondSubscription == null)
                {
                    secondSubscription = store.ObserveLabels(second.Add);
                }
            });

            store.Dispatch(new Kick());
            store.Dispatch(new Kick());

            Assert.Equal(new[] { "ping", "ping" }, first);
            Assert.Equal(new[] { "ping" }, second);
            secondSubscription?.Dispose();
        }

        [Fact]
        public void Observer_exception_is_reported_and_does_not_abort_the_executor_or_other_observers()
        {
            var errors = new List<Exception>();
            var afterSend = false;
            var first = new List<int>();
            var second = new List<int>();
            var labels = new List<string>();
            using var store = new Store<int, Kick, int, int, string>(
                0,
                (state, msg) => state + msg,
                (intent, context) =>
                {
                    context.Send(1);
                    afterSend = true;
                    context.Publish("after");
                },
                onObserverError: errors.Add);

            store.Observe(state =>
            {
                first.Add(state);
                if (state == 1)
                {
                    throw new InvalidOperationException("boom");
                }
            });
            store.Observe(second.Add);
            store.ObserveLabels(labels.Add);

            store.Dispatch(new Kick());

            Assert.Single(errors);
            Assert.Equal("boom", errors[0].Message);
            Assert.True(afterSend);
            Assert.Equal(new[] { 0, 1 }, first);
            Assert.Equal(new[] { 0, 1 }, second);
            Assert.Equal(new[] { "after" }, labels);
        }

        [Fact]
        public void Dispose_during_notification_stops_remaining_observers_and_labels()
        {
            using var store = new Store<int, Kick, int, int, string>(
                0,
                (state, msg) => state + msg,
                (intent, context) =>
                {
                    context.Send(1);
                    context.Publish("after");
                });

            var secondStates = new List<int>();
            var labels = new List<string>();
            store.Observe(state =>
            {
                if (state == 1)
                {
                    store.Dispose();
                }
            });
            store.Observe(secondStates.Add);
            store.ObserveLabels(labels.Add);

            store.Dispatch(new Kick());

            Assert.Equal(new[] { 0 }, secondStates);
            Assert.Empty(labels);
        }

        [Fact]
        public void Reducer_returning_the_same_state_does_not_notify_observers()
        {
            using var store = new Store<int, Add, Add, Add, string>(
                0,
                (state, msg) => state);

            var states = new List<int>();
            store.Observe(states.Add);

            store.Dispatch(new Add(1));

            Assert.Equal(new[] { 0 }, states);
        }

        [Fact]
        public void Reducer_exception_leaves_state_unchanged_and_the_store_usable()
        {
            using var store = new Store<int, Add, Add, Add, string>(
                0,
                (state, msg) =>
                {
                    if (msg.Amount == 1)
                    {
                        throw new InvalidOperationException("bad message");
                    }

                    return state + msg.Amount;
                },
                (intent, context) => context.Send(intent));

            Assert.Throws<InvalidOperationException>(() => store.Dispatch(new Add(1)));
            Assert.Equal(0, store.State);

            store.Dispatch(new Add(3));
            Assert.Equal(3, store.State);
        }

        [Fact]
        public void Synchronized_runs_under_the_store_lock_and_does_nothing_after_dispose()
        {
            using var store = new Store<int, Add, Add, Add, string>(
                0,
                (state, msg) => state + msg.Amount,
                (intent, context) => context.Send(intent));

            var seen = 0;
            var ran = store.Synchronized(state =>
            {
                seen = state;
                store.Dispatch(new Add(2));
                return true;
            });

            Assert.True(ran);
            Assert.Equal(0, seen);
            Assert.Equal(2, store.State);

            store.Dispose();
            Assert.False(store.Synchronized(_ => true));
        }

        [Fact]
        public void Disposed_store_ignores_later_events()
        {
            IStoreContext<int, int, int, string>? context = null;
            var actions = 0;
            var states = new List<int>();
            var labels = new List<string>();
            var store = new Store<int, Kick, int, int, string>(
                0,
                (state, msg) => state + msg,
                (intent, ctx) => context = ctx,
                (action, ctx) => actions++);

            store.Observe(states.Add);
            store.ObserveLabels(labels.Add);
            store.Dispatch(new Kick());
            store.Dispose();

            store.Dispatch(new Kick());
            context!.Send(10);
            context.Forward(20);
            context.Publish("late");
            Assert.False(context.Synchronized(_ => true));

            Assert.Equal(0, actions);
            Assert.Equal(0, store.State);
            Assert.Equal(new[] { 0 }, states);
            Assert.Empty(labels);
        }
    }
}

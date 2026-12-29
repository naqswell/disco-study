using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DiscoStudy.Core;
using Xunit;

namespace DiscoStudy.Core.Tests
{
    public class CaptureUpdateTests
    {
        private const string SampleTsv = "case\tn\ta legal proceeding\tlawsuit, suit\n";
        private static readonly DialogueLine LineA = new DialogueLine("Kim Kitsuragi", "\"Yes?\"", 29, 121);
        private static readonly DialogueLine LineB = new DialogueLine("Kim Kitsuragi", "\"What do you want to know?\"", 29, 393);
        private static readonly DialogueLine Reply = new DialogueLine("You", "\"Tell me about the case again.\"", 29, 582);

        private sealed class PendingExplainer : IExplainer
        {
            public TaskCompletionSource<LlmExplanation> Pending { get; } = new TaskCompletionSource<LlmExplanation>();

            public Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default)
                => Pending.Task;

            public Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default)
                => Task.FromResult(new SentenceExplanation("g", new[] { new SentenceChunk("c", "meaning") }, "t", "gr", "n", "tr"));
        }

        private static LlmSettings Settings(bool configured)
        {
            var settings = new LlmSettings { TargetLanguage = "Russian", Model = "m", LearnerLevel = "B1" };
            if (configured)
            {
                settings.BaseUrl = "https://llm.example/v1";
                settings.ApiKey = "key";
            }

            return settings;
        }

        private static StudyStore CreateStore(bool configured, out PendingExplainer explainer, List<string> labels)
        {
            explainer = new PendingExplainer();
            var cache = new ExplanationCache(Path.Combine(Path.GetTempPath(), "discostudy-capture-" + Guid.NewGuid().ToString("N")));
            var store = new StudyStore(new StudyDependencies(
                Settings(configured),
                WordNetDictionary.Load(new StringReader(SampleTsv)),
                cache,
                explainer));
            store.ObserveLabels(label => labels.Add(label.Message));
            return store;
        }

        [Fact]
        public void Capture_changes_while_open_update_the_panel_in_place()
        {
            var labels = new List<string>();
            var store = CreateStore(false, out _, labels);
            store.Dispatch(new StudyIntent.Open(null, Array.Empty<DialogueLine>()));
            Assert.Null(store.State.Line);

            store.Dispatch(new StudyIntent.CaptureChanged(LineA, new[] { Reply }));

            Assert.True(store.State.IsOpen);
            Assert.Equal("29:121", store.State.Line!.Key);
            Assert.Single(store.State.Options);
            Assert.Equal("29:582", store.State.Options[0].Key);
            Assert.Contains(labels, l => l.Contains("Panel updated for line 29:121"));
        }

        [Fact]
        public void Capture_changes_are_ignored_while_the_panel_is_hidden()
        {
            var labels = new List<string>();
            var store = CreateStore(false, out _, labels);
            store.Dispatch(new StudyIntent.Open(null, Array.Empty<DialogueLine>()));
            store.Dispatch(StudyIntent.Close.Instance);
            labels.Clear();

            store.Dispatch(new StudyIntent.CaptureChanged(LineA, new[] { Reply }));

            Assert.False(store.State.IsOpen);
            Assert.Null(store.State.Line);
            Assert.Empty(labels);
        }

        [Fact]
        public void Identical_capture_is_a_noop()
        {
            var labels = new List<string>();
            var store = CreateStore(false, out _, labels);
            store.Dispatch(new StudyIntent.Open(LineA, new[] { Reply }));
            var before = store.State;
            labels.Clear();

            // Fresh objects with the same values, as the poller creates on every tick.
            store.Dispatch(new StudyIntent.CaptureChanged(
                new DialogueLine(LineA.Speaker, LineA.Text, LineA.ConversationId, LineA.EntryId),
                new[] { new DialogueLine(Reply.Speaker, Reply.Text, Reply.ConversationId, Reply.EntryId) }));

            Assert.Same(before, store.State);
            Assert.Empty(labels);
        }

        [Fact]
        public void New_line_keeps_the_open_card_and_lookup_id()
        {
            var store = CreateStore(false, out _, labels: new List<string>());
            store.Dispatch(new StudyIntent.Open(LineA, new[] { Reply }));
            store.Dispatch(new StudyIntent.WordTapped(LineA, "case"));
            var card = store.State.Card;
            var lookupBefore = store.State.LookupId;
            Assert.NotNull(card);
            Assert.True(StudyReducer.SameLine(store.State.Line, card!.Line));

            store.Dispatch(new StudyIntent.CaptureChanged(LineB, Array.Empty<DialogueLine>()));

            Assert.Same(card, store.State.Card);
            Assert.Equal(lookupBefore, store.State.LookupId);
            Assert.Equal("29:393", store.State.Line!.Key);
            Assert.Empty(store.State.Options);
            Assert.False(StudyReducer.SameLine(store.State.Line, store.State.Card!.Line));
        }

        [Fact]
        public void Options_changing_on_the_same_line_keeps_the_card()
        {
            var store = CreateStore(false, out _, labels: new List<string>());
            store.Dispatch(new StudyIntent.Open(LineA, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(LineA, "case"));
            var card = store.State.Card;
            var lookupBefore = store.State.LookupId;

            store.Dispatch(new StudyIntent.CaptureChanged(LineA, new[] { Reply }));

            Assert.Same(card, store.State.Card);
            Assert.Equal(lookupBefore, store.State.LookupId);
            Assert.Single(store.State.Options);
        }

        [Fact]
        public async Task Late_llm_answer_still_lands_on_a_card_from_an_earlier_line()
        {
            var store = CreateStore(true, out var explainer, labels: new List<string>());
            store.Dispatch(new StudyIntent.Open(LineA, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(LineA, "case", anchorSeq: 1));
            Assert.Equal(LlmStatus.NotFetched, store.State.Card!.Llm.Status);
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(LlmStatus.Loading, store.State.Card!.Llm.Status);
            Assert.Equal(1, store.State.CardAnchorSeq);

            store.Dispatch(new StudyIntent.CaptureChanged(LineB, Array.Empty<DialogueLine>()));
            explainer.Pending.SetResult(new LlmExplanation("m", "r", "t"));
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (store.State.Card!.Llm.Status != LlmStatus.Success && DateTime.UtcNow < deadline)
            {
                await Task.Delay(5);
            }

            Assert.Equal(LlmStatus.Success, store.State.Card!.Llm.Status);
            Assert.Equal("29:393", store.State.Line!.Key);
            Assert.False(StudyReducer.SameLine(store.State.Line, store.State.Card.Line));
            Assert.Equal("29:121", store.State.Card.Line.Key);
        }
    }
}

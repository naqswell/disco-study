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
    public class SentenceSplitterTests
    {
        [Fact]
        public void Single_sentence_line_stays_one_sentence()
        {
            Assert.Equal(new[] { "\"Yes?\"" }, SentenceSplitter.Split("\"Yes?\"").ToArray());
            Assert.Equal(new[] { "\"What do you want to know?\"" }, SentenceSplitter.Split("\"What do you want to know?\"").ToArray());
        }

        [Fact]
        public void Multiple_sentences_split_at_terminators_followed_by_capital_or_end()
        {
            Assert.Equal(new[] { "Hello there.", "How are you?", "Fine!" }, SentenceSplitter.Split("Hello there. How are you? Fine!").ToArray());
            Assert.Equal(new[] { "\"Stop.\"", "\"Who is there?\"" }, SentenceSplitter.Split("\"Stop.\" \"Who is there?\"").ToArray());
        }

        [Fact]
        public void Lowercase_continuation_is_not_a_boundary()
        {
            Assert.Equal(new[] { "Wait... what is this?" }, SentenceSplitter.Split("Wait... what is this?").ToArray());
        }

        [Fact]
        public void Empty_or_blank_gives_no_sentences()
        {
            Assert.Empty(SentenceSplitter.Split(""));
            Assert.Empty(SentenceSplitter.Split("   "));
            Assert.Empty(SentenceSplitter.Split(null));
        }

        [Fact]
        public void Long_or_terminated_ranges_count_as_sentences()
        {
            Assert.True(SentenceSplitter.IsSentenceLike("\"I think you should know that I can't remember anything.\""));
            Assert.True(SentenceSplitter.IsSentenceLike("Look out!"));
            Assert.False(SentenceSplitter.IsSentenceLike("well-known fact"));
            Assert.False(SentenceSplitter.IsSentenceLike("pick it up"));
        }
    }

    public class SentenceExplanationTests
    {
        [Fact]
        public void Parses_full_json_answer()
        {
            var content = "{\"gist\":\"Is that right?\",\"clauses\":[\"Yes - a short question\",\"? - rising tone\"],\"tone\":\"neutral, brief\",\"grammar\":\"short yes/no question\",\"notice\":\"rising intonation\",\"translation\":\"Да?\"}";

            var explanation = SentenceExplanation.FromModelContent(content);

            Assert.Equal("Is that right?", explanation.Gist);
            Assert.Equal(new[] { "Yes - a short question", "? - rising tone" }, explanation.Clauses.ToArray());
            Assert.Equal("neutral, brief", explanation.Tone);
            Assert.Equal("short yes/no question", explanation.Grammar);
            Assert.Equal("rising intonation", explanation.Notice);
            Assert.Equal("Да?", explanation.Translation);
            Assert.False(explanation.IsEmpty);
        }

        [Fact]
        public void Parses_json_inside_code_fence()
        {
            var content = "Here you go:\n```json\n{\"gist\": \"g\", \"clauses\": [\"c1\"], \"translation\": \"t\"}\n```";
            var explanation = SentenceExplanation.FromModelContent(content);

            Assert.Equal("g", explanation.Gist);
            Assert.Equal(new[] { "c1" }, explanation.Clauses.ToArray());
            Assert.Equal("t", explanation.Translation);
        }

        [Fact]
        public void Non_json_content_is_kept_as_gist()
        {
            var explanation = SentenceExplanation.FromModelContent("just a plain answer");

            Assert.Equal("just a plain answer", explanation.Gist);
            Assert.Empty(explanation.Clauses);
        }
    }

    public class SentenceStoreTests
    {
        private static readonly DialogueLine Single = new DialogueLine("Kim Kitsuragi", "\"Yes?\"", 29, 121);
        private static readonly DialogueLine Multi = new DialogueLine("Kim Kitsuragi", "\"Stop. What do you want to know?\"", 29, 393);

        private sealed class SentenceFake : IExplainer
        {
            public int SentenceCalls { get; private set; }

            public string? LastSentence { get; private set; }

            public TaskCompletionSource<SentenceExplanation>? Pending { get; set; }

            public Exception? Error { get; set; }

            public SentenceExplanation Answer { get; set; } =
                new SentenceExplanation("What is it?", new[] { "short question" }, "neutral", "question", "rising tone", "Что?");

            public Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, CancellationToken cancellationToken = default)
                => Task.FromResult(new LlmExplanation("m", "r", "t"));

            public Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, CancellationToken cancellationToken = default)
            {
                SentenceCalls++;
                LastSentence = sentence;
                if (Error != null)
                {
                    return Task.FromException<SentenceExplanation>(Error);
                }

                return Pending != null ? Pending.Task : Task.FromResult(Answer);
            }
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

        private static StudyStore Store(bool configured, out SentenceFake explainer, out string cacheDir, out string sentenceCacheDir, List<string> labels)
        {
            explainer = new SentenceFake();
            cacheDir = Path.Combine(Path.GetTempPath(), "discostudy-sent-cache-" + Guid.NewGuid().ToString("N"));
            sentenceCacheDir = Path.Combine(Path.GetTempPath(), "discostudy-sent-scache-" + Guid.NewGuid().ToString("N"));
            var store = new StudyStore(new StudyDependencies(
                Settings(configured),
                WordNetDictionary.Load(new StringReader("yes\tn\tan affirmative\t\n")),
                new ExplanationCache(cacheDir),
                explainer,
                "cfg",
                new SentenceCache(sentenceCacheDir)));
            store.ObserveLabels(label => labels.Add(label.Message));
            return store;
        }

        [Fact]
        public void Sentence_request_without_llm_shows_offline_sentence_card()
        {
            var store = Store(false, out var explainer, out _, out _, new List<string>());
            store.Dispatch(new StudyIntent.Open(Single, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Single));

            var card = store.State.Card!;
            Assert.Equal(StudyCardScope.Sentence, card.Scope);
            Assert.Equal("\"Yes?\"", card.Sentence);
            Assert.Equal(0, card.SentenceIndex);
            Assert.Equal(1, card.SentenceCount);
            Assert.Equal(LlmStatus.NotConfigured, card.SentenceStatus);
            Assert.True(store.State.CardHeld);
            Assert.False(store.State.Follow);
            Assert.Equal(0, explainer.SentenceCalls);
        }

        [Fact]
        public void Pressing_sentence_again_cycles_sentences_of_the_same_line()
        {
            var store = Store(false, out _, out _, out _, new List<string>());
            store.Dispatch(new StudyIntent.Open(Multi, Array.Empty<DialogueLine>()));

            store.Dispatch(new StudyIntent.SentenceRequested(Multi));
            Assert.Equal("\"Stop.", store.State.Card!.Sentence);
            Assert.Equal(0, store.State.Card.SentenceIndex);
            Assert.Equal(2, store.State.Card.SentenceCount);

            store.Dispatch(new StudyIntent.SentenceRequested(Multi));
            Assert.Equal("What do you want to know?\"", store.State.Card!.Sentence);
            Assert.Equal(1, store.State.Card.SentenceIndex);

            store.Dispatch(new StudyIntent.SentenceRequested(Multi));
            Assert.Equal(0, store.State.Card!.SentenceIndex);
        }

        [Fact]
        public async Task Configured_sentence_request_shows_loading_then_answer_and_caches_it()
        {
            var store = Store(true, out var explainer, out _, out _, new List<string>());
            explainer.Pending = new TaskCompletionSource<SentenceExplanation>();
            store.Dispatch(new StudyIntent.Open(Single, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Single));

            Assert.Equal(LlmStatus.Loading, store.State.Card!.SentenceStatus);
            explainer.Pending.SetResult(explainer.Answer);
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (store.State.Card!.SentenceStatus != LlmStatus.Success && DateTime.UtcNow < deadline)
            {
                await Task.Delay(5);
            }

            Assert.Equal(LlmStatus.Success, store.State.Card!.SentenceStatus);
            Assert.Equal("Что?", store.State.Card.SentenceInfo!.Translation);
            Assert.Equal(1, explainer.SentenceCalls);

            // Dismiss and ask again: the cached answer is instant and no new LLM call is made.
            store.Dispatch(StudyIntent.DismissCard.Instance);
            store.Dispatch(new StudyIntent.SentenceRequested(Single));
            Assert.Equal(LlmStatus.Cached, store.State.Card!.SentenceStatus);
            Assert.Equal(1, explainer.SentenceCalls);
        }

        [Fact]
        public async Task Sentence_request_error_is_reported_on_the_card()
        {
            var store = Store(true, out var explainer, out _, out _, new List<string>());
            explainer.Error = new LlmException("boom");
            store.Dispatch(new StudyIntent.Open(Single, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Single));
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (store.State.Card!.SentenceStatus != LlmStatus.Error && DateTime.UtcNow < deadline)
            {
                await Task.Delay(5);
            }

            Assert.Equal(LlmStatus.Error, store.State.Card!.SentenceStatus);
            Assert.Contains("boom", store.State.Card.ErrorMessage);
        }

        [Fact]
        public void New_line_keeps_the_sentence_card_and_marks_it_earlier()
        {
            var store = Store(false, out _, out _, out _, new List<string>());
            var next = new DialogueLine("Kim Kitsuragi", "\"What do you want to know?\"", 29, 394);
            store.Dispatch(new StudyIntent.Open(Single, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Single));

            store.Dispatch(new StudyIntent.CaptureChanged(next, Array.Empty<DialogueLine>()));

            Assert.NotNull(store.State.Card);
            Assert.Equal(StudyCardScope.Sentence, store.State.Card!.Scope);
            Assert.True(store.State.CardFromEarlierLine);
        }
    }
}

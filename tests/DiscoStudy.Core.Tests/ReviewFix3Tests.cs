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
    public class ModelJsonRootTests
    {
        [Theory]
        [InlineData("[1,2,3]")]
        [InlineData("[\"word_meaning\",\"translation\"]")]
        [InlineData("\"just a JSON string\"")]
        [InlineData("42")]
        [InlineData("null")]
        [InlineData("[{\"word_meaning\":\"m\",\"rephrase\":\"r\",\"translation\":\"t\"}]")]
        public void Word_explanation_rejects_valid_json_that_is_not_an_object(string content)
        {
            var explanation = LlmExplanation.FromModelContent(content);

            Assert.True(explanation.IsEmpty);
        }

        [Fact]
        public void Word_explanation_still_keeps_plain_prose_as_translation_text()
        {
            var explanation = LlmExplanation.FromModelContent("What is it?");

            Assert.Equal(string.Empty, explanation.MeaningHere);
            Assert.Equal("What is it?", explanation.Translation);
        }

        [Theory]
        [InlineData("[1,2,3]")]
        [InlineData("\"just a JSON string\"")]
        [InlineData("null")]
        [InlineData("[{\"gist\":\"g\",\"translation\":\"t\"}]")]
        public void Sentence_explanation_rejects_valid_json_that_is_not_an_object(string content)
        {
            var explanation = SentenceExplanation.FromModelContent(content, "What do you want?");

            Assert.True(explanation.IsEmpty);
        }

        [Fact]
        public void Sentence_explanation_still_keeps_plain_prose_as_gist()
        {
            var explanation = SentenceExplanation.FromModelContent("just a plain answer");

            Assert.Equal("just a plain answer", explanation.Gist);
        }
    }

    public class SentenceSplitterDigitStartTests
    {
        [Fact]
        public void A_digit_after_a_period_is_not_a_sentence_boundary()
        {
            Assert.Single(SentenceSplitter.Split("The dose is 3. 5 milligrams."));
            Assert.Single(SentenceSplitter.Split("Give me 3. 5 grand."));
        }

        [Fact]
        public void A_real_sentence_after_the_number_still_splits()
        {
            var sentences = SentenceSplitter.Split("It cost 3. 5 grand. We paid.");

            Assert.Equal(2, sentences.Count);
            Assert.Equal("It cost 3. 5 grand.", sentences[0]);
            Assert.Equal("We paid.", sentences[1]);
        }
    }

    public class CacheOverwriteTests
    {
        [Fact]
        public void Explanation_cache_overwrites_an_existing_entry_without_leaving_temp_files()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-overwrite-" + Guid.NewGuid().ToString("N"));
            try
            {
                var cache = new ExplanationCache(dir);
                var key = ExplanationCache.BuildKey("Russian", "m", "29:121", "Yes");
                cache.Set(key, new LlmExplanation("first", "r1", "t1"));
                cache.Set(key, new LlmExplanation("second", "r2", "t2"));

                Assert.True(cache.TryGet(key, out var stored));
                Assert.Equal("second", stored.MeaningHere);
                Assert.Equal("r2", stored.Rephrase);
                Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
            }
            finally
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, true);
                }
            }
        }

        [Fact]
        public async Task Sentence_cache_concurrent_writes_leave_a_readable_entry()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-srace-" + Guid.NewGuid().ToString("N"));
            try
            {
                var cache = new SentenceCache(dir);
                var key = SentenceCache.BuildKey("Russian", "m", "29:121", 0, "Yes?", "B1", "6");

                await Task.WhenAll(Enumerable.Range(0, 16).Select(i => Task.Run(() =>
                    cache.Set(key, new SentenceExplanation("gist " + i, new[] { new SentenceChunk("Yes", "p") }, "tone", "grammar", "notice", "tr")))));

                Assert.True(cache.TryGet(key, out var stored));
                Assert.StartsWith("gist ", stored.Gist);
                Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
            }
            finally
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, true);
                }
            }
        }
    }

    public class ReplyOptionIdentityTests
    {
        [Fact]
        public void Replies_sharing_a_destination_get_distinct_line_keys()
        {
            var lines = ReplyOptionIdentity.AssignLines(new[]
            {
                new CapturedReplyOption("Ask about the case.", 29, 582),
                new CapturedReplyOption("Ask about the case again.", 29, 582),
                new CapturedReplyOption("Leave.", 29, 583),
            });

            Assert.Equal(3, lines.Count);
            Assert.Equal("29:582", lines[0].Key);
            Assert.NotEqual(lines[0].Key, lines[1].Key);
            Assert.Equal("29:583", lines[2].Key);
            Assert.Equal(29, lines[1].ConversationId);
            Assert.True(lines[1].EntryId < 0);
            Assert.Equal("You", lines[1].Speaker);
        }

        [Fact]
        public void Replies_without_a_destination_and_blank_options_are_handled()
        {
            var lines = ReplyOptionIdentity.AssignLines(new[]
            {
                new CapturedReplyOption("First.", -1, -1),
                new CapturedReplyOption("   ", -1, -1),
                new CapturedReplyOption("Second.", -1, -1),
            });

            Assert.Equal(2, lines.Count);
            Assert.Equal("First.", lines[0].Text);
            Assert.Equal("Second.", lines[1].Text);
            Assert.NotEqual(lines[0].Key, lines[1].Key);
        }

        [Fact]
        public void The_same_option_list_gets_the_same_keys_every_poll()
        {
            var options = new[]
            {
                new CapturedReplyOption("One.", 29, 582),
                new CapturedReplyOption("Two.", 29, 582),
            };

            var first = ReplyOptionIdentity.AssignLines(options);
            var second = ReplyOptionIdentity.AssignLines(options);

            Assert.Equal(first.Select(l => l.Key), second.Select(l => l.Key));
        }
    }

    public class SentenceSelectionForWordTests
    {
        private static readonly DialogueLine Multi = new DialogueLine("Kim Kitsuragi", "\"The squalor here is unusual. The children look happy today.\"", 29, 393);

        private sealed class RecordingExplainer : IExplainer
        {
            public int SentenceCalls { get; private set; }

            public string? LastSentence { get; private set; }

            public Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default)
                => Task.FromResult(new LlmExplanation("m", "r", "t"));

            public Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default)
            {
                SentenceCalls++;
                LastSentence = sentence;
                return Task.FromResult(new SentenceExplanation("g", new[] { new SentenceChunk("words", "p") }, "t", "g", "n", "tr"));
            }
        }

        private static StudyDependencies Dependencies(RecordingExplainer explainer)
        {
            var settings = new LlmSettings
            {
                BaseUrl = "https://llm.example/v1",
                ApiKey = "test-key",
                Model = "test-model",
                TargetLanguage = "Russian",
                LearnerLevel = "B1",
            };
            return new StudyDependencies(settings, null, null, explainer, "cfg");
        }

        private static async Task<StudyState> WaitForSentenceCardAsync(StudyStore store)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!(store.State.Card != null &&
                     store.State.Card.Scope == StudyCardScope.Sentence &&
                     store.State.Card.SentenceStatus == LlmStatus.Success) &&
                   DateTime.UtcNow < deadline)
            {
                await Task.Delay(5);
            }

            return store.State;
        }

        [Fact]
        public async Task Explain_grammar_from_a_word_opens_the_sentence_that_contains_it()
        {
            var explainer = new RecordingExplainer();
            using var store = new StudyStore(Dependencies(explainer));
            store.Dispatch(new StudyIntent.Open(Multi, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Multi, "happy"));
            store.Dispatch(StudyIntent.ExplainGrammarTapped.Instance);

            var state = await WaitForSentenceCardAsync(store);

            Assert.Equal(StudyCardScope.Sentence, state.Card!.Scope);
            Assert.Equal("The children look happy today.\"", state.Card.Sentence);
            Assert.Equal(1, state.Card.SentenceIndex);
            Assert.Equal(2, state.Card.SentenceCount);
            Assert.Equal("The children look happy today.\"", explainer.LastSentence);
        }

        [Fact]
        public async Task Explain_grammar_from_a_word_in_the_first_sentence_still_opens_the_first_sentence()
        {
            var explainer = new RecordingExplainer();
            using var store = new StudyStore(Dependencies(explainer));
            store.Dispatch(new StudyIntent.Open(Multi, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Multi, "squalor"));
            store.Dispatch(StudyIntent.ExplainGrammarTapped.Instance);

            var state = await WaitForSentenceCardAsync(store);

            Assert.Equal(0, state.Card!.SentenceIndex);
            Assert.Equal("\"The squalor here is unusual.", state.Card.Sentence);
        }

        [Fact]
        public async Task Explain_grammar_from_a_phrase_opens_the_sentence_with_those_words()
        {
            var explainer = new RecordingExplainer();
            using var store = new StudyStore(Dependencies(explainer));
            store.Dispatch(new StudyIntent.Open(Multi, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Multi, "look happy", replyOption: false));
            store.Dispatch(StudyIntent.ExplainGrammarTapped.Instance);

            var state = await WaitForSentenceCardAsync(store);

            Assert.Equal(1, state.Card!.SentenceIndex);
            Assert.Equal("The children look happy today.\"", state.Card.Sentence);
        }

        [Fact]
        public async Task Explain_grammar_falls_back_to_the_first_sentence_when_the_word_is_elsewhere()
        {
            var explainer = new RecordingExplainer();
            using var store = new StudyStore(Dependencies(explainer));
            store.Dispatch(new StudyIntent.Open(Multi, Array.Empty<DialogueLine>()));
            // A phrase that crosses the sentence boundary is not inside either sentence.
            store.Dispatch(new StudyIntent.WordTapped(Multi, "unusual children"));
            store.Dispatch(StudyIntent.ExplainGrammarTapped.Instance);

            var state = await WaitForSentenceCardAsync(store);

            Assert.Equal(0, state.Card!.SentenceIndex);
        }
    }

    public class RequestCancellationTests
    {
        private static readonly DialogueLine Line = new DialogueLine("Kim Kitsuragi", "\"What do you want to know?\"", 29, 121);

        private static LlmSettings Settings() => new LlmSettings
        {
            BaseUrl = "https://llm.example/v1",
            ApiKey = "test-key",
            Model = "test-model",
            TargetLanguage = "Russian",
            LearnerLevel = "B1",
        };

        private sealed class CancellableExplainer : IExplainer
        {
            public TaskCompletionSource<bool> Started { get; } = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            public CancellationToken LastToken { get; private set; }

            public async Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default)
            {
                LastToken = cancellationToken;
                Started.TrySetResult(true);
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
                return new LlmExplanation("m", "r", "t");
            }

            public async Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default)
            {
                LastToken = cancellationToken;
                Started.TrySetResult(true);
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
                return new SentenceExplanation("g", Array.Empty<SentenceChunk>(), "t", "g", "n", "tr");
            }
        }

        private sealed class CancellableTranslator : ITranslator
        {
            public TaskCompletionSource<bool> Started { get; } = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            public CancellationToken LastToken { get; private set; }

            public async Task<string> TranslateAsync(string text, string sourceLanguage, string targetLanguage, CancellationToken cancellationToken = default)
            {
                LastToken = cancellationToken;
                Started.TrySetResult(true);
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
                return "translated";
            }
        }

        [Fact]
        public async Task Closing_the_panel_cancels_the_word_request_and_does_not_cache_it()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-cancel-" + Guid.NewGuid().ToString("N"));
            try
            {
                var settings = Settings();
                var explainer = new CancellableExplainer();
                var cache = new ExplanationCache(dir);
                using var store = new StudyStore(new StudyDependencies(settings, null, cache, explainer, "cfg"));
                store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
                store.Dispatch(new StudyIntent.WordTapped(Line, "want"));
                store.Dispatch(StudyIntent.RevealNext.Instance);
                await explainer.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.False(explainer.LastToken.IsCancellationRequested);

                store.Dispatch(StudyIntent.Close.Instance);

                Assert.True(explainer.LastToken.IsCancellationRequested);
                await Task.Delay(50);
                var key = ExplanationCache.BuildKey("Russian", "test-model", Line.Key, "want", "B1", StudyPrompts.Version, "English");
                Assert.False(cache.TryGet(key, out _));
            }
            finally
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, true);
                }
            }
        }

        [Fact]
        public async Task Tapping_another_word_cancels_the_previous_request()
        {
            var explainer = new CancellableExplainer();
            using var store = new StudyStore(new StudyDependencies(Settings(), null, null, explainer, "cfg"));
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "want"));
            store.Dispatch(StudyIntent.RevealNext.Instance);
            await explainer.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var first = explainer.LastToken;

            store.Dispatch(new StudyIntent.WordTapped(Line, "know"));

            Assert.True(first.IsCancellationRequested);
            Assert.Equal(StudyCardScope.Word, store.State.Card!.Scope);
            Assert.Equal("know", store.State.Card.Word);
        }

        [Fact]
        public async Task Dismissing_a_card_cancels_a_sentence_request_in_flight()
        {
            var explainer = new CancellableExplainer();
            using var store = new StudyStore(new StudyDependencies(Settings(), null, null, explainer, "cfg"));
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Line));
            await explainer.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

            store.Dispatch(StudyIntent.DismissCard.Instance);

            Assert.True(explainer.LastToken.IsCancellationRequested);
            Assert.Null(store.State.Card);
        }

        [Fact]
        public async Task Dismissing_a_card_cancels_a_keyless_translation_in_flight()
        {
            var settings = Settings();
            settings.ApiKey = string.Empty;
            var translator = new CancellableTranslator();
            using var store = new StudyStore(new StudyDependencies(settings, null, null, null, "cfg", null, translator));
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "want"));
            store.Dispatch(StudyIntent.TranslateTapped.Instance);
            await translator.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

            store.Dispatch(StudyIntent.DismissCard.Instance);

            Assert.True(translator.LastToken.IsCancellationRequested);
            Assert.Null(store.State.Card);
        }

        [Fact]
        public async Task Disposing_the_store_cancels_the_request_in_flight()
        {
            var explainer = new CancellableExplainer();
            var store = new StudyStore(new StudyDependencies(Settings(), null, null, explainer, "cfg"));
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "want"));
            store.Dispatch(StudyIntent.RevealNext.Instance);
            await explainer.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

            store.Dispose();

            Assert.True(explainer.LastToken.IsCancellationRequested);
        }

        private sealed class RetryExplainer : IExplainer
        {
            public int Calls { get; private set; }

            public TaskCompletionSource<bool> RetryStarted { get; } = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            public async Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default)
            {
                Calls++;
                if (Calls == 1)
                {
                    throw new Exception("first try failed");
                }

                RetryStarted.TrySetResult(true);
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
                return new LlmExplanation("m", "r", "t");
            }

            public Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default)
                => Task.FromResult(new SentenceExplanation("g", Array.Empty<SentenceChunk>(), "t", "g", "n", "tr"));
        }

        [Fact]
        public async Task Retrying_a_failed_explanation_cancels_an_in_flight_translation_without_leaving_it_loading()
        {
            var explainer = new RetryExplainer();
            var translator = new CancellableTranslator();
            using var store = new StudyStore(new StudyDependencies(Settings(), null, null, explainer, "cfg", null, translator));
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "want"));
            store.Dispatch(StudyIntent.RevealNext.Instance); // rung 2 fails -> LlmStatus.Error

            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (store.State.Card!.Llm.Status != LlmStatus.Error && DateTime.UtcNow < deadline)
            {
                await Task.Delay(5);
            }

            Assert.Equal(LlmStatus.Error, store.State.Card!.Llm.Status);
            store.Dispatch(StudyIntent.TranslateTapped.Instance);
            await translator.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(LlmStatus.Loading, store.State.Card!.TranslationStatus);

            // "Try again" (RevealNext on the error card) starts a new AI request, cancelling the
            // keyless translation that was still running on the same card.
            store.Dispatch(StudyIntent.RevealNext.Instance);
            await explainer.RetryStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(translator.LastToken.IsCancellationRequested);

            deadline = DateTime.UtcNow.AddSeconds(5);
            while (store.State.Card!.TranslationStatus == LlmStatus.Loading && DateTime.UtcNow < deadline)
            {
                await Task.Delay(5);
            }

            Assert.Equal(LlmStatus.Error, store.State.Card!.TranslationStatus);
            Assert.Equal("Cancelled.", store.State.Card.TranslationError);
            Assert.Equal(LlmStatus.Loading, store.State.Card.Llm.Status); // the retry itself is still running

            // The translation control is usable again: a fresh translate tap starts a new request.
            store.Dispatch(StudyIntent.TranslateTapped.Instance);
            deadline = DateTime.UtcNow.AddSeconds(5);
            while (store.State.Card!.TranslationStatus != LlmStatus.Loading && DateTime.UtcNow < deadline)
            {
                await Task.Delay(5);
            }

            Assert.Equal(LlmStatus.Loading, store.State.Card!.TranslationStatus);
        }
    }
}

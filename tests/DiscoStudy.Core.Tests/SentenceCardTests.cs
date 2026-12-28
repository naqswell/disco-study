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
        private const string Sentence = "I can't remember anything.";

        [Fact]
        public void Parses_full_json_answer_with_verbatim_chunks()
        {
            var content = "{\"gist\":\"Is that right?\",\"chunks\":[{\"text\":\"I can't\",\"plain\":\"a short form of cannot\"},{\"text\":\"remember anything\",\"plain\":\"have no memory of it\"}],\"tone\":\"neutral, brief\",\"grammar\":\"short statement\",\"notice\":\"rising intonation\",\"translation\":\"Да?\"}";

            var explanation = SentenceExplanation.FromModelContent(content, Sentence);

            Assert.Equal("Is that right?", explanation.Gist);
            Assert.Equal(2, explanation.Chunks.Count);
            Assert.Equal("I can't", explanation.Chunks[0].Text);
            Assert.Equal("a short form of cannot", explanation.Chunks[0].Plain);
            Assert.Equal("remember anything", explanation.Chunks[1].Text);
            Assert.Equal("neutral, brief", explanation.Tone);
            Assert.Equal("short statement", explanation.Grammar);
            Assert.Equal("rising intonation", explanation.Notice);
            Assert.Equal("Да?", explanation.Translation);
            Assert.False(explanation.IsEmpty);
        }

        [Fact]
        public void Parses_json_inside_code_fence()
        {
            var content = "Here you go:\n```json\n{\"gist\": \"g\", \"chunks\": [{\"text\": \"anything\", \"plain\": \"no single thing\"}], \"translation\": \"t\"}\n```";
            var explanation = SentenceExplanation.FromModelContent(content, Sentence);

            Assert.Equal("g", explanation.Gist);
            Assert.Single(explanation.Chunks);
            Assert.Equal("anything", explanation.Chunks[0].Text);
            Assert.Equal("t", explanation.Translation);
        }

        [Fact]
        public void Non_verbatim_chunks_are_dropped_and_five_chunks_are_cut_to_four()
        {
            var content = "{\"gist\":\"g\",\"chunks\":[" +
                          "{\"text\":\"invented words\",\"plain\":\"not in the sentence\"}," +
                          "{\"text\":\"remember  anything\",\"plain\":\"whitespace is normalised\"}," +
                          "{\"text\":\"can't\",\"plain\":\"c\"},{\"text\":\"I\",\"plain\":\"i\"}," +
                          "{\"text\":\"anything\",\"plain\":\"a\"},{\"text\":\"remember\",\"plain\":\"r\"}]}";

            var explanation = SentenceExplanation.FromModelContent(content, Sentence);

            Assert.Equal(4, explanation.Chunks.Count);
            Assert.Equal("remember anything", explanation.Chunks[0].Text);
            Assert.Equal("whitespace is normalised", explanation.Chunks[0].Plain);
            Assert.DoesNotContain(explanation.Chunks, chunk => chunk.Text == "invented words");
        }

        [Fact]
        public void Chunk_matching_ignores_case_and_string_items_are_not_grounded()
        {
            var content = "{\"gist\":\"g\",\"chunks\":[{\"text\":\"REMEMBER\",\"plain\":\"recall\"},\"anything - plain string\"]}";

            var explanation = SentenceExplanation.FromModelContent(content, Sentence);

            Assert.Single(explanation.Chunks);
            Assert.Equal("remember", explanation.Chunks[0].Text); // the sentence's own casing is kept
        }

        [Fact]
        public void Chunks_must_match_whole_words_and_keep_the_sentence_punctuation()
        {
            var content = "{\"gist\":\"g\",\"chunks\":[{\"text\":\"any\",\"plain\":\"inside anything: dropped\"},{\"text\":\"can\",\"plain\":\"inside can't: dropped\"},{\"text\":\"can't remember\",\"plain\":\"kept\"},{\"text\":\"remember anything.\",\"plain\":\"punctuation included\"}]}";

            var explanation = SentenceExplanation.FromModelContent(content, Sentence);

            Assert.Equal(2, explanation.Chunks.Count);
            Assert.Equal("can't remember", explanation.Chunks[0].Text);
            Assert.Equal("remember anything.", explanation.Chunks[1].Text);
            Assert.DoesNotContain(explanation.Chunks, chunk => chunk.Text == "any" || chunk.Text == "can");
        }

        [Fact]
        public void Non_json_content_is_kept_as_gist()
        {
            var explanation = SentenceExplanation.FromModelContent("just a plain answer");

            Assert.Equal("just a plain answer", explanation.Gist);
            Assert.Empty(explanation.Chunks);
        }
    }

    public class SentenceStoreTests
    {
        private static readonly DialogueLine Single = new DialogueLine("Kim Kitsuragi", "\"What do you want to know?\"", 29, 121);
        private static readonly DialogueLine Multi = new DialogueLine("Kim Kitsuragi", "\"The squalor here is unusual. The children look happy today.\"", 29, 393);
        private static readonly DialogueLine TooShort = new DialogueLine("Kim Kitsuragi", "\"Yes?\"", 29, 120);

        private sealed class SentenceFake : IExplainer
        {
            public int SentenceCalls { get; private set; }

            public string? LastSentence { get; private set; }

            public string? LastContext { get; private set; }

            public bool LastReplyOption { get; private set; }

            public TaskCompletionSource<SentenceExplanation>? Pending { get; set; }

            public Exception? Error { get; set; }

            public SentenceExplanation Answer { get; set; } =
                new SentenceExplanation("What is it?", new[] { new SentenceChunk("short question", "a brief question") }, "neutral", "question", "rising tone", "Что?");

            public Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default)
                => Task.FromResult(new LlmExplanation("m", "r", "t"));

            public Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default)
            {
                SentenceCalls++;
                LastSentence = sentence;
                LastContext = context;
                LastReplyOption = replyOption;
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
        public void Sentence_request_without_llm_opens_the_offline_card_at_the_attempt_step()
        {
            var store = Store(false, out var explainer, out _, out _, new List<string>());
            store.Dispatch(new StudyIntent.Open(Single, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Single));

            var card = store.State.Card!;
            Assert.Equal(StudyCardScope.Sentence, card.Scope);
            Assert.Equal("\"What do you want to know?\"", card.Sentence);
            Assert.Equal(0, card.SentenceIndex);
            Assert.Equal(1, card.SentenceCount);
            Assert.Equal(0, card.RevealDepth);
            Assert.Equal(LlmStatus.NotConfigured, card.SentenceStatus);
            Assert.True(store.State.CardHeld);
            Assert.False(store.State.Follow);
            Assert.Equal(0, explainer.SentenceCalls);
        }

        [Fact]
        public void Too_short_a_line_gets_no_sentence_card_no_call_and_a_footer_notice()
        {
            var store = Store(true, out var explainer, out _, out _, new List<string>());
            var labels = new List<string>();
            store.ObserveLabels(label => labels.Add(label.Message));
            store.Dispatch(new StudyIntent.Open(TooShort, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(TooShort));

            Assert.Null(store.State.Card);
            Assert.Equal("Too short — tap a word", store.State.Notice);
            Assert.Equal(0, explainer.SentenceCalls);
            Assert.Contains(labels, l => l.StartsWith("Sentence card skipped", StringComparison.Ordinal));

            // A valid card later clears the notice.
            store.Dispatch(new StudyIntent.SentenceRequested(Single));
            Assert.NotNull(store.State.Card);
            Assert.Equal(string.Empty, store.State.Notice);
        }

        [Fact]
        public void Pressing_sentence_again_cycles_the_eligible_sentences_of_the_same_line()
        {
            var store = Store(false, out _, out _, out _, new List<string>());
            store.Dispatch(new StudyIntent.Open(Multi, Array.Empty<DialogueLine>()));

            store.Dispatch(new StudyIntent.SentenceRequested(Multi));
            Assert.Equal("\"The squalor here is unusual.", store.State.Card!.Sentence);
            Assert.Equal(0, store.State.Card.SentenceIndex);
            Assert.Equal(2, store.State.Card.SentenceCount);

            store.Dispatch(new StudyIntent.SentenceRequested(Multi));
            Assert.Equal("The children look happy today.\"", store.State.Card!.Sentence);
            Assert.Equal(1, store.State.Card.SentenceIndex);

            store.Dispatch(new StudyIntent.SentenceRequested(Multi));
            Assert.Equal(0, store.State.Card!.SentenceIndex);
        }

        [Fact]
        public async Task Configured_sentence_request_opens_at_the_attempt_step_and_show_meaning_makes_the_first_call()
        {
            var store = Store(true, out var explainer, out _, out _, new List<string>());
            explainer.Pending = new TaskCompletionSource<SentenceExplanation>();
            store.Dispatch(new StudyIntent.Open(Single, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Single));

            Assert.Equal(0, store.State.Card!.RevealDepth);
            Assert.Equal(LlmStatus.NotFetched, store.State.Card.SentenceStatus);
            Assert.Equal(0, explainer.SentenceCalls);

            // "Show meaning": step 1, the first LLM call.
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(1, store.State.Card!.RevealDepth);
            Assert.Equal(LlmStatus.Loading, store.State.Card.SentenceStatus);
            Assert.Equal(1, explainer.SentenceCalls);
            explainer.Pending.SetResult(explainer.Answer);
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (store.State.Card!.SentenceStatus != LlmStatus.Success && DateTime.UtcNow < deadline)
            {
                await Task.Delay(5);
            }

            Assert.Equal(LlmStatus.Success, store.State.Card!.SentenceStatus);
            Assert.Equal("Что?", store.State.Card.SentenceInfo!.Translation);
            Assert.Equal(1, explainer.SentenceCalls);

            // Step 2 (what to notice) is free; step 3 reveals the translation and counts it.
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(2, store.State.Card!.RevealDepth);
            Assert.Equal(0, store.State.TranslationStreak);
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(3, store.State.Card!.RevealDepth);
            Assert.True(store.State.Card.TranslationRevealed);
            Assert.Equal(1, store.State.TranslationStreak);
            Assert.Equal(1, explainer.SentenceCalls);

            // Dismiss and ask again: the cached answer is attached at the attempt step; "Show meaning"
            // reveals it at step 1 without a new LLM call.
            store.Dispatch(StudyIntent.DismissCard.Instance);
            store.Dispatch(new StudyIntent.SentenceRequested(Single));
            Assert.Equal(LlmStatus.Cached, store.State.Card!.SentenceStatus);
            Assert.Equal(0, store.State.Card.RevealDepth);
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(LlmStatus.Cached, store.State.Card!.SentenceStatus);
            Assert.Equal(1, store.State.Card.RevealDepth);
            Assert.Equal(1, explainer.SentenceCalls);
        }

        [Fact]
        public void Sentence_card_passes_the_preceding_sentence_as_context_and_marks_reply_options()
        {
            var store = Store(true, out var explainer, out _, out _, new List<string>());
            store.Dispatch(new StudyIntent.Open(Multi, new[] { Single }));
            store.Dispatch(new StudyIntent.SentenceRequested(Multi));
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal("\"The squalor here is unusual.", explainer.LastSentence);
            Assert.Equal(string.Empty, explainer.LastContext);

            store.Dispatch(new StudyIntent.SentenceRequested(Multi));
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal("The children look happy today.\"", explainer.LastSentence);
            Assert.Equal("\"The squalor here is unusual.", explainer.LastContext);

            store.Dispatch(new StudyIntent.SentenceRequested(Single, null, replyOption: true));
            Assert.True(store.State.Card!.IsReplyOption);
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.True(explainer.LastReplyOption);
        }

        [Fact]
        public async Task Sentence_request_error_is_reported_on_the_card()
        {
            var store = Store(true, out var explainer, out _, out _, new List<string>());
            explainer.Error = new LlmException("boom");
            store.Dispatch(new StudyIntent.Open(Single, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Single));
            store.Dispatch(StudyIntent.RevealNext.Instance);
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
            var next = new DialogueLine("Kim Kitsuragi", "\"The children look happy today.\"", 29, 394);
            store.Dispatch(new StudyIntent.Open(Single, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Single));

            store.Dispatch(new StudyIntent.CaptureChanged(next, Array.Empty<DialogueLine>()));

            Assert.NotNull(store.State.Card);
            Assert.Equal(StudyCardScope.Sentence, store.State.Card!.Scope);
            Assert.True(store.State.CardFromEarlierLine);
        }
    }
}

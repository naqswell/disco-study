using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DiscoStudy.Core;
using Xunit;

namespace DiscoStudy.Core.Tests
{
    public class SentenceSplitterWeakAbbreviationTests
    {
        [Fact]
        public void Weak_abbreviations_still_split_when_a_sentence_starts_after_them()
        {
            Assert.Equal(2, SentenceSplitter.Split("No. I won't.").Count);
            Assert.Equal(2, SentenceSplitter.Split("He brought tea, bread, etc. Then he left.").Count);
            Assert.Equal(2, SentenceSplitter.Split("It was late May. The rain came.").Count);
        }

        [Fact]
        public void Weak_abbreviations_join_before_digits_or_lowercase()
        {
            Assert.Single(SentenceSplitter.Split("No. 5 is the room."));
            Assert.Single(SentenceSplitter.Split("It opened on Jan. 5."));
            Assert.Equal(2, SentenceSplitter.Split("It opened on Jan. 5. We were there.").Count);
        }

        [Fact]
        public void Strong_abbreviations_and_initials_still_join()
        {
            Assert.Single(SentenceSplitter.Split("Ask Dr. Smith."));
            Assert.Equal(2, SentenceSplitter.Split("J. R. R. Tolkien wrote it. It is long.").Count);
        }
    }

    public class WordFormsIrregularTests
    {
        [Fact]
        public void Does_and_goes_resolve_to_do_and_go_before_the_s_candidate()
        {
            var does = WordForms.Candidates("does").ToList();
            Assert.True(does.IndexOf("do") >= 0 && does.IndexOf("do") < does.IndexOf("doe"));

            var goes = WordForms.Candidates("goes").ToList();
            Assert.True(goes.IndexOf("go") >= 0 && goes.IndexOf("go") < goes.IndexOf("goe"));
        }

        [Fact]
        public void Does_prefers_the_verb_do_over_the_noun_doe_in_the_dictionary()
        {
            var dictionary = WordNetDictionary.Load(new StringReader(
                "doe\tn\tfemale deer\tdoe\n" +
                "do\tv\tperform an action\t\n" +
                "go\tv\tmove from one place to another\t\n" +
                "goe\tx\tnot a word\t\n"));

            var senses = dictionary.Find("does");

            Assert.Single(senses);
            Assert.Equal("perform an action", senses[0].Gloss);
            Assert.Empty(dictionary.Lookup("goe"));
            Assert.Equal("go", dictionary.ExpandCandidates("goes").First(c => dictionary.Lookup(c).Count > 0));
        }
    }

    public class ReducerCardHeldTests
    {
        private static readonly DialogueLine Line = new DialogueLine("Kim Kitsuragi", "\"Yes?\"", 29, 121);

        private static StudyCard Card()
        {
            return new StudyCard(Line, "Yes", "yes", "yes", WordNetStatus.Found, Array.Empty<WordNetSense>(), LlmCard.NotInitialised());
        }

        private static TranscriptEntry Entry(int seq, string text)
        {
            return new TranscriptEntry(seq, TranscriptEntryKind.Line, new DialogueLine("Kim Kitsuragi", text, 29, 100 + seq), 0, DateTime.Now);
        }

        [Fact]
        public void Opening_a_card_while_browsing_does_not_claim_the_hold()
        {
            var transcript = new[] { Entry(1, "\"One\""), Entry(2, "\"Two\"") };
            var browsing = new StudyState(true, Line, Array.Empty<DialogueLine>(), null, 1, transcript, follow: false, cardHeld: false, unseen: 2);

            var shown = StudyReducer.Reduce(browsing, new StudyMsg.CardShown(2, Card()));
            Assert.False(shown.Follow);
            Assert.False(shown.CardHeld);
            Assert.Equal(2, shown.Unseen);

            // Dismissing keeps the reading position and the unseen count: no jump to latest.
            var dismissed = StudyReducer.Reduce(shown, StudyMsg.CardDismissed.Instance);
            Assert.Null(dismissed.Card);
            Assert.False(dismissed.Follow);
            Assert.False(dismissed.CardHeld);
            Assert.Equal(2, dismissed.Unseen);
        }

        [Fact]
        public void Opening_a_card_while_following_holds_the_view_and_dismiss_resumes_follow()
        {
            var transcript = new[] { Entry(1, "\"One\"") };
            var following = new StudyState(true, Line, Array.Empty<DialogueLine>(), null, 1, transcript, follow: true, cardHeld: false, unseen: 0);

            var shown = StudyReducer.Reduce(following, new StudyMsg.CardShown(2, Card()));
            Assert.False(shown.Follow);
            Assert.True(shown.CardHeld);

            var dismissed = StudyReducer.Reduce(shown, StudyMsg.CardDismissed.Instance);
            Assert.True(dismissed.Follow);
            Assert.False(dismissed.CardHeld);
            Assert.Equal(0, dismissed.Unseen);
        }

        [Fact]
        public void Replacing_a_held_card_with_another_card_keeps_the_hold()
        {
            var transcript = new[] { Entry(1, "\"One\"") };
            var held = new StudyState(true, Line, Array.Empty<DialogueLine>(), Card(), 2, transcript, follow: false, cardHeld: true, unseen: 0);

            var next = StudyReducer.Reduce(held, new StudyMsg.CardShown(3, Card()));
            Assert.False(next.Follow);
            Assert.True(next.CardHeld); // the new card replaces the held one, it is still holding the view

            var dismissed = StudyReducer.Reduce(next, StudyMsg.CardDismissed.Instance);
            Assert.True(dismissed.Follow); // dismissing the replacement resumes following
            Assert.False(dismissed.CardHeld);
            Assert.Equal(0, dismissed.Unseen);
        }

        [Fact]
        public void Replacing_a_card_while_browsing_still_does_not_claim_the_hold()
        {
            var transcript = new[] { Entry(1, "\"One\"") };
            var browsing = new StudyState(true, Line, Array.Empty<DialogueLine>(), Card(), 2, transcript, follow: false, cardHeld: false, unseen: 2);

            var next = StudyReducer.Reduce(browsing, new StudyMsg.CardShown(3, Card()));
            Assert.False(next.CardHeld);
            Assert.Equal(2, next.Unseen);
        }
    }

    public class TranslateGuardTests
    {
        private static readonly DialogueLine Line = new DialogueLine("Kim Kitsuragi", "\"What do you want to know?\"", 29, 121);

        private sealed class PendingTranslator : ITranslator
        {
            public int Calls { get; private set; }

            public TaskCompletionSource<string> Pending { get; } = new TaskCompletionSource<string>();

            public Task<string> TranslateAsync(string text, string sourceLanguage, string targetLanguage, CancellationToken cancellationToken = default)
            {
                Calls++;
                return Pending.Task;
            }
        }

        private sealed class NoExplainer : IExplainer
        {
            public Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default)
                => Task.FromResult(new LlmExplanation("m", "r", "t"));

            public Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default)
                => Task.FromResult(new SentenceExplanation("g", new[] { new SentenceChunk("c", "meaning") }, "t", "gr", "n", "tr"));
        }

        [Fact]
        public async Task Second_translate_tap_while_loading_is_ignored()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-trguard-" + Guid.NewGuid().ToString("N"));
            var translator = new PendingTranslator();
            var settings = new LlmSettings { TargetLanguage = "Russian", Model = "m", LearnerLevel = "B1" };
            var store = new StudyStore(new StudyDependencies(
                settings,
                WordNetDictionary.Load(new StringReader("yes\tn\tan affirmative\t\n")),
                new ExplanationCache(dir + "-c"),
                new NoExplainer(),
                "cfg",
                new SentenceCache(dir + "-s"),
                translator));
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Line));
            Assert.Equal(LlmStatus.NotConfigured, store.State.Card!.SentenceStatus);

            store.Dispatch(StudyIntent.TranslateTapped.Instance);
            store.Dispatch(StudyIntent.TranslateTapped.Instance);
            store.Dispatch(StudyIntent.TranslateTapped.Instance);
            Assert.Equal(LlmStatus.Loading, store.State.Card!.TranslationStatus);
            Assert.Equal(1, translator.Calls);

            translator.Pending.SetResult("Да?");
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (store.State.Card!.TranslationStatus != LlmStatus.Success && DateTime.UtcNow < deadline)
            {
                await Task.Delay(5);
            }

            Assert.Equal("Да?", store.State.Card!.Translation);
            Assert.Equal(1, translator.Calls);
        }
    }

    public class FreeWebTranslatorReviewTests
    {
        private sealed class Handler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

            public Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

            public int Calls { get; private set; }

            public Uri? LastUri { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Calls++;
                LastUri = request.RequestUri;
                return Task.FromResult(_respond(request));
            }
        }

        [Fact]
        public async Task English_target_is_a_noop_without_a_request()
        {
            var handler = new Handler(_ => throw new InvalidOperationException("must not be called"));
            using var translator = new FreeWebTranslator(new HttpClient(handler));

            var result = await translator.TranslateAsync("Hello", "en", "en");

            Assert.Equal("Hello", result);
            Assert.Equal(0, handler.Calls);
        }

        [Fact]
        public async Task Non_english_source_to_english_target_calls_the_endpoint()
        {
            var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[[[\"The dog is tired.\",\"Der Hund ist müde.\",null]],null,\"de\"]", System.Text.Encoding.UTF8, "application/json"),
            });
            using var translator = new FreeWebTranslator(new HttpClient(handler));

            var result = await translator.TranslateAsync("Der Hund ist müde.", "German", "English");

            Assert.Equal("The dog is tired.", result);
            Assert.Equal(1, handler.Calls);
            Assert.Contains("sl=de", handler.LastUri!.Query);
            Assert.Contains("tl=en", handler.LastUri.Query);
        }

        [Fact]
        public async Task Non_success_status_throws_LlmException_with_the_code()
        {
            var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
            using var translator = new FreeWebTranslator(new HttpClient(handler));

            var error = await Assert.ThrowsAsync<LlmException>(() => translator.TranslateAsync("Hello", "en", "Russian"));
            Assert.Contains("500", error.Message);
        }

        [Fact]
        public async Task Caller_cancellation_is_not_reported_as_a_timeout()
        {
            var handler = new Handler(_ => throw new OperationCanceledException());
            using var translator = new FreeWebTranslator(new HttpClient(handler));
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => translator.TranslateAsync("Hello", "en", "Russian", cts.Token));
        }
    }

    public class CacheBeforeExplainerTests
    {
        private static readonly DialogueLine Line = new DialogueLine("Kim Kitsuragi", "\"What do you want to know?\"", 29, 121);

        private sealed class NullExplainer : IExplainer
        {
            public Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default)
                => throw new InvalidOperationException("must not be called");

            public Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default)
                => throw new InvalidOperationException("must not be called");
        }

        [Fact]
        public void Cached_word_answer_is_served_even_without_an_explainer()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-cachefirst-" + Guid.NewGuid().ToString("N"));
            var settings = new LlmSettings { TargetLanguage = "Russian", Model = "m", LearnerLevel = "B1" };
            var cache = new ExplanationCache(dir + "-c");
            var key = ExplanationCache.BuildKey("Russian", "m", Line.Key, "Yes", "B1", StudyPrompts.Version, "English");
            cache.Set(key, new LlmExplanation("ответ да", "Is that right?", "Да?"));
            var store = new StudyStore(new StudyDependencies(settings, WordNetDictionary.Load(new StringReader("yes\tn\tan affirmative\t\n")), cache, null, "cfg", null));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "Yes"));

            Assert.Equal(LlmStatus.Cached, store.State.Card!.Llm.Status);
            Assert.Equal("ответ да", store.State.Card.Llm.Explanation!.MeaningHere);
        }

        [Fact]
        public void Cached_sentence_answer_is_served_even_without_an_explainer()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-cachefirst-s-" + Guid.NewGuid().ToString("N"));
            var settings = new LlmSettings { TargetLanguage = "Russian", Model = "m", LearnerLevel = "B1" };
            var cache = new SentenceCache(dir + "-s");
            var key = SentenceCache.BuildKey("Russian", "m", Line.Key, 0, Line.Text, "B1", StudyPrompts.Version, "English");
            cache.Set(key, new SentenceExplanation("Is that right?", new[] { new SentenceChunk("Yes?", "a short question") }, "neutral", "short question", "rising tone", "Да?"));
            var store = new StudyStore(new StudyDependencies(settings, null, null, null, "cfg", cache));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Line));

            Assert.Equal(LlmStatus.Cached, store.State.Card!.SentenceStatus);
            Assert.Equal("Да?", store.State.Card.SentenceInfo!.Translation);
        }
    }

    public class PromptNormalizationAndLimitTests
    {
        [Fact]
        public void Learner_level_is_trimmed_and_defaulted()
        {
            Assert.Equal(StudyPrompts.System("Russian", "B1"), StudyPrompts.System("Russian", " B1 "));
            Assert.Contains("B1", StudyPrompts.SystemSentence("Russian", ""));
            Assert.Contains("Learner level: B1", StudyPrompts.UserSentence("Russian", "  ", "Kim", "\"Yes?\""));
        }

        [Fact]
        public async Task Client_sends_max_tokens_and_the_normalized_level()
        {
            string? body = null;
            var handler = new OpenAiCompatibleClientTests_stub((request, text) =>
            {
                body = text;
                var content = "{\"gist\":\"Is that right?\",\"clauses\":[],\"translation\":\"Да?\"}";
                var response = JsonSerializer.Serialize(new { choices = new[] { new { message = new { content } } } });
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
            });
            var settings = new LlmSettings { BaseUrl = "https://llm.example/v1", ApiKey = "k", Model = "m", TargetLanguage = "Russian", LearnerLevel = " A2 " };
            using var client = new OpenAiCompatibleClient(settings, new HttpClient(handler));

            await client.ExplainSentenceAsync("Kim", "\"Yes?\"");

            Assert.Contains("\"max_tokens\":560", body);
            Assert.Contains("A2", body);
            Assert.DoesNotContain(" B1 ", body);
        }

        private sealed class OpenAiCompatibleClientTests_stub : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, string, HttpResponseMessage> _respond;

            public OpenAiCompatibleClientTests_stub(Func<HttpRequestMessage, string, HttpResponseMessage> respond) => _respond = respond;

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var body = request.Content != null ? await request.Content.ReadAsStringAsync() : string.Empty;
                return _respond(request, body);
            }
        }
    }
}

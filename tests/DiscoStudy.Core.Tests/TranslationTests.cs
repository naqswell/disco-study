using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DiscoStudy.Core;
using Xunit;

namespace DiscoStudy.Core.Tests
{
    public class FreeWebTranslatorTests
    {
        private sealed class StubHandler : HttpMessageHandler
        {
            private readonly string _response;

            public StubHandler(string response) => _response = response;

            public Uri? LastUri { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                LastUri = request.RequestUri;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(_response, Encoding.UTF8, "application/json"),
                });
            }
        }

        [Fact]
        public void Parses_the_nested_translation_response()
        {
            var body = "[[[\"Да?\",\"\\\"Yes?\\\"\",null,null,10],[\"\",\"\",null,null,0]],null,\"en\",null,null,null,1]";

            Assert.Equal("Да?", FreeWebTranslator.ParseTranslation(body));
        }

        [Fact]
        public void Concatenates_multiple_segments()
        {
            var body = "[[[\"Привет, \",\"Hello, \",null],[\"мир!\",\"world!\",null]],null,\"en\"]";

            Assert.Equal("Привет, мир!", FreeWebTranslator.ParseTranslation(body));
        }

        [Fact]
        public void Parses_the_flat_string_array_response()
        {
            Assert.Equal("Да?", FreeWebTranslator.ParseTranslation("[\"Да?\"]"));
        }

        [Fact]
        public void Invalid_json_gives_empty_text()
        {
            Assert.Equal(string.Empty, FreeWebTranslator.ParseTranslation("not json"));
            Assert.Equal(string.Empty, FreeWebTranslator.ParseTranslation(""));
        }

        [Fact]
        public void Maps_language_names_to_codes()
        {
            Assert.Equal("ru", FreeWebTranslator.LanguageCode("Russian"));
            Assert.Equal("tr", FreeWebTranslator.LanguageCode("Turkish"));
            Assert.Equal("en", FreeWebTranslator.LanguageCode("English"));
            Assert.Equal("zh-CN", FreeWebTranslator.LanguageCode("Chinese"));
            Assert.Equal("pl", FreeWebTranslator.LanguageCode("Polish"));
        }

        [Fact]
        public async Task Calls_the_web_endpoint_and_returns_the_translation()
        {
            var handler = new StubHandler("[[[\"Что вы хотите знать?\",\"What do you want to know?\",null]],null,\"en\"]");
            using var translator = new FreeWebTranslator(new HttpClient(handler));

            var result = await translator.TranslateAsync("What do you want to know?", "English", "Russian");

            Assert.Equal("Что вы хотите знать?", result);
            Assert.Contains("client=dict-chrome-ex", handler.LastUri!.Query);
            Assert.Contains("sl=en", handler.LastUri.Query);
            Assert.Contains("tl=ru", handler.LastUri.Query);
            Assert.Contains("q=What%20do%20you%20want%20to%20know%3F", handler.LastUri.Query);
        }

        [Fact]
        public async Task Empty_response_throws_LlmException()
        {
            using var translator = new FreeWebTranslator(new HttpClient(new StubHandler("[[[\"\",\"x\",null]]]")));

            await Assert.ThrowsAsync<LlmException>(() => translator.TranslateAsync("Hello", "English", "Russian"));
        }
    }

    public class TranslateAndExplainStoreTests
    {
        private static readonly DialogueLine Line = new DialogueLine("Kim Kitsuragi", "\"What do you want to know?\"", 29, 393);

        private sealed class FakeTranslator : ITranslator
        {
            public int Calls { get; private set; }

            public string? LastText { get; private set; }

            public string? LastTarget { get; private set; }

            public Exception? Error { get; set; }

            public string Answer { get; set; } = "Что вы хотите знать?";

            public Task<string> TranslateAsync(string text, string sourceLanguage, string targetLanguage, CancellationToken cancellationToken = default)
            {
                Calls++;
                LastText = text;
                LastTarget = targetLanguage;
                if (Error != null)
                {
                    return Task.FromException<string>(Error);
                }

                return Task.FromResult(Answer);
            }
        }

        private sealed class FakeExplainer : IExplainer
        {
            public int SentenceCalls { get; private set; }

            public Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default)
                => Task.FromResult(new LlmExplanation("m", "r", "t"));

            public Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default)
            {
                SentenceCalls++;
                return Task.FromResult(new SentenceExplanation("g", new[] { new SentenceChunk("c", "meaning") }, "tone", "grammar", "notice", "tr"));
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

        private static StudyStore Store(bool configured, out FakeTranslator translator, out FakeExplainer explainer, List<string> labels)
        {
            translator = new FakeTranslator();
            explainer = new FakeExplainer();
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-tr-" + Guid.NewGuid().ToString("N"));
            var store = new StudyStore(new StudyDependencies(
                Settings(configured),
                WordNetDictionary.Load(new StringReader("know\tn\tbe aware\t\n")),
                new ExplanationCache(dir),
                explainer,
                "cfg",
                new SentenceCache(dir + "-s"),
                translator));
            store.ObserveLabels(l => labels.Add(l.Message));
            return store;
        }

        private static async Task WaitUntilAsync(Func<bool> condition)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!condition())
            {
                if (DateTime.UtcNow >= deadline)
                {
                    throw new TimeoutException("Condition was not met in time.");
                }

                await Task.Delay(5);
            }
        }

        [Fact]
        public async Task Translate_chip_translates_the_sentence_without_an_llm_key()
        {
            var labels = new List<string>();
            var store = Store(false, out var translator, out _, labels);
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Line));
            Assert.Null(store.State.Card!.TranslationStatus);

            store.Dispatch(StudyIntent.TranslateTapped.Instance);
            await WaitUntilAsync(() => store.State.Card!.TranslationStatus == LlmStatus.Success);

            Assert.Equal("Что вы хотите знать?", store.State.Card!.Translation);
            Assert.Equal("What do you want to know?", translator.LastText);
            Assert.Equal("Russian", translator.LastTarget);
            Assert.Contains(labels, l => l.StartsWith("Translation shown"));

            // A second tap re-translates; press T again only after a dismissal/error per the view rule.
            store.Dispatch(StudyIntent.TranslateTapped.Instance);
            await WaitUntilAsync(() => translator.Calls == 2);
        }

        [Fact]
        public async Task Translate_chip_on_a_word_card_translates_the_whole_line()
        {
            var store = Store(false, out var translator, out _, new List<string>());
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "know"));

            store.Dispatch(StudyIntent.TranslateTapped.Instance);
            await WaitUntilAsync(() => store.State.Card!.TranslationStatus == LlmStatus.Success);

            Assert.Equal("What do you want to know?", translator.LastText);
            Assert.Equal(StudyCardScope.Word, store.State.Card!.Scope);
        }

        [Fact]
        public async Task Translation_error_is_shown_on_the_card()
        {
            var store = Store(false, out var translator, out _, new List<string>());
            translator.Error = new LlmException("offline");
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Line));

            store.Dispatch(StudyIntent.TranslateTapped.Instance);
            await WaitUntilAsync(() => store.State.Card!.TranslationStatus == LlmStatus.Error);

            Assert.Contains("offline", store.State.Card!.TranslationError);
        }

        [Fact]
        public void Explain_grammar_chip_on_a_word_card_opens_the_sentence_card()
        {
            var store = Store(true, out _, out var explainer, new List<string>());
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "know"));
            Assert.Equal(StudyCardScope.Word, store.State.Card!.Scope);

            store.Dispatch(StudyIntent.ExplainGrammarTapped.Instance);

            // The sentence card opens at the attempt step; the first "Show meaning" is the first call.
            Assert.Equal(StudyCardScope.Sentence, store.State.Card!.Scope);
            Assert.Equal("\"What do you want to know?\"", store.State.Card!.Sentence);
            Assert.Equal(0, explainer.SentenceCalls);
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(1, explainer.SentenceCalls);
        }

        [Fact]
        public void Explain_grammar_chip_without_ai_shows_a_hint_on_the_sentence_card()
        {
            var store = Store(false, out _, out var explainer, new List<string>());
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Line));
            Assert.Equal(string.Empty, store.State.Card!.ActionHint);

            store.Dispatch(StudyIntent.ExplainGrammarTapped.Instance);

            Assert.Contains("Llm.ApiKey", store.State.Card!.ActionHint);
            Assert.Equal(0, explainer.SentenceCalls);
        }

        [Fact]
        public void Offline_llm_still_exposes_translation_and_hint_fields_on_word_card()
        {
            var store = Store(false, out _, out _, new List<string>());
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "know"));

            Assert.Equal(LlmStatus.NotConfigured, store.State.Card!.Llm.Status);
            Assert.Null(store.State.Card!.TranslationStatus);
            Assert.Equal(StudyCardScope.Word, store.State.Card!.Scope);
        }
    }
}

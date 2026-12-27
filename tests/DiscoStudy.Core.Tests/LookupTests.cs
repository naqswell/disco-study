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
    public class WordNetDictionaryTests
    {
        private const string SampleTsv =
            "yes\tn\tan affirmative; \"I was hoping for a yes\"\t\n" +
            "case\tn\ta legal proceeding\tlawsuit, suit, cause\n" +
            "case\tn\ta portable container\t\n" +
            "child\tn\ta young person\tkid, minor\n" +
            "children\tx\tchild\t\n" +
            "go\tv\tmove from one place to another\t\n" +
            "went\tx\tgo\t\n" +
            "hope\tv\tto want something to happen\t\n" +
            "stop\tv\tto come to an end\t\n" +
            "stopped\tx\tstop\t\n";

        private static WordNetDictionary LoadSample() => WordNetDictionary.Load(new StringReader(SampleTsv));

        [Fact]
        public void Exact_lookup_returns_all_senses_in_order()
        {
            var dictionary = LoadSample();
            var senses = dictionary.Find("case");

            Assert.Equal(2, senses.Count);
            Assert.Equal("noun", senses[0].PartOfSpeech);
            Assert.Equal("a legal proceeding", senses[0].Gloss);
            Assert.Equal(new[] { "lawsuit", "suit", "cause" }, senses[0].Synonyms.ToArray());
            Assert.Empty(senses[1].Synonyms);
        }

        [Fact]
        public void Find_lowercases_and_strips_token_punctuation()
        {
            Assert.Single(LoadSample().Find("Yes?"));
            Assert.Single(LoadSample().Find("\"yes,\""));
        }

        [Fact]
        public void Irregular_forms_use_the_exception_table()
        {
            var dictionary = LoadSample();
            Assert.Equal("a young person", dictionary.Find("children")[0].Gloss);
            Assert.Equal("kid, minor", string.Join(", ", dictionary.Find("children")[0].Synonyms));
            Assert.Single(dictionary.Find("went"));
            Assert.Equal("move from one place to another", dictionary.Find("went")[0].Gloss);
        }

        [Fact]
        public void Regular_inflections_are_guessed()
        {
            var dictionary = LoadSample();
            Assert.Equal("to want something to happen", dictionary.Find("hoping")[0].Gloss);
            Assert.Equal(2, dictionary.Find("cases").Count);
            Assert.Equal("to come to an end", dictionary.Find("stopped")[0].Gloss);
        }

        [Fact]
        public void Possessive_is_stripped()
        {
            var dictionary = LoadSample();
            Assert.Equal("a legal proceeding", dictionary.Find("case's")[0].Gloss);
        }

        [Fact]
        public void Unknown_words_return_empty()
        {
            Assert.Empty(LoadSample().Find("zzzzqx"));
            Assert.Empty(LoadSample().Find(""));
            Assert.Empty(LoadSample().Find(null));
        }

        [Fact]
        public void Candidates_keep_order_and_do_not_duplicate()
        {
            var candidates = WordForms.Candidates("stopped").ToArray();

            Assert.Equal("stopped", candidates[0]);
            Assert.Contains("stop", candidates);
            Assert.Equal(candidates.Length, candidates.Distinct().Count());
        }
    }

    public class LlmExplanationTests
    {
        [Fact]
        public void Parses_plain_json()
        {
            var explanation = LlmExplanation.FromModelContent(
                "{\"word_meaning\":\"affirmative answer\",\"rephrase\":\"What is it?\",\"translation\":\"Что?\"}");

            Assert.Equal("affirmative answer", explanation.MeaningHere);
            Assert.Equal("What is it?", explanation.Rephrase);
            Assert.Equal("Что?", explanation.Translation);
            Assert.False(explanation.IsEmpty);
        }

        [Fact]
        public void Parses_json_inside_code_fence_and_prose()
        {
            var content = "Sure!\n```json\n{\n  \"word_meaning\": \"m\",\n  \"rephrase\": \"r\",\n  \"translation\": \"t\"\n}\n```\n";
            var explanation = LlmExplanation.FromModelContent(content);

            Assert.Equal("m", explanation.MeaningHere);
            Assert.Equal("r", explanation.Rephrase);
            Assert.Equal("t", explanation.Translation);
        }

        [Fact]
        public void Non_json_content_is_kept_as_translation_text()
        {
            var explanation = LlmExplanation.FromModelContent("just some text");

            Assert.Equal(string.Empty, explanation.MeaningHere);
            Assert.Equal("just some text", explanation.Translation);
        }

        [Fact]
        public void Null_or_empty_is_empty()
        {
            Assert.True(LlmExplanation.FromModelContent(null).IsEmpty);
            Assert.True(LlmExplanation.FromModelContent("   ").IsEmpty);
        }
    }

    public class StudyPromptsTests
    {
        [Fact]
        public void Prompts_carry_the_target_language_and_inputs()
        {
            var system = StudyPrompts.System("Turkish");
            var user = StudyPrompts.User("Turkish", "B1", "Kim Kitsuragi", "\"Yes?\"", "affirmative");

            Assert.Contains("Turkish", system);
            Assert.DoesNotContain("Russian", system);
            Assert.Contains("Turkish", user);
            Assert.Contains("Kim Kitsuragi", user);
            Assert.Contains("\"Yes?\"", user);
            Assert.Contains("affirmative", user);
        }
    }

    internal sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, string, HttpResponseMessage> _respond;

        public StubHandler(Func<HttpRequestMessage, string, HttpResponseMessage> respond) => _respond = respond;

        public HttpRequestMessage? LastRequest { get; private set; }

        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content != null ? await request.Content.ReadAsStringAsync() : string.Empty;
            LastRequest = request;
            LastBody = body;
            return _respond(request, body);
        }
    }

    public class OpenAiCompatibleClientTests
    {
        private static LlmSettings Settings() => new LlmSettings
        {
            BaseUrl = "https://llm.example/v1/",
            ApiKey = "test-key",
            Model = "test-model",
            TargetLanguage = "Russian",
            LearnerLevel = "B1",
        };

        [Fact]
        public async Task Sends_chat_completion_and_parses_the_card()
        {
            string? capturedAuth = null;
            string? capturedBody = null;
            var handler = new StubHandler((request, body) =>
            {
                capturedAuth = request.Headers.Authorization?.ToString();
                capturedBody = body;
                var content = "{\"word_meaning\":\"ответ да\",\"rephrase\":\"What do you want?\",\"translation\":\"Да?\"}";
                var response = JsonSerializer.Serialize(new { choices = new[] { new { message = new { content } } } });
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
            });
            using var client = new OpenAiCompatibleClient(Settings(), new HttpClient(handler));

            var explanation = await client.ExplainAsync("Kim Kitsuragi", "\"Yes?\"", "Yes");

            Assert.Equal("Bearer test-key", capturedAuth);
            Assert.Contains("/chat/completions", handler.LastRequest!.RequestUri!.ToString());
            Assert.Contains("test-model", capturedBody);
            Assert.Contains("Russian", capturedBody);
            Assert.Contains("Kim Kitsuragi", capturedBody);
            Assert.Equal("ответ да", explanation.MeaningHere);
            Assert.Equal("Да?", explanation.Translation);
        }

        [Fact]
        public async Task Non_success_status_throws_LlmException_with_snippet()
        {
            var handler = new StubHandler((_, _) => new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent("{\"error\":\"bad key\"}", Encoding.UTF8, "application/json"),
            });
            using var client = new OpenAiCompatibleClient(Settings(), new HttpClient(handler));

            var error = await Assert.ThrowsAsync<LlmException>(() => client.ExplainAsync("", "\"Yes?\"", "Yes"));
            Assert.Contains("401", error.Message);
            Assert.Contains("bad key", error.Message);
        }

        [Fact]
        public async Task Unconfigured_client_throws_without_calling_network()
        {
            var settings = Settings();
            settings.ApiKey = "";
            var handler = new StubHandler((_, _) => throw new InvalidOperationException("must not be called"));
            using var client = new OpenAiCompatibleClient(settings, new HttpClient(handler));

            await Assert.ThrowsAsync<LlmException>(() => client.ExplainAsync("", "line", "word"));
        }
    }

    public class ExplanationCacheTests
    {
        [Fact]
        public void Round_trips_and_separates_languages()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-cache-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                var cache = new ExplanationCache(dir);
                var keyRu = ExplanationCache.BuildKey("Russian", "m", "29:121", "Yes");
                var keyTr = ExplanationCache.BuildKey("Turkish", "m", "29:121", "Yes");
                Assert.NotEqual(keyRu, keyTr);
                Assert.False(cache.TryGet(keyRu, out _));

                cache.Set(keyRu, new LlmExplanation("m", "r", "t"));
                Assert.True(cache.TryGet(keyRu, out var loaded));
                Assert.Equal("m", loaded.MeaningHere);
                Assert.Equal("r", loaded.Rephrase);
                Assert.Equal("t", loaded.Translation);
                Assert.False(cache.TryGet(keyTr, out _));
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
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DiscoStudy.Core;
using Xunit;

namespace DiscoStudy.Core.Tests
{
    public class AppleIntelligenceTests
    {
        private const string SampleTsv =
            "children\tx\tchild\t\n" +
            "child\tn\ta young person\tkid, minor\n";

        private static readonly DialogueLine Line = new DialogueLine("Kim Kitsuragi", "\"Yes?\"", 29, 121);

        private sealed class FakeRunner : IAppleIntelligenceRunner
        {
            public List<string> Replies { get; } = new List<string>();

            public int Calls { get; private set; }

            public string? LastSystem { get; private set; }

            public string? LastUser { get; private set; }

            public int LastMaxTokens { get; private set; }

            public string? LastKind { get; private set; }

            public Task<AppleIntelligenceProbe> ProbeAsync(CancellationToken cancellationToken = default)
            {
                return Task.FromResult(new AppleIntelligenceProbe(true));
            }

            public Task<string> CompleteAsync(string kind, string systemPrompt, string userPrompt, int maxTokens, CancellationToken cancellationToken = default)
            {
                Calls++;
                LastKind = kind;
                LastSystem = systemPrompt;
                LastUser = userPrompt;
                LastMaxTokens = maxTokens;
                var reply = Replies.Count > 0 ? Replies[Math.Min(Calls - 1, Replies.Count - 1)] : "{}";
                return Task.FromResult(reply);
            }
        }

        [Fact]
        public void Provider_resolution_prefers_apple_in_auto_and_honours_explicit_choices()
        {
            var autoWithApple = new LlmSettings { Provider = LlmProvider.Auto, AppleIntelligenceAvailable = true, ApiKey = "" };
            Assert.Equal(ResolvedLlmProvider.AppleIntelligence, autoWithApple.ResolvedProvider);
            Assert.True(autoWithApple.IsConfigured);
            Assert.Equal("apple-intelligence", autoWithApple.ActiveModel);

            // Auto still picks Apple Intelligence when an OpenAI key is present; the user can force openai.
            var autoWithKey = new LlmSettings { Provider = LlmProvider.Auto, AppleIntelligenceAvailable = true, ApiKey = "k", Model = "gpt-4o-mini" };
            Assert.Equal(ResolvedLlmProvider.AppleIntelligence, autoWithKey.ResolvedProvider);

            var autoWithoutApple = new LlmSettings { Provider = LlmProvider.Auto, AppleIntelligenceAvailable = false, ApiKey = "" };
            Assert.Equal(ResolvedLlmProvider.None, autoWithoutApple.ResolvedProvider);
            Assert.False(autoWithoutApple.IsConfigured);

            var autoFallback = new LlmSettings { Provider = LlmProvider.Auto, AppleIntelligenceAvailable = false, ApiKey = "k", Model = "gpt-4o-mini" };
            Assert.Equal(ResolvedLlmProvider.OpenAiCompatible, autoFallback.ResolvedProvider);
            Assert.Equal("gpt-4o-mini", autoFallback.ActiveModel);

            var forceOpenAi = new LlmSettings { Provider = LlmProvider.OpenAiCompatible, AppleIntelligenceAvailable = true, ApiKey = "k", Model = "m" };
            Assert.Equal(ResolvedLlmProvider.OpenAiCompatible, forceOpenAi.ResolvedProvider);
            Assert.Equal("m", forceOpenAi.ActiveModel);

            var forceAppleUnavailableWithKey = new LlmSettings { Provider = LlmProvider.AppleIntelligence, AppleIntelligenceAvailable = false, ApiKey = "k", Model = "m" };
            Assert.Equal(ResolvedLlmProvider.None, forceAppleUnavailableWithKey.ResolvedProvider);
            Assert.False(forceAppleUnavailableWithKey.IsConfigured);

            var forceAppleAvailable = new LlmSettings { Provider = LlmProvider.AppleIntelligence, AppleIntelligenceAvailable = true, ApiKey = "" };
            Assert.Equal(ResolvedLlmProvider.AppleIntelligence, forceAppleAvailable.ResolvedProvider);
            Assert.True(forceAppleAvailable.IsConfigured);
        }

        [Fact]
        public async Task Apple_client_uses_the_same_prompts_and_parses_word_and_sentence_answers()
        {
            var settings = new LlmSettings
            {
                AppleIntelligenceAvailable = true,
                TargetLanguage = "Russian",
                LearnerLevel = "B1",
            };
            var runner = new FakeRunner();
            runner.Replies.Add("{\"is_name\":false,\"word_meaning\":\"ребёнок\",\"rephrase\":\"Are there children?\",\"translation\":\"Дети?\"}");
            runner.Replies.Add("{\"gist\":\"Is that so?\",\"chunks\":[{\"text\":\"Yes?\",\"plain\":\"a short question\"}],\"grammar\":\"question\",\"notice\":\"rising tone\",\"tone\":\"neutral\",\"translation\":\"Да?\"}");
            var client = new AppleIntelligenceClient(settings, runner);

            var word = await client.ExplainAsync("Kim Kitsuragi", "\"Yes?\"", "children", replyOption: true);

            Assert.Equal(1, runner.Calls);
            Assert.Equal("word", runner.LastKind);
            Assert.Equal(400, runner.LastMaxTokens);
            Assert.Equal(StudyPrompts.System("Russian", "B1"), runner.LastSystem);
            Assert.Equal(StudyPrompts.User("Russian", "B1", "Kim Kitsuragi", "\"Yes?\"", "children", true), runner.LastUser);
            Assert.Equal("ребёнок", word.MeaningHere);
            Assert.Equal("Are there children?", word.Rephrase);
            Assert.Equal("Дети?", word.Translation);
            Assert.False(word.IsName);

            var sentence = await client.ExplainSentenceAsync("Kim Kitsuragi", "Yes?", "Context line.", replyOption: false);

            Assert.Equal(2, runner.Calls);
            Assert.Equal("sentence", runner.LastKind);
            Assert.Equal(560, runner.LastMaxTokens);
            Assert.Equal(StudyPrompts.SystemSentence("Russian", "B1"), runner.LastSystem);
            Assert.Equal(StudyPrompts.UserSentence("Russian", "B1", "Kim Kitsuragi", "Yes?", "Context line.", false), runner.LastUser);
            Assert.Equal("Is that so?", sentence.Gist);
            Assert.Equal("Да?", sentence.Translation);
            Assert.Single(sentence.Chunks);
        }

        [Fact]
        public async Task Apple_client_rejects_an_empty_answer()
        {
            var settings = new LlmSettings { AppleIntelligenceAvailable = true };
            var runner = new FakeRunner();
            runner.Replies.Add("{}");
            var client = new AppleIntelligenceClient(settings, runner);

            await Assert.ThrowsAsync<LlmException>(() => client.ExplainAsync("Kim", "line", "word"));
        }

        [Fact]
        public async Task Study_store_uses_apple_intelligence_without_an_api_key_and_caches_under_its_own_model_key()
        {
            var settings = new LlmSettings
            {
                Provider = LlmProvider.Auto,
                AppleIntelligenceAvailable = true,
                ApiKey = string.Empty,
                Model = "gpt-4o-mini",
                TargetLanguage = "Russian",
                LearnerLevel = "B1",
            };
            var runner = new FakeRunner();
            runner.Replies.Add("{\"word_meaning\":\"ребёнок\",\"rephrase\":\"Are there children?\",\"translation\":\"Дети?\"}");
            var cacheDir = Path.Combine(Path.GetTempPath(), "discostudy-apple-cache-" + Guid.NewGuid().ToString("N"));
            try
            {
                var dictionary = WordNetDictionary.Load(new StringReader(SampleTsv));
                var cache = new ExplanationCache(cacheDir);
                using var store = new StudyStore(
                    new StudyDependencies(settings, dictionary, cache, new AppleIntelligenceClient(settings, runner), "cfg"));

                store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
                store.Dispatch(new StudyIntent.WordTapped(Line, "children"));
                Assert.Equal(LlmStatus.NotFetched, store.State.Card!.Llm.Status); // not NotConfigured: Apple needs no API key

                store.Dispatch(StudyIntent.RevealNext.Instance);
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (store.State.Card!.Llm.Status != LlmStatus.Success && DateTime.UtcNow < deadline)
                {
                    await Task.Delay(5);
                }

                Assert.Equal(1, runner.Calls);
                Assert.Equal(LlmStatus.Success, store.State.Card!.Llm.Status);
                Assert.Equal("ребёнок", store.State.Card.Llm.Explanation!.MeaningHere);
                var key = ExplanationCache.BuildKey("Russian", "apple-intelligence", Line.Key, "children", "B1", StudyPrompts.Version, settings.LearnLanguage);
                Assert.True(cache.TryGet(key, out var cached));
                Assert.Equal("ребёнок", cached.MeaningHere);
                var remoteKey = ExplanationCache.BuildKey("Russian", "gpt-4o-mini", Line.Key, "children", "B1", StudyPrompts.Version, settings.LearnLanguage);
                Assert.False(cache.TryGet(remoteKey, out _));
            }
            finally
            {
                try
                {
                    if (Directory.Exists(cacheDir))
                    {
                        Directory.Delete(cacheDir, true);
                    }
                }
                catch (IOException)
                {
                }
            }
        }

        [Fact]
        public async Task Process_runner_probe_reports_a_missing_helper_as_unavailable()
        {
            var missing = Path.Combine(Path.GetTempPath(), "discostudy-missing-ai-" + Guid.NewGuid().ToString("N"));
            var runner = new ProcessAppleIntelligenceRunner(missing, 5);

            var probe = await runner.ProbeAsync();

            Assert.False(probe.Available);
            Assert.Contains("helper not found", probe.Reason);
            await Assert.ThrowsAsync<LlmException>(() => runner.CompleteAsync("word", "system", "user", 100));
        }
    }
}

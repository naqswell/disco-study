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
    public class LlmRouterTests
    {
        private sealed class TaggedExplainer : IExplainer, IDisposable
        {
            public TaggedExplainer(string tag) => Tag = tag;

            public string Tag { get; }

            public int Calls { get; private set; }

            public bool Disposed { get; private set; }

            public Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default)
            {
                Calls++;
                return Task.FromResult(new LlmExplanation(Tag, "r", "t"));
            }

            public Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default)
            {
                Calls++;
                return Task.FromResult(new SentenceExplanation(Tag, Array.Empty<SentenceChunk>(), "t", "g", "n", "tr"));
            }

            public void Dispose() => Disposed = true;
        }

        [Fact]
        public async Task Routes_each_request_by_the_live_resolved_provider()
        {
            var settings = new LlmSettings
            {
                Provider = LlmProvider.Auto,
                AppleIntelligenceAvailable = true,
                ApiKey = "key",
                BaseUrl = "https://llm.example/v1",
                Model = "m",
            };
            var apple = new TaggedExplainer("apple");
            var openAi = new TaggedExplainer("openai");
            using var router = new LlmRouter(settings, apple, openAi);

            var first = await router.ExplainAsync("Kim", "line", "word");
            Assert.Equal("apple", first.MeaningHere);
            Assert.Equal(1, apple.Calls);
            Assert.Equal(0, openAi.Calls);

            settings.Provider = LlmProvider.OpenAiCompatible;
            var word = await router.ExplainAsync("Kim", "line", "word");
            var sentence = await router.ExplainSentenceAsync("Kim", "A whole sentence.");
            Assert.Equal("openai", word.MeaningHere);
            Assert.Equal("openai", sentence.Gist);
            Assert.Equal(1, apple.Calls);
            Assert.Equal(2, openAi.Calls);

            settings.Provider = LlmProvider.Auto;
            settings.AppleIntelligenceAvailable = false;
            var fallback = await router.ExplainAsync("Kim", "line", "word");
            Assert.Equal("openai", fallback.MeaningHere);
            Assert.Equal(3, openAi.Calls);
        }

        [Fact]
        public async Task Throws_when_no_provider_is_configured()
        {
            var settings = new LlmSettings
            {
                Provider = LlmProvider.Auto,
                AppleIntelligenceAvailable = false,
                ApiKey = string.Empty,
            };
            var apple = new TaggedExplainer("apple");
            var openAi = new TaggedExplainer("openai");
            using var router = new LlmRouter(settings, apple, openAi);

            var error = await Assert.ThrowsAsync<LlmException>(() => router.ExplainAsync("Kim", "line", "word"));
            Assert.Contains("not configured", error.Message);
            Assert.Equal(0, apple.Calls);
            Assert.Equal(0, openAi.Calls);
        }

        [Fact]
        public async Task Apple_forced_without_availability_is_not_configured()
        {
            var settings = new LlmSettings
            {
                Provider = LlmProvider.AppleIntelligence,
                AppleIntelligenceAvailable = false,
                ApiKey = "key",
            };
            var apple = new TaggedExplainer("apple");
            var openAi = new TaggedExplainer("openai");
            using var router = new LlmRouter(settings, apple, openAi);

            await Assert.ThrowsAsync<LlmException>(() => router.ExplainAsync("Kim", "line", "word"));
            Assert.Equal(0, apple.Calls);
            Assert.Equal(0, openAi.Calls);
        }

        [Fact]
        public void Dispose_disposes_both_clients()
        {
            var settings = new LlmSettings();
            var apple = new TaggedExplainer("apple");
            var openAi = new TaggedExplainer("openai");
            var router = new LlmRouter(settings, apple, openAi);

            router.Dispose();

            Assert.True(apple.Disposed);
            Assert.True(openAi.Disposed);
        }
    }

    public class StudySettingsOptionsTests
    {
        [Fact]
        public void Presets_include_the_defaults_and_expected_languages()
        {
            Assert.Contains("Russian", StudySettingsOptions.TargetLanguages);
            Assert.Contains("English", StudySettingsOptions.LearnLanguages);
            Assert.Equal(StudyPrompts.DefaultLearnLanguage, StudySettingsOptions.LearnLanguages[0]);
            Assert.Contains(StudyPrompts.DefaultLearnerLevel, StudySettingsOptions.LearnerLevels);
            Assert.Equal(new[] { "A1", "A2", "B1", "B2", "C1", "C2" }, StudySettingsOptions.LearnerLevels);
            Assert.Contains("gpt-4o-mini", StudySettingsOptions.ModelPresets);
            Assert.Contains(StudySettingsOptions.BaseUrlPresets, p => p.Value == "https://api.openai.com/v1");
            Assert.Equal("http://127.0.0.1:8765", StudySettingsOptions.LocalAnkiConnectUrl);
        }

        [Fact]
        public void Every_language_preset_has_a_distinct_translator_code()
        {
            var targetCodes = StudySettingsOptions.TargetLanguages.Select(FreeWebTranslator.LanguageCode).ToList();
            Assert.All(targetCodes, code => Assert.False(string.IsNullOrWhiteSpace(code)));
            Assert.Equal(targetCodes.Count, targetCodes.Distinct().Count());

            var learnCodes = StudySettingsOptions.LearnLanguages.Select(FreeWebTranslator.LanguageCode).ToList();
            Assert.All(learnCodes, code => Assert.False(string.IsNullOrWhiteSpace(code)));
            Assert.Equal(learnCodes.Count, learnCodes.Distinct().Count());
        }

        [Fact]
        public void Provider_options_map_to_config_values_and_labels()
        {
            Assert.Equal(new[] { LlmProvider.Auto, LlmProvider.AppleIntelligence, LlmProvider.OpenAiCompatible },
                StudySettingsOptions.Providers.Select(p => p.Provider).ToArray());
            Assert.Equal("auto", StudySettingsOptions.ProviderConfigValue(LlmProvider.Auto));
            Assert.Equal("apple", StudySettingsOptions.ProviderConfigValue(LlmProvider.AppleIntelligence));
            Assert.Equal("openai", StudySettingsOptions.ProviderConfigValue(LlmProvider.OpenAiCompatible));
            Assert.Equal("Auto", StudySettingsOptions.ProviderLabel(LlmProvider.Auto));
            Assert.Equal("Apple Intelligence", StudySettingsOptions.ProviderLabel(LlmProvider.AppleIntelligence));
            Assert.Equal("OpenAI-compatible", StudySettingsOptions.ProviderLabel(LlmProvider.OpenAiCompatible));
        }

        [Fact]
        public void Base_url_and_model_presets_are_well_formed()
        {
            Assert.All(StudySettingsOptions.BaseUrlPresets, p =>
            {
                Assert.False(string.IsNullOrWhiteSpace(p.Label));
                Assert.True(Uri.TryCreate(p.Value, UriKind.Absolute, out var uri));
                Assert.True(uri!.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
            });
            Assert.Equal(StudySettingsOptions.ModelPresets.Count, StudySettingsOptions.ModelPresets.Distinct().Count());
            Assert.All(StudySettingsOptions.ModelPresets, m => Assert.False(string.IsNullOrWhiteSpace(m)));
            Assert.True(StudySettingsOptions.SameValue(" Russian ", "russian"));
            Assert.False(StudySettingsOptions.SameValue("Russian", "Turkish"));
        }

        [Fact]
        public void Alibaba_token_plan_endpoint_has_its_own_model_presets()
        {
            var alibaba = StudySettingsOptions.AlibabaTokenPlanBaseUrl;
            Assert.Equal("https://token-plan.ap-southeast-1.maas.aliyuncs.com/compatible-mode/v1", alibaba);
            Assert.Contains(StudySettingsOptions.BaseUrlPresets, p => p.Label == "Alibaba Token Plan" && p.Value == alibaba);

            var alibabaModels = StudySettingsOptions.ModelPresetsFor(alibaba);
            Assert.Contains("qwen3.8-flash", alibabaModels);
            Assert.Contains("deepseek-v4.1-flash-1214", alibabaModels);
            Assert.Contains("glm-5.4", alibabaModels);
            Assert.DoesNotContain("gpt-4o-mini", alibabaModels);

            var openAiModels = StudySettingsOptions.ModelPresetsFor("https://api.openai.com/v1");
            Assert.Contains("gpt-4o-mini", openAiModels);
            Assert.DoesNotContain("qwen3.8-flash", openAiModels);

            var localModels = StudySettingsOptions.ModelPresetsFor("http://127.0.0.1:11434/v1");
            Assert.Contains("llama3.2:3b", localModels);
            Assert.DoesNotContain("gpt-4o-mini", localModels);

            // Custom/unknown endpoints show every common preset.
            var customModels = StudySettingsOptions.ModelPresetsFor("https://llm.example/v1");
            Assert.Contains("gpt-4o-mini", customModels);
            Assert.Contains("qwen3.8-flash", customModels);
            Assert.Contains("llama3.2:3b", customModels);
            Assert.Equal(StudySettingsOptions.ModelPresets, customModels);
            Assert.Equal(StudySettingsOptions.ModelPresets.Count, StudySettingsOptions.ModelPresets.Distinct().Count());
        }
    }

    public class StudyLayoutTests
    {
        [Fact]
        public void Replies_bottom_is_the_normal_gap_on_tall_and_medium_panels()
        {
            Assert.Equal(46f, StudyLayout.EffectiveRepliesBottom(1000f, 90f));
            Assert.Equal(46f, StudyLayout.EffectiveRepliesBottom(300f, 90f));
            Assert.Equal(46f, StudyLayout.EffectiveRepliesBottom(150f, 90f)); // 150-90-12 = 48
        }

        [Fact]
        public void Replies_bottom_shrinks_on_short_panels_so_long_reply_lists_fit()
        {
            Assert.Equal(28f, StudyLayout.EffectiveRepliesBottom(130f, 90f)); // 130-90-12
            Assert.Equal(38f, StudyLayout.EffectiveRepliesBottom(250f, 200f)); // 250-200-12
        }

        [Fact]
        public void Replies_bottom_never_goes_below_the_minimum_gap()
        {
            Assert.Equal(12f, StudyLayout.EffectiveRepliesBottom(110f, 90f)); // 110-90-12 = 8
            Assert.Equal(12f, StudyLayout.EffectiveRepliesBottom(120f, 400f));
            Assert.Equal(46f, StudyLayout.EffectiveRepliesBottom(1000f, -50f)); // negative height is treated as 0
        }
    }

    public class LiveSettingsTests
    {
        private static readonly DialogueLine Npc = new DialogueLine("Kim Kitsuragi", "What do you want to know?", 29, 393);
        private static readonly DialogueLine Option = new DialogueLine("You", "Ask about the case.", 29, 582);

        private sealed class Explainer : IExplainer
        {
            public Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default)
                => Task.FromResult(new LlmExplanation("m", "r", "t"));

            public Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default)
                => Task.FromResult(new SentenceExplanation("g", Array.Empty<SentenceChunk>(), "t", "g", "n", "tr"));
        }

        private static LlmSettings Settings() => new LlmSettings
        {
            BaseUrl = "https://llm.example/v1",
            ApiKey = "key",
            Model = "m",
            TargetLanguage = "Russian",
            LearnerLevel = "B1",
        };

        [Fact]
        public async Task Translate_only_replies_can_be_toggled_live_on_the_dependencies()
        {
            var settings = Settings();
            var deps = new StudyDependencies(settings, null, null, new Explainer(), "cfg", translateOnlyReplies: false);
            using var store = new StudyStore(deps);
            store.Dispatch(new StudyIntent.Open(Npc, new[] { Option }));
            store.Dispatch(new StudyIntent.SentenceRequested(Npc));
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (store.State.Card!.SentenceStatus == LlmStatus.Loading && DateTime.UtcNow < deadline)
            {
                await Task.Delay(5);
            }

            Assert.Equal(2, store.State.Card!.RevealDepth);

            // Turning the setting on live blocks translating the still-open NPC sentence card.
            deps.TranslateOnlyReplies = true;
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(2, store.State.Card!.RevealDepth);
            Assert.False(store.State.Card.TranslationRevealed);

            // Turning it off again lets the same card translate.
            deps.TranslateOnlyReplies = false;
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(3, store.State.Card!.RevealDepth);
            Assert.True(store.State.Card.TranslationRevealed);
        }

        [Fact]
        public void Saving_always_keeps_the_panel_open_and_marks_the_card_saved()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-live-settings-" + Guid.NewGuid().ToString("N"));
            try
            {
                var settings = new LlmSettings { ApiKey = string.Empty, Model = "m", TargetLanguage = "Russian" };
                var words = new WordStore(Path.Combine(dir, "words.json"));
                var deps = new StudyDependencies(settings, null, null, null, "cfg", null, null, words);
                using var store = new StudyStore(deps);
                var line = new DialogueLine("Kim Kitsuragi", "The case is closed.", 12, 34);

                store.Dispatch(new StudyIntent.Open(line, Array.Empty<DialogueLine>()));
                store.Dispatch(new StudyIntent.WordTapped(line, "case"));
                store.Dispatch(StudyIntent.SaveCard.Instance);

                Assert.True(store.State.IsOpen);
                Assert.NotNull(store.State.Card);
                Assert.True(store.State.Card!.Saved);
                Assert.Contains("Saved ✓", store.State.Card.SaveNote);
                Assert.Equal(1, words.Count);

                store.Dispatch(new StudyIntent.WordTapped(line, "closed"));
                store.Dispatch(StudyIntent.SaveCard.Instance);
                Assert.True(store.State.IsOpen);
                Assert.True(store.State.Card!.Saved);
                Assert.Equal(2, words.Count);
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

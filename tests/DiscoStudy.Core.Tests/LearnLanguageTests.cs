using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DiscoStudy.Core;
using Xunit;

namespace DiscoStudy.Core.Tests
{
    public class LearnLanguageTests
    {
        private static readonly DialogueLine Line = new DialogueLine("Kim Kitsuragi", "Der Hund ist müde.", 12, 34);

        private sealed class FakeRunner : IAppleIntelligenceRunner
        {
            public string? LastSystem { get; private set; }
            public string? LastUser { get; private set; }
            public Task<AppleIntelligenceProbe> ProbeAsync(CancellationToken cancellationToken = default) => Task.FromResult(new AppleIntelligenceProbe(true));
            public Task<string> CompleteAsync(string kind, string systemPrompt, string userPrompt, int maxTokens, CancellationToken cancellationToken = default)
            {
                LastSystem = systemPrompt;
                LastUser = userPrompt;
                return Task.FromResult("{\"is_name\":false,\"word_meaning\":\"dog\",\"rephrase\":\"The dog is tired.\",\"translation\":\"The dog is tired.\"}");
            }
        }

        private sealed class FakeTranslator : ITranslator
        {
            public string? LastSource { get; private set; }
            public string? LastTarget { get; private set; }
            public Task<string> TranslateAsync(string text, string sourceLanguage, string targetLanguage, CancellationToken cancellationToken = default)
            {
                LastSource = sourceLanguage;
                LastTarget = targetLanguage;
                return Task.FromResult("The dog is tired.");
            }
        }

        [Fact]
        public void Prompts_use_the_learned_language_independently_of_the_explanation_language()
        {
            var word = StudyPrompts.System("Russian", "B1", "German");
            Assert.Contains("German tutor", word);
            Assert.Contains("C1-C2 German", word);
            Assert.Contains("B1 German", word);
            Assert.Contains("top-2,000 most common German words", word);
            Assert.DoesNotContain("English tutor", word);
            Assert.Contains("Russian", word);

            var sentence = StudyPrompts.SystemSentence("Russian", "B1", "German");
            Assert.Contains("Explain everything in simple German", sentence);
            Assert.Contains("Only the translation field is in Russian", sentence);
            Assert.Contains("Language being learned: German", StudyPrompts.UserSentence("Russian", "B1", "Kim", "Der Hund ist müde.", learnLanguage: "German"));
            Assert.Contains("Language being learned: German", StudyPrompts.User("Russian", "B1", "Kim", "Der Hund ist müde.", "Hund", learnLanguage: "German"));

            // Defaults keep English as the learned language.
            Assert.Contains("English tutor", StudyPrompts.System("Russian", "B1"));
            Assert.Contains("Explain everything in simple English", StudyPrompts.SystemSentence("Russian", "B1"));
        }

        [Fact]
        public void Cache_keys_include_the_language_being_learned()
        {
            var english = ExplanationCache.BuildKey("Russian", "m", "12:34", "Hund", "B1", StudyPrompts.Version, "English");
            var german = ExplanationCache.BuildKey("Russian", "m", "12:34", "Hund", "B1", StudyPrompts.Version, "German");
            Assert.NotEqual(english, german);

            var sentenceEnglish = SentenceCache.BuildKey("Russian", "m", "12:34", 0, Line.Text, "B1", StudyPrompts.Version, "English");
            var sentenceGerman = SentenceCache.BuildKey("Russian", "m", "12:34", 0, Line.Text, "B1", StudyPrompts.Version, "German");
            Assert.NotEqual(sentenceEnglish, sentenceGerman);
        }

        [Fact]
        public async Task Learning_german_skips_wordnet_and_the_english_name_skip_and_sends_german_prompts()
        {
            var settings = new LlmSettings
            {
                LearnLanguage = "German",
                TargetLanguage = "English",
                LearnerLevel = "B1",
                Provider = LlmProvider.Auto,
                AppleIntelligenceAvailable = true,
                ApiKey = string.Empty,
            };
            var runner = new FakeRunner();
            var explainer = new AppleIntelligenceClient(settings, runner);
            var dictionary = WordNetDictionary.Load(new StringReader("dog\tn\ta domestic animal\t\n"));
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-learn-de-" + Guid.NewGuid().ToString("N"));
            try
            {
                var cache = new ExplanationCache(dir);
                using var store = new StudyStore(new StudyDependencies(settings, dictionary, cache, explainer, "cfg"));

                store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
                store.Dispatch(new StudyIntent.WordTapped(Line, "Hund"));

                var card = store.State.Card!;
                Assert.False(card.NameSkip); // German nouns are capitalised: never the English name-skip heuristic
                Assert.Equal(WordNetStatus.NotAvailableForLanguage, card.WordNetStatus);
                Assert.Empty(card.Senses);
                Assert.Equal(LlmStatus.NotFetched, card.Llm.Status);

                store.Dispatch(StudyIntent.RevealNext.Instance);
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (store.State.Card!.Llm.Status != LlmStatus.Success && DateTime.UtcNow < deadline)
                {
                    await Task.Delay(5);
                }

                Assert.Equal(LlmStatus.Success, store.State.Card!.Llm.Status);
                Assert.Equal("dog", store.State.Card.Llm.Explanation!.MeaningHere);
                Assert.Contains("German tutor", runner.LastSystem);
                Assert.Contains("Language being learned: German", runner.LastUser);
                Assert.Contains("Target language: English", runner.LastUser);
                var key = ExplanationCache.BuildKey("English", "apple-intelligence", Line.Key, "Hund", "B1", StudyPrompts.Version, "German");
                Assert.True(cache.TryGet(key, out _));
            }
            finally
            {
                try
                {
                    if (Directory.Exists(dir))
                    {
                        Directory.Delete(dir, true);
                    }
                }
                catch (IOException)
                {
                }
            }
        }

        [Fact]
        public async Task Keyless_translation_uses_the_learned_language_as_its_source()
        {
            var settings = new LlmSettings
            {
                LearnLanguage = "German",
                TargetLanguage = "English",
                LearnerLevel = "B1",
                ApiKey = string.Empty,
            };
            var translator = new FakeTranslator();
            using var store = new StudyStore(new StudyDependencies(settings, null, null, null, "cfg", null, translator));
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "Hund"));

            store.Dispatch(StudyIntent.TranslateTapped.Instance);
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (store.State.Card!.TranslationStatus != LlmStatus.Success && DateTime.UtcNow < deadline)
            {
                await Task.Delay(5);
            }

            Assert.Equal(LlmStatus.Success, store.State.Card!.TranslationStatus);
            Assert.Equal("The dog is tired.", store.State.Card.Translation);
            Assert.Equal("German", translator.LastSource);
            Assert.Equal("English", translator.LastTarget);
        }
    }
}

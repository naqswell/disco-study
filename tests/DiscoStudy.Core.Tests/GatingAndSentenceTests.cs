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
    public class PromptLevelAndSchemaTests
    {
        [Fact]
        public void Level_guide_follows_the_learner_level_and_never_hardcodes_one_level()
        {
            var simple = StudyPrompts.System("Russian", "A2");
            var strong = StudyPrompts.System("Russian", "B2");

            Assert.Contains("A2", simple);
            Assert.DoesNotContain("B1", simple);
            Assert.Contains("top-2,000", simple);
            Assert.Contains("no grammar terms", simple);
            Assert.Contains("B2", strong);
            Assert.Contains("idiom and nuance", strong);
            Assert.DoesNotContain("top-2,000", strong);
            Assert.True(StudyPrompts.IsSimpleLevel("A2"));
            Assert.True(StudyPrompts.IsSimpleLevel(" B1 "));
            Assert.False(StudyPrompts.IsSimpleLevel("C1"));
            Assert.DoesNotContain("B1", StudyPrompts.SystemSentence("Russian", "A2"));
            Assert.Contains("top-2,000", StudyPrompts.LevelGuide("B1"));
            Assert.DoesNotContain("top-2,000", StudyPrompts.LevelGuide("C1"));
        }

        [Fact]
        public void Word_prompt_has_the_name_route_and_level_aware_fields()
        {
            var system = StudyPrompts.System("Turkish", "B1");

            Assert.Contains("is_name", system);
            Assert.Contains("word_meaning", system);
            Assert.Contains("rephrase", system);
            Assert.Contains("translation", system);
            Assert.Contains("Never invent a meaning for a name", system);
            Assert.Contains("reply option", system);
            Assert.Contains("Turkish", system);
            Assert.DoesNotContain("Russian", system);
        }

        [Fact]
        public void Sentence_prompt_asks_for_verbatim_chunk_objects_and_context_is_optional()
        {
            var system = StudyPrompts.SystemSentence("Russian", "B1");
            Assert.Contains("\"chunks\"", system);
            Assert.Contains("\"text\": \"verbatim words from the sentence\"", system);
            Assert.Contains("\"plain\"", system);
            Assert.Contains("copied exactly", system);
            Assert.Contains("Do not reveal or guess plot", system);

            var withoutContext = StudyPrompts.UserSentence("Russian", "B1", "Kim", "The squalor here is unusual.");
            var withContext = StudyPrompts.UserSentence("Russian", "B1", "Kim", "The children look happy today.", "\"The squalor here is unusual.");
            var reply = StudyPrompts.UserSentence("Russian", "B1", "You", "I want to talk about *you*.", string.Empty, replyOption: true);
            Assert.DoesNotContain("Context (do not explain)", withoutContext);
            Assert.Contains("Context (do not explain): \"The squalor here is unusual.", withContext);
            Assert.Contains("reply options, not yet chosen", reply);

            var wordReply = StudyPrompts.User("Russian", "B1", "You", "Ask about the case.", "case", replyOption: true);
            Assert.Contains("reply option the player is considering", wordReply);
        }

        [Fact]
        public void Llm_explanation_parses_is_name_and_is_not_empty_when_only_the_name_flag_is_set()
        {
            var explanation = LlmExplanation.FromModelContent("{\"is_name\": true, \"word_meaning\": \"Revachol is a place name\", \"rephrase\": \"\", \"translation\": \"\"}");

            Assert.True(explanation.IsName);
            Assert.Equal("Revachol is a place name", explanation.MeaningHere);
            Assert.False(explanation.IsEmpty);
            Assert.False(LlmExplanation.FromModelContent("{\"is_name\": false, \"word_meaning\": \"m\"}").IsName);
            Assert.True(LlmExplanation.FromModelContent("{\"is_name\": \"yes\"}").IsName);
            Assert.False(new LlmExplanation("m", "r", "t").IsName);
            Assert.False(new LlmExplanation(string.Empty, string.Empty, string.Empty, isName: true).IsEmpty);
        }

        [Fact]
        public void Explanation_cache_round_trips_is_name_and_keeps_a_name_only_answer()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-isname-" + Guid.NewGuid().ToString("N"));
            var cache = new ExplanationCache(dir);
            var key = ExplanationCache.BuildKey("Russian", "m", "1:1", "Revachol", "B1", StudyPrompts.Version);
            cache.Set(key, new LlmExplanation("Revachol is a place name.", string.Empty, string.Empty, isName: true));
            Assert.True(cache.TryGet(key, out var read));
            Assert.True(read.IsName);
            Assert.Equal("Revachol is a place name.", read.MeaningHere);

            var onlyNameKey = ExplanationCache.BuildKey("Russian", "m", "1:1", "Moralintern", "B1", StudyPrompts.Version);
            cache.Set(onlyNameKey, new LlmExplanation(string.Empty, string.Empty, string.Empty, isName: true));
            Assert.True(cache.TryGet(onlyNameKey, out var onlyName));
            Assert.True(onlyName.IsName);
            Assert.False(onlyName.IsEmpty);
            try
            {
                Directory.Delete(dir, true);
            }
            catch (IOException)
            {
            }
        }

        [Fact]
        public void Sentence_cache_round_trips_structured_chunks()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-schunks-" + Guid.NewGuid().ToString("N"));
            var cache = new SentenceCache(dir);
            var key = SentenceCache.BuildKey("Russian", "m", "29:1", 0, "I can't remember anything.", "B1", StudyPrompts.Version);
            var explanation = new SentenceExplanation(
                "No memory.",
                new[] { new SentenceChunk("I can't", "cannot"), new SentenceChunk("remember anything", "recall nothing") },
                "flat",
                "contraction",
                "notice",
                "Я ничего не помню.");

            cache.Set(key, explanation);
            Assert.True(cache.TryGet(key, out var read));

            Assert.Equal(2, read.Chunks.Count);
            Assert.Equal("I can't", read.Chunks[0].Text);
            Assert.Equal("cannot", read.Chunks[0].Plain);
            Assert.Equal("remember anything", read.Chunks[1].Text);
            Assert.Equal("recall nothing", read.Chunks[1].Plain);
            Assert.Equal("Я ничего не помню.", read.Translation);
            try
            {
                Directory.Delete(dir, true);
            }
            catch (IOException)
            {
            }
        }
    }

    public class SentenceEligibilityTests
    {
        [Theory]
        [InlineData("Yes?")]
        [InlineData("\"Yes?\"")]
        [InlineData("Huh.")]
        [InlineData("One moment.")]
        [InlineData("No.")]
        [InlineData("Nothing.")]
        [InlineData("Uhm.")]
        [InlineData("*burp*")]
        [InlineData("(He laughs.)")]
        [InlineData("Oh, I don't know.")]
        [InlineData("I don\u2019t know.")] // curly apostrophe counts as an apostrophe, not a word break
        [InlineData("Yes, I think so.")]
        [InlineData("Where did you find it?")]
        [InlineData("Why don't you tell me?")]
        [InlineData("")]
        public void Tiny_interjection_onomatopoeia_and_stage_lines_are_refused(string text)
        {
            Assert.False(SentenceEligibility.IsEligible(text));
            Assert.Equal(SentenceEligibility.TooShortReason, SentenceEligibility.Reason(text));
        }

        [Theory]
        [InlineData("The squalor here is unusual.")]
        [InlineData("\"What do you want to know?\"")]
        [InlineData("I want to talk about *you*.")]
        [InlineData("\"Tell me about the case again.\"")]
        [InlineData("I think you should know that I can't remember anything.")]
        public void Real_sentences_and_reply_options_are_eligible(string text)
        {
            Assert.True(SentenceEligibility.IsEligible(text));
            Assert.Equal(string.Empty, SentenceEligibility.Reason(text));
        }

        [Fact]
        public void Short_skill_voice_lines_are_refused_but_long_ones_and_npc_lines_are_not()
        {
            Assert.False(SentenceEligibility.IsEligible("You notice something odd here.", "Perception"));
            Assert.Equal(SentenceEligibility.ShortSkillReason, SentenceEligibility.Reason("You notice something odd here.", "Perception"));
            Assert.True(SentenceEligibility.IsEligible("You notice something odd here.", "Kim Kitsuragi"));
            Assert.True(SentenceEligibility.IsEligible("You notice something odd about the man standing by the window.", "Perception"));
            Assert.False(SentenceEligibility.IsEligible("You notice something odd here.", "Inland Empire"));
            Assert.False(SentenceEligibility.IsEligible("The squalor here is unusual.", "Half Light"));
            Assert.True(SentenceEligibility.IsEligible("You notice something odd about the man standing by the window.", "Half Light"));
            Assert.Equal(SentenceEligibility.ShortSkillReason, SentenceEligibility.Reason("You notice a pattern in the bloodstains.", "Visual Calculus"));
            Assert.Equal(SentenceEligibility.ShortSkillReason, SentenceEligibility.Reason("You feel a sudden chill down your spine.", "Endurance"));
            Assert.True(SentenceEligibility.IsEligible("You notice a pattern in the bloodstains that nobody else would see.", "Visual Calculus"));
        }
    }

    public class GatedCardTests
    {
        private static readonly DialogueLine Line = new DialogueLine("Kim Kitsuragi", "The squalor here is unusual.", 12, 34);
        private static readonly DialogueLine OtherLine = new DialogueLine("Kim Kitsuragi", "The children look happy today.", 12, 35);
        private static readonly DialogueLine ReplyLine = new DialogueLine("You", "I want to talk about *you*.", 12, 36);

        private const string SampleTsv =
            "squalor\tn\ta state of extreme poverty\t\n" +
            "child\tn\ta young person\tkid\n" +
            "children\tx\tchild\t\n";

        private sealed class FakeExplainer : IExplainer
        {
            public int Calls { get; private set; }

            public int SentenceCalls { get; private set; }

            public bool LastReplyOption { get; private set; }

            public string? LastContext { get; private set; }

            public bool LastSentenceReplyOption { get; private set; }

            public Exception? LlmError { get; set; }

            public Exception? SentenceError { get; set; }

            public LlmExplanation LlmAnswer { get; set; } = new LlmExplanation("нищета", "This place is very poor.", "Здесь царит нищета.");

            public SentenceExplanation SentenceAnswer { get; set; } =
                new SentenceExplanation("The speaker notices poverty.", new[] { new SentenceChunk("The squalor here", "this poor state") }, "observant", "present tense", "notice", "Здесь царит нищета.");

            public Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default)
            {
                Calls++;
                LastReplyOption = replyOption;
                return LlmError != null ? Task.FromException<LlmExplanation>(LlmError) : Task.FromResult(LlmAnswer);
            }

            public Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default)
            {
                SentenceCalls++;
                LastContext = context;
                LastSentenceReplyOption = replyOption;
                return SentenceError != null ? Task.FromException<SentenceExplanation>(SentenceError) : Task.FromResult(SentenceAnswer);
            }
        }

        private sealed class Translator : ITranslator
        {
            public Task<string> TranslateAsync(string text, string sourceLanguage, string targetLanguage, CancellationToken cancellationToken = default)
                => Task.FromResult("Перевод.");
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

        private sealed class Env : IDisposable
        {
            public Env(bool configured = true, bool withWordStore = false, bool withTranslator = false)
            {
                Dir = Path.Combine(Path.GetTempPath(), "discostudy-gated-" + Guid.NewGuid().ToString("N"));
                Explainer = new FakeExplainer();
                Cache = new ExplanationCache(Path.Combine(Dir, "cache"));
                SentenceCache = new SentenceCache(Path.Combine(Dir, "sentence-cache"));
                Words = withWordStore ? new WordStore(Path.Combine(Dir, "words.json")) : null;
                Store = new StudyStore(new StudyDependencies(
                    Settings(configured),
                    WordNetDictionary.Load(new StringReader(SampleTsv)),
                    Cache,
                    Explainer,
                    "cfg",
                    SentenceCache,
                    withTranslator ? new Translator() : null,
                    Words,
                    closeAfterSave: false));
            }

            public string Dir { get; }

            public FakeExplainer Explainer { get; }

            public ExplanationCache Cache { get; }

            public SentenceCache SentenceCache { get; }

            public WordStore? Words { get; }

            public StudyStore Store { get; }

            public void Dispose()
            {
                Store.Dispose();
                try
                {
                    if (Directory.Exists(Dir))
                    {
                        Directory.Delete(Dir, true);
                    }
                }
                catch (IOException)
                {
                }
            }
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
        public void Word_card_walks_the_ladder_with_one_call_and_hides_the_meaning_and_translation_until_revealed()
        {
            using var env = new Env();
            var store = env.Store;
            store.Dispatch(new StudyIntent.Open(Line, new[] { ReplyLine }));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));

            var card = store.State.Card!;
            Assert.Equal(1, card.RevealDepth);
            Assert.Equal(0, env.Explainer.Calls);

            // Rung 1 snapshot: WordNet gloss only, no hidden cached/AI fields.
            var rung1 = SavedWordRequest.FromCard(card, "Russian");
            Assert.Equal("(noun) a state of extreme poverty", rung1.Gloss);
            Assert.Equal(string.Empty, rung1.Meaning);
            Assert.Equal(string.Empty, rung1.Rephrase);
            Assert.Equal(string.Empty, rung1.Translation);

            store.Dispatch(StudyIntent.RevealNext.Instance); // rung 2: rephrase (first call, sync fake)
            card = store.State.Card!;
            Assert.Equal(2, card.RevealDepth);
            Assert.Equal(LlmStatus.Success, card.Llm.Status);
            Assert.Equal(1, env.Explainer.Calls);
            Assert.False(card.TranslationRevealed);
            var rung2 = SavedWordRequest.FromCard(card, "Russian");
            Assert.Equal("This place is very poor.", rung2.Rephrase);
            Assert.Equal(string.Empty, rung2.Meaning);
            Assert.Equal(string.Empty, rung2.Translation);

            store.Dispatch(StudyIntent.RevealNext.Instance); // rung 3: meaning in Russian
            card = store.State.Card!;
            Assert.Equal(3, card.RevealDepth);
            Assert.Equal(1, env.Explainer.Calls);
            Assert.False(card.TranslationRevealed);
            var rung3 = SavedWordRequest.FromCard(card, "Russian");
            Assert.Equal("нищета", rung3.Meaning);
            Assert.Equal("This place is very poor.", rung3.Rephrase);
            Assert.Equal(string.Empty, rung3.Translation);

            store.Dispatch(StudyIntent.RevealNext.Instance); // rung 4: translation
            card = store.State.Card!;
            Assert.Equal(4, card.RevealDepth);
            Assert.Equal(1, env.Explainer.Calls);
            Assert.True(card.TranslationRevealed);
            var rung4 = SavedWordRequest.FromCard(card, "Russian");
            Assert.Equal("Здесь царит нищета.", rung4.Translation);
            Assert.Equal(1, store.State.TranslationStreak);

            // Rung 4 is the end of the ladder.
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(4, store.State.Card!.RevealDepth);
            Assert.Equal(1, env.Explainer.Calls);
        }

        [Fact]
        public void Reply_option_word_tap_passes_the_reply_option_flag_to_the_explainer()
        {
            using var env = new Env();
            var store = env.Store;
            store.Dispatch(new StudyIntent.Open(Line, new[] { ReplyLine }));
            store.Dispatch(new StudyIntent.WordTapped(ReplyLine, "talk", replyOption: true));

            Assert.True(store.State.Card!.IsReplyOption);
            Assert.Equal(0, env.Explainer.Calls);
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(1, env.Explainer.Calls);
            Assert.True(env.Explainer.LastReplyOption);
        }

        [Fact]
        public void Capitalised_wordnet_miss_shows_the_skip_note_and_never_calls_the_explainer()
        {
            using var env = new Env();
            var store = env.Store;
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "Revachol"));

            var card = store.State.Card!;
            Assert.True(card.NameSkip);
            Assert.Equal(0, env.Explainer.Calls);

            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(0, env.Explainer.Calls);
            Assert.Equal(1, store.State.Card!.RevealDepth);
            Assert.Equal(string.Empty, store.State.Card.ActionHint); // the skip line is the card body, not a hint

            // Lowercase miss and a WordNet hit are not names.
            store.Dispatch(new StudyIntent.WordTapped(Line, "zzzzqx"));
            Assert.False(store.State.Card!.NameSkip);
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(1, env.Explainer.Calls);
        }

        [Fact]
        public async Task Offline_word_card_translation_via_the_keyless_chip_reveals_rung_4_and_counts()
        {
            using var env = new Env(configured: false, withTranslator: true);
            var store = env.Store;
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            Assert.Equal(LlmStatus.NotConfigured, store.State.Card!.Llm.Status);
            Assert.Equal(1, store.State.Card.RevealDepth);

            store.Dispatch(StudyIntent.RevealNext.Instance); // no AI: hint only, no depth change
            Assert.Equal(1, store.State.Card!.RevealDepth);
            Assert.Contains("Llm.ApiKey", store.State.Card.ActionHint);

            store.Dispatch(StudyIntent.TranslateTapped.Instance);
            await WaitUntilAsync(() => store.State.Card?.TranslationStatus == LlmStatus.Success);
            var card = store.State.Card!;
            Assert.Equal(4, card.RevealDepth);
            Assert.True(card.TranslationRevealed);
            Assert.Equal("Перевод.", card.Translation);
            Assert.Equal(1, store.State.TranslationStreak);
            Assert.Equal(0, env.Explainer.Calls);
        }

        [Fact]
        public void Sentence_card_translation_is_gated_counted_and_three_in_a_row_show_advice_but_never_block()
        {
            using var env = new Env();
            var store = env.Store;
            var lines = new[]
            {
                new DialogueLine("Kim Kitsuragi", "The squalor here is unusual.", 1, 1),
                new DialogueLine("Kim Kitsuragi", "The children look happy today.", 1, 2),
                new DialogueLine("Kim Kitsuragi", "The squalor here is unusual again.", 1, 3),
                new DialogueLine("Kim Kitsuragi", "The children look happy today again.", 1, 4),
            };
            store.Dispatch(new StudyIntent.Open(lines[0], Array.Empty<DialogueLine>()));

            void OpenAndReachTranslation(DialogueLine line)
            {
                store.Dispatch(new StudyIntent.SentenceRequested(line));
                Assert.Equal(0, store.State.Card!.RevealDepth);
                store.Dispatch(StudyIntent.RevealNext.Instance); // step 1: gist + chunks (the one call)
                Assert.Equal(1, store.State.Card!.RevealDepth);
                Assert.True(store.State.Card.SentenceStatus == LlmStatus.Success || store.State.Card.SentenceStatus == LlmStatus.Cached);
                Assert.False(store.State.Card.TranslationRevealed);
                store.Dispatch(StudyIntent.RevealNext.Instance); // step 2: what to notice
                Assert.Equal(2, store.State.Card!.RevealDepth);
                Assert.False(store.State.Card.TranslationRevealed);
                Assert.False(store.State.ShowTranslationAdvice);
                store.Dispatch(StudyIntent.RevealNext.Instance); // step 3: translation
                Assert.Equal(3, store.State.Card!.RevealDepth);
                Assert.True(store.State.Card.TranslationRevealed);
            }

            OpenAndReachTranslation(lines[0]);
            Assert.Equal(1, store.State.TranslationStreak);
            Assert.False(store.State.ShowTranslationAdvice);
            store.Dispatch(StudyIntent.DismissCard.Instance);
            Assert.Equal(1, store.State.TranslationStreak); // a translated card keeps the streak

            OpenAndReachTranslation(lines[1]);
            Assert.Equal(2, store.State.TranslationStreak);
            Assert.False(store.State.ShowTranslationAdvice);
            store.Dispatch(StudyIntent.DismissCard.Instance);

            OpenAndReachTranslation(lines[2]);
            Assert.Equal(3, store.State.TranslationStreak);
            Assert.True(store.State.ShowTranslationAdvice);

            // Advice is never a block: the 4th still reveals and still shows the advice line.
            store.Dispatch(StudyIntent.DismissCard.Instance);
            OpenAndReachTranslation(lines[3]);
            Assert.Equal(4, store.State.TranslationStreak);
            Assert.True(store.State.ShowTranslationAdvice);
            Assert.Equal(4, env.Explainer.SentenceCalls);

            // A card dismissed before its translation resets the streak.
            store.Dispatch(StudyIntent.DismissCard.Instance);
            store.Dispatch(new StudyIntent.SentenceRequested(Line));
            Assert.Equal(0, store.State.Card!.RevealDepth);
            store.Dispatch(StudyIntent.DismissCard.Instance);
            Assert.Equal(0, store.State.TranslationStreak);

            OpenAndReachTranslation(lines[1]);
            Assert.Equal(1, store.State.TranslationStreak);
            Assert.False(store.State.ShowTranslationAdvice);
        }

        [Fact]
        public async Task Offline_sentence_card_translate_chip_reveals_the_translation_and_counts()
        {
            using var env = new Env(configured: false, withTranslator: true);
            var store = env.Store;
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Line));
            Assert.Equal(LlmStatus.NotConfigured, store.State.Card!.SentenceStatus);
            Assert.Equal(0, store.State.Card.RevealDepth);

            store.Dispatch(StudyIntent.TranslateTapped.Instance);
            await WaitUntilAsync(() => store.State.Card?.TranslationStatus == LlmStatus.Success);

            Assert.Equal(3, store.State.Card!.RevealDepth);
            Assert.True(store.State.Card.TranslationRevealed);
            Assert.Equal("Перевод.", store.State.Card.Translation);
            Assert.Equal(1, store.State.TranslationStreak);
            Assert.Equal(0, env.Explainer.SentenceCalls);
        }

        [Fact]
        public void Multi_sentence_line_skips_an_ineligible_first_sentence_and_passes_it_as_context()
        {
            using var env = new Env();
            var store = env.Store;
            var line = new DialogueLine("You", "Uhm. I want to talk about *you*.", 12, 40);
            store.Dispatch(new StudyIntent.Open(Line, new[] { line }));
            store.Dispatch(new StudyIntent.SentenceRequested(line, null, replyOption: true));

            var card = store.State.Card!;
            Assert.Equal(StudyCardScope.Sentence, card.Scope);
            Assert.Equal("I want to talk about *you*.", card.Sentence);
            Assert.Equal(1, card.SentenceCount);
            Assert.True(card.IsReplyOption);

            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(1, env.Explainer.SentenceCalls);
            Assert.Equal("Uhm.", env.Explainer.LastContext);
            Assert.True(env.Explainer.LastSentenceReplyOption);
        }

        [Fact]
        public void Cached_sentence_opens_at_the_attempt_step_and_show_meaning_needs_no_call()
        {
            using var env = new Env();
            var store = env.Store;
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Line));
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(1, env.Explainer.SentenceCalls);
            store.Dispatch(StudyIntent.DismissCard.Instance);

            store.Dispatch(new StudyIntent.SentenceRequested(Line));
            var cached = store.State.Card!;
            Assert.Equal(LlmStatus.Cached, cached.SentenceStatus);
            Assert.Equal(0, cached.RevealDepth); // hidden at the attempt step
            Assert.Equal(1, env.Explainer.SentenceCalls);

            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(1, store.State.Card!.RevealDepth);
            Assert.Equal(1, env.Explainer.SentenceCalls);
        }

        [Fact]
        public void A_failed_word_rung_2_can_be_retried_with_reveal_next_and_succeeds_on_the_second_call()
        {
            using var env = new Env();
            var store = env.Store;
            env.Explainer.LlmError = new LlmException("timeout");
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(LlmStatus.Error, store.State.Card!.Llm.Status);
            Assert.Equal(2, store.State.Card.RevealDepth);
            Assert.Equal(1, env.Explainer.Calls);

            env.Explainer.LlmError = null;
            store.Dispatch(StudyIntent.RevealNext.Instance);

            Assert.Equal(LlmStatus.Success, store.State.Card!.Llm.Status);
            Assert.Equal(2, store.State.Card.RevealDepth);
            Assert.Equal(2, env.Explainer.Calls);

            // The answer is revealed now: the next reveal is the meaning step again.
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(3, store.State.Card!.RevealDepth);
        }

        [Fact]
        public void A_failed_sentence_step_1_can_be_retried_with_reveal_next()
        {
            using var env = new Env();
            var store = env.Store;
            env.Explainer.SentenceError = new LlmException("boom");
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Line));
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(LlmStatus.Error, store.State.Card!.SentenceStatus);
            Assert.Equal(1, store.State.Card.RevealDepth);
            Assert.Equal(1, env.Explainer.SentenceCalls);

            env.Explainer.SentenceError = null;
            store.Dispatch(StudyIntent.RevealNext.Instance);

            Assert.Equal(LlmStatus.Success, store.State.Card!.SentenceStatus);
            Assert.Equal(2, env.Explainer.SentenceCalls);
            Assert.Equal(1, store.State.Card.RevealDepth);
        }

        [Fact]
        public void A_name_flagged_by_the_model_stays_on_the_skip_note_and_blocks_further_rungs()
        {
            using var env = new Env();
            var store = env.Store;
            env.Explainer.LlmAnswer = new LlmExplanation("Revachol is a place name.", string.Empty, string.Empty, isName: true);
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(LlmStatus.Success, store.State.Card!.Llm.Status);
            Assert.True(store.State.Card.Llm.Explanation!.IsName);
            Assert.Equal(2, store.State.Card.RevealDepth);

            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(2, store.State.Card!.RevealDepth);
            Assert.Equal(1, env.Explainer.Calls);
        }

        [Fact]
        public void Re_asking_for_the_only_eligible_sentence_of_the_open_card_keeps_its_progress()
        {
            using var env = new Env();
            var store = env.Store;
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Line));
            store.Dispatch(StudyIntent.RevealNext.Instance);
            store.Dispatch(StudyIntent.RevealNext.Instance);
            var lookup = store.State.LookupId;
            Assert.Equal(2, store.State.Card!.RevealDepth);

            store.Dispatch(new StudyIntent.SentenceRequested(Line));

            Assert.Equal(lookup, store.State.LookupId);
            Assert.Equal(2, store.State.Card!.RevealDepth);
            Assert.True(store.State.Card.TranslationRevealed == false);
            Assert.Equal(1, env.Explainer.SentenceCalls);
        }

        [Fact]
        public void Repeated_identical_sentences_use_their_own_preceding_sentence_as_context()
        {
            using var env = new Env();
            var store = env.Store;
            var line = new DialogueLine("Kim Kitsuragi", "The squalor here is unusual. The squalor here is unusual.", 12, 41);
            store.Dispatch(new StudyIntent.Open(line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(line));
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(string.Empty, env.Explainer.LastContext);

            store.Dispatch(new StudyIntent.SentenceRequested(line)); // cycles to sentence 2
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal("The squalor here is unusual.", env.Explainer.LastContext);
        }

        [Fact]
        public async Task Translation_streak_survives_a_panel_close_and_reopen_and_is_not_double_counted()
        {
            using var env = new Env(configured: false, withTranslator: true);
            var store = env.Store;
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            store.Dispatch(StudyIntent.TranslateTapped.Instance);
            await WaitUntilAsync(() => store.State.Card?.TranslationStatus == LlmStatus.Success);
            Assert.Equal(1, store.State.TranslationStreak);

            // A second translate tap after success replaces the text but never increments again.
            store.Dispatch(StudyIntent.TranslateTapped.Instance);
            await WaitUntilAsync(() => store.State.Card?.TranslationStatus == LlmStatus.Success && store.State.Card.Translation == "Перевод.");
            Assert.Equal(1, store.State.TranslationStreak);

            // Pause menu / H toggle closes and reopens the panel: the streak is kept.
            store.Dispatch(StudyIntent.Close.Instance);
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            Assert.Equal(1, store.State.TranslationStreak);

            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            store.Dispatch(StudyIntent.TranslateTapped.Instance);
            await WaitUntilAsync(() => store.State.Card?.TranslationStatus == LlmStatus.Success);
            Assert.Equal(2, store.State.TranslationStreak);
        }

        [Fact]
        public void A_new_card_without_an_anchor_resets_the_previous_anchor_so_reply_cards_sit_after_the_log()
        {
            using var env = new Env();
            var store = env.Store;
            store.Dispatch(new StudyIntent.Open(Line, new[] { ReplyLine }));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor", anchorSeq: 5));
            Assert.Equal(5, store.State.CardAnchorSeq);

            store.Dispatch(new StudyIntent.SentenceRequested(ReplyLine, null, replyOption: true));

            Assert.Null(store.State.CardAnchorSeq);
            Assert.True(store.State.Card!.IsReplyOption);
            Assert.Equal("I want to talk about *you*.", store.State.Card.Sentence);
        }

        [Fact]
        public void A_new_spoken_line_clears_the_footer_notice()
        {
            using var env = new Env();
            var store = env.Store;
            var shortLine = new DialogueLine("Kim Kitsuragi", "\"Yes?\"", 12, 33);
            store.Dispatch(new StudyIntent.Open(shortLine, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(shortLine));
            Assert.Equal("Too short — tap a word", store.State.Notice);

            store.Dispatch(new StudyIntent.CaptureChanged(Line, Array.Empty<DialogueLine>()));

            Assert.Equal(string.Empty, store.State.Notice);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DiscoStudy.Core;
using Xunit;

namespace DiscoStudy.Core.Tests
{
    public class TranslateOnlyRepliesTests
    {
        private static readonly DialogueLine Npc = new DialogueLine("Kim Kitsuragi", "\"What do you want to know?\"", 29, 121);
        private static readonly DialogueLine Reply = new DialogueLine("You", "Ask about the case.", 29, 582);

        private sealed class Explainer : IExplainer
        {
            public Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default)
                => Task.FromResult(new LlmExplanation("значение", "What do you want?", "Да?"));

            public Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default)
                => Task.FromResult(new SentenceExplanation(
                    "He asks what you want.",
                    new[] { new SentenceChunk("What do you want", "what you desire") },
                    "neutral",
                    "question",
                    "rising intonation",
                    "О чём ты хочешь узнать?"));
        }

        private sealed class Translator : ITranslator
        {
            public int Calls { get; private set; }

            public Task<string> TranslateAsync(string text, string sourceLanguage, string targetLanguage, CancellationToken cancellationToken = default)
            {
                Calls++;
                return Task.FromResult("перевод");
            }
        }

        private static LlmSettings Settings(bool configured)
        {
            var settings = new LlmSettings
            {
                BaseUrl = "https://llm.example/v1",
                ApiKey = configured ? "test-key" : string.Empty,
                Model = "test-model",
                TargetLanguage = "Russian",
                LearnerLevel = "B1",
            };
            return settings;
        }

        private static StudyStore Store(bool configured, bool translateOnlyReplies, out Translator translator)
        {
            translator = new Translator();
            return new StudyStore(new StudyDependencies(
                Settings(configured),
                null,
                null,
                new Explainer(),
                "cfg",
                null,
                translator,
                null,
                true,
                translateOnlyReplies));
        }

        private static async Task WaitForSentenceAsync(StudyStore store)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (store.State.Card != null &&
                   store.State.Card.SentenceStatus == LlmStatus.Loading &&
                   DateTime.UtcNow < deadline)
            {
                await Task.Delay(5);
            }
        }

        [Fact]
        public async Task Npc_sentence_card_cannot_reveal_or_fetch_a_translation_when_only_replies_are_translated()
        {
            using var store = Store(configured: true, translateOnlyReplies: true, out var translator);
            store.Dispatch(new StudyIntent.Open(Npc, new[] { Reply }));
            store.Dispatch(new StudyIntent.SentenceRequested(Npc));
            await WaitForSentenceAsync(store);

            var card = store.State.Card!;
            Assert.Equal(StudyCardScope.Sentence, card.Scope);
            Assert.False(card.IsReplyOption);
            Assert.Equal(LlmStatus.Success, card.SentenceStatus);
            Assert.Equal("О чём ты хочешь узнать?", card.SentenceInfo!.Translation);
            Assert.Equal(2, card.RevealDepth);
            Assert.False(card.TranslationRevealed);

            // E / RevealNext must not reveal the translation of an NPC sentence card.
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(2, store.State.Card!.RevealDepth);
            Assert.False(store.State.Card.TranslationRevealed);

            // The keyless Translate intent is refused as well (no translator call).
            store.Dispatch(StudyIntent.TranslateTapped.Instance);
            Assert.Equal(0, translator.Calls);
            Assert.Null(store.State.Card!.TranslationStatus);
            Assert.Equal(2, store.State.Card.RevealDepth);
        }

        [Fact]
        public async Task Reply_option_sentence_card_still_reveals_its_translation_when_only_replies_are_translated()
        {
            using var store = Store(configured: true, translateOnlyReplies: true, out _);
            store.Dispatch(new StudyIntent.Open(Npc, new[] { Reply }));
            store.Dispatch(new StudyIntent.SentenceRequested(Reply, null, replyOption: true));
            await WaitForSentenceAsync(store);

            var card = store.State.Card!;
            Assert.True(card.IsReplyOption);
            Assert.Equal(2, card.RevealDepth);

            store.Dispatch(StudyIntent.RevealNext.Instance);

            Assert.Equal(3, store.State.Card!.RevealDepth);
            Assert.True(store.State.Card.TranslationRevealed);
            Assert.Equal("О чём ты хочешь узнать?", store.State.Card.SentenceInfo!.Translation);
        }

        [Fact]
        public async Task Keyless_translation_is_available_for_reply_options_only()
        {
            using var store = Store(configured: false, translateOnlyReplies: true, out var translator);
            store.Dispatch(new StudyIntent.Open(Npc, new[] { Reply }));
            store.Dispatch(new StudyIntent.SentenceRequested(Npc));
            Assert.Equal(LlmStatus.NotConfigured, store.State.Card!.SentenceStatus);

            store.Dispatch(StudyIntent.TranslateTapped.Instance);
            Assert.Equal(0, translator.Calls);
            Assert.Null(store.State.Card!.TranslationStatus);

            store.Dispatch(new StudyIntent.SentenceRequested(Reply, null, replyOption: true));
            store.Dispatch(StudyIntent.TranslateTapped.Instance);
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (store.State.Card!.TranslationStatus != LlmStatus.Success && DateTime.UtcNow < deadline)
            {
                await Task.Delay(5);
            }

            Assert.Equal(1, translator.Calls);
            Assert.Equal("перевод", store.State.Card.Translation);
            Assert.True(store.State.Card.TranslationRevealed);
        }

        [Fact]
        public async Task With_the_setting_off_npc_sentence_cards_translate_as_before()
        {
            using var store = Store(configured: true, translateOnlyReplies: false, out _);
            store.Dispatch(new StudyIntent.Open(Npc, new[] { Reply }));
            store.Dispatch(new StudyIntent.SentenceRequested(Npc));
            await WaitForSentenceAsync(store);

            store.Dispatch(StudyIntent.RevealNext.Instance);

            Assert.Equal(3, store.State.Card!.RevealDepth);
            Assert.True(store.State.Card.TranslationRevealed);
        }

        [Fact]
        public async Task Word_cards_on_npc_lines_keep_the_full_ladder_and_translation_when_only_replies_are_translated()
        {
            using var store = Store(configured: true, translateOnlyReplies: true, out _);
            store.Dispatch(new StudyIntent.Open(Npc, new[] { Reply }));
            store.Dispatch(new StudyIntent.WordTapped(Npc, "want"));
            Assert.Equal(1, store.State.Card!.RevealDepth);

            store.Dispatch(StudyIntent.RevealNext.Instance); // rung 2: first LLM call
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (store.State.Card!.Llm.Status != LlmStatus.Success && DateTime.UtcNow < deadline)
            {
                await Task.Delay(5);
            }

            Assert.Equal(2, store.State.Card!.RevealDepth);
            store.Dispatch(StudyIntent.RevealNext.Instance); // rung 3
            Assert.Equal(3, store.State.Card!.RevealDepth);
            store.Dispatch(StudyIntent.RevealNext.Instance); // rung 4: translation
            Assert.Equal(4, store.State.Card!.RevealDepth);
            Assert.True(store.State.Card.TranslationRevealed);
            Assert.Equal("Да?", store.State.Card.Llm.Explanation!.Translation);
        }
    }
}

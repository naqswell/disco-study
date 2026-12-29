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
    public class ParagraphBuilderTests
    {
        private const string LongLine =
            "The squalor here is unusual and the children look happy today even though the whole building is falling apart around them. Nobody seems to care about the broken windows at all.";

        private static TranscriptEntry Entry(int seq, TranscriptEntryKind kind, string speaker, string text, int entryId = 0)
        {
            return new TranscriptEntry(seq, kind, new DialogueLine(speaker, text, 29, entryId == 0 ? 500 + seq : entryId), 1, DateTime.Now);
        }

        [Fact]
        public void Beat_ends_at_the_target_and_stops_at_the_players_last_spoken_reply()
        {
            var transcript = new[]
            {
                Entry(1, TranscriptEntryKind.Line, "Kim Kitsuragi", "Earlier line that belongs to the previous beat."),
                Entry(2, TranscriptEntryKind.You, "You", "A reply the player chose."),
                Entry(3, TranscriptEntryKind.Line, "Kim Kitsuragi", LongLine),
                Entry(4, TranscriptEntryKind.Line, "Kim Kitsuragi", "Another short line in the same beat."),
            };

            var snapshot = ParagraphBuilder.Build(transcript, 4)!;

            Assert.Equal(new[] { 3, 4 }, snapshot.Entries.Select(e => e.Seq).ToArray());
            Assert.Equal("29:503-29:504", snapshot.ParagraphId);
            Assert.True(snapshot.WordCount >= 25);
            Assert.Equal(3, snapshot.Sentences.Count); // 2 sentences in the long line + 1 in the short line
            Assert.Equal(new[] { 1, 2, 3 }, snapshot.Sentences.Select(s => s.Index).ToArray());
            Assert.Equal("Kim Kitsuragi", snapshot.Sentences[0].Speaker);
            Assert.Equal(3, snapshot.Sentences[0].EntrySeq);
            Assert.Equal(0, snapshot.Sentences[0].SentenceIndexInEntry);
            Assert.Equal(1, snapshot.Sentences[1].SentenceIndexInEntry);
            Assert.Equal(4, snapshot.Sentences[2].EntrySeq);
            Assert.True(ParagraphBuilder.IsEligible(snapshot));
        }

        [Fact]
        public void A_one_entry_beat_is_eligible_when_it_has_enough_words()
        {
            var transcript = new[]
            {
                Entry(1, TranscriptEntryKind.You, "You", "A reply the player chose."),
                Entry(2, TranscriptEntryKind.Line, "Kim Kitsuragi", LongLine),
            };

            var snapshot = ParagraphBuilder.Build(transcript, 2)!;

            Assert.Single(snapshot.Entries);
            Assert.Equal(2, snapshot.TargetSeq);
            Assert.True(ParagraphBuilder.IsEligible(snapshot));
            Assert.Equal(string.Empty, ParagraphBuilder.Reason(snapshot));
        }

        [Fact]
        public void Short_beats_are_refused_with_the_short_notice()
        {
            var transcript = new[]
            {
                Entry(1, TranscriptEntryKind.Line, "Kim Kitsuragi", "Yes?"),
                Entry(2, TranscriptEntryKind.Line, "Kim Kitsuragi", "What do you want?"),
            };

            var snapshot = ParagraphBuilder.Build(transcript, 2)!;

            Assert.False(ParagraphBuilder.IsEligible(snapshot));
            Assert.Equal(ParagraphBuilder.TooShortReason, ParagraphBuilder.Reason(snapshot));
            Assert.Null(ParagraphBuilder.Build(transcript, 999));
        }

        [Fact]
        public void Beat_is_capped_at_five_entries_and_trimmed_from_the_top_to_120_words()
        {
            var transcript = new List<TranscriptEntry>();
            for (var i = 1; i <= 7; i++)
            {
                transcript.Add(Entry(i, TranscriptEntryKind.Line, "Kim Kitsuragi", LongLine));
            }

            var snapshot = ParagraphBuilder.Build(transcript, 7)!;

            Assert.True(snapshot.Entries.Count <= 5);
            Assert.True(snapshot.WordCount <= 120);
            Assert.Equal(7, snapshot.Entries[snapshot.Entries.Count - 1].Seq); // the target is never dropped
            Assert.All(snapshot.Entries, e => Assert.True(e.Seq >= 3));
        }
    }

    public class ParagraphExplanationParsingTests
    {
        private static readonly ParagraphSentence[] Sentences =
        {
            new ParagraphSentence(1, "The squalor here is unusual.", "Kim Kitsuragi", 3, new DialogueLine("Kim Kitsuragi", "The squalor here is unusual. The children look happy today.", 29, 503), 0),
            new ParagraphSentence(2, "The children look happy today.", "Kim Kitsuragi", 3, new DialogueLine("Kim Kitsuragi", "The squalor here is unusual. The children look happy today.", 29, 503), 1),
        };

        [Fact]
        public void Parses_the_full_json_and_validates_chunks_candidates_and_translations()
        {
            var content = "{\"gist\":\"The place is poor but the children are happy.\",\"situation\":\"Kim is describing the neighbourhood.\"," +
                          "\"chunks\":[{\"text\":\"the squalor here\",\"plain\":\"this place is very poor\"},{\"text\":\"invented words\",\"plain\":\"dropped\"}," +
                          "{\"text\":\"CHILDREN look happy\",\"plain\":\"the kids seem glad\"},{\"text\":\"today\",\"plain\":\"now\"},{\"text\":\"here\",\"plain\":\"in this place\"},{\"text\":\"unusual\",\"plain\":\"fifth dropped\"}]," +
                          "\"candidate_sentences\":[{\"index\":2,\"why\":\"contrast\"},{\"index\":9,\"why\":\"out of range\"},{\"index\":2,\"why\":\"duplicate\"},{\"index\":1,\"why\":\"opening\"},{\"index\":1,\"why\":\"extra\"},{\"index\":2,\"why\":\"extra2\"}]," +
                          "\"notice\":\"Contrast between squalor and happy children.\",\"translation\":[\"Здесь царит нищета.\",\"Дети сегодня выглядят счастливыми.\"]}";

            var explanation = ParagraphExplanation.FromModelContent(content, Sentences);

            Assert.Equal("The place is poor but the children are happy.", explanation.Gist);
            Assert.Equal("Kim is describing the neighbourhood.", explanation.Situation);
            Assert.Equal("Contrast between squalor and happy children.", explanation.Notice);
            Assert.Equal(4, explanation.Chunks.Count);
            Assert.Equal("The squalor here", explanation.Chunks[0].Text);
            Assert.Equal("this place is very poor", explanation.Chunks[0].Plain);
            Assert.Equal("children look happy", explanation.Chunks[1].Text); // sentence's own casing kept
            Assert.Equal(2, explanation.Candidates.Count);
            Assert.Equal(new[] { 2, 1 }, explanation.Candidates.Select(c => c.Index).ToArray()); // model order is kept (priority)
            Assert.Equal(2, explanation.Translations.Count);
            Assert.True(explanation.HasTranslation);
            Assert.False(explanation.IsEmpty);
        }

        [Fact]
        public void Translation_accepts_a_single_string_and_is_empty_when_absent()
        {
            var single = ParagraphExplanation.FromModelContent("{\"gist\":\"g\",\"translation\":\"one line\"}", Sentences);
            Assert.Single(single.Translations);
            Assert.Equal("one line", single.Translations[0]);

            var none = ParagraphExplanation.FromModelContent("{\"gist\":\"g\"}", Sentences);
            Assert.False(none.HasTranslation);
            Assert.False(none.IsEmpty);
        }

        [Fact]
        public void Rejects_valid_non_object_json_and_keeps_plain_prose_as_gist()
        {
            Assert.True(ParagraphExplanation.FromModelContent("[1,2,3]", Sentences).IsEmpty);
            Assert.True(ParagraphExplanation.FromModelContent("\"text\"", Sentences).IsEmpty);
            Assert.Equal("plain prose answer", ParagraphExplanation.FromModelContent("plain prose answer").Gist);
        }

        [Fact]
        public void Parses_json_inside_a_code_fence()
        {
            var content = "Here you go:\n```json\n{\"gist\":\"main idea\",\"situation\":\"situation\"}\n```";
            var explanation = ParagraphExplanation.FromModelContent(content, Sentences);

            Assert.Equal("main idea", explanation.Gist);
            Assert.Equal("situation", explanation.Situation);
        }
    }

    public class RepliesGroupExplanationParsingTests
    {
        [Fact]
        public void Parses_options_with_validation_sorting_and_caps()
        {
            var content = "{\"options\":[{\"index\":2,\"plain\":\"leave\",\"tone\":\"blunt\"},{\"index\":9,\"plain\":\"out of range\",\"tone\":\"x\"},{\"index\":1,\"plain\":\"ask more\",\"tone\":\"curious\"},{\"index\":2,\"plain\":\"duplicate\",\"tone\":\"dup\"},{\"index\":1,\"plain\":\"dup\",\"tone\":\"dup\"}]," +
                          "\"difference\":\"One asks, one leaves.\",\"notice\":\"Short options.\"}";

            var explanation = RepliesGroupExplanation.FromModelContent(content, 2);

            Assert.Equal(2, explanation.Options.Count);
            Assert.Equal(1, explanation.Options[0].Index);
            Assert.Equal("ask more", explanation.Options[0].Plain);
            Assert.Equal("curious", explanation.Options[0].Tone);
            Assert.Equal(2, explanation.Options[1].Index);
            Assert.Equal("One asks, one leaves.", explanation.Difference);
            Assert.Equal("Short options.", explanation.Notice);
            Assert.False(explanation.IsEmpty);
        }

        [Fact]
        public void Rejects_non_object_json_and_keeps_prose_as_difference()
        {
            Assert.True(RepliesGroupExplanation.FromModelContent("[]", 3).IsEmpty);
            Assert.Equal("plain prose", RepliesGroupExplanation.FromModelContent("plain prose", 3).Difference);
        }
    }

    public class ParagraphRepliesCacheTests
    {
        [Fact]
        public void Paragraph_cache_round_trips_and_ignores_bad_files()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-paracache-" + Guid.NewGuid().ToString("N"));
            try
            {
                var cache = new ParagraphCache(dir);
                var key = ParagraphCache.BuildKey("Russian", "m", "29:503", "B1", StudyPrompts.Version, "English");
                var explanation = new ParagraphExplanation(
                    "gist", "situation",
                    new[] { new SentenceChunk("text", "plain") },
                    new[] { new ParagraphCandidate(2, "contrast") },
                    "notice",
                    new[] { "перевод 1", "перевод 2" });
                cache.Set(key, explanation);
                Assert.True(cache.TryGet(key, out var loaded));
                Assert.Equal("gist", loaded.Gist);
                Assert.Equal("situation", loaded.Situation);
                Assert.Single(loaded.Chunks);
                Assert.Single(loaded.Candidates);
                Assert.Equal(2, loaded.Candidates[0].Index);
                Assert.Equal(2, loaded.Translations.Count);
                Assert.Empty(Directory.GetFiles(dir, "*.tmp"));

                File.WriteAllText(Path.Combine(dir, key + ".json"), "[1,2,3]");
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
        public void Replies_cache_round_trips()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-repliescache-" + Guid.NewGuid().ToString("N"));
            try
            {
                var cache = new RepliesGroupCache(dir);
                var key = RepliesGroupCache.BuildKey("Russian", "m", "29:582-29:583", "B1", StudyPrompts.Version, "English");
                cache.Set(key, new RepliesGroupExplanation(new[] { new RepliesGroupOption(1, "ask", "curious") }, "difference", "notice"));
                Assert.True(cache.TryGet(key, out var loaded));
                Assert.Single(loaded.Options);
                Assert.Equal("ask", loaded.Options[0].Plain);
                Assert.Equal("difference", loaded.Difference);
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

    public class ParagraphRepliesPromptTests
    {
        [Fact]
        public void Paragraph_prompts_are_language_agnostic_and_numbered()
        {
            var system = StudyPrompts.SystemParagraph("Russian", "B1", "German");
            Assert.Contains("simple German", system);
            Assert.Contains("Only the per-sentence translations are in Russian", system);
            Assert.Contains("candidate_sentences", system);
            Assert.Contains("2-4 chunks copied verbatim", system);

            var sentence = new ParagraphSentence(1, "Der Hund ist müde.", "Kim", 3, new DialogueLine("Kim", "Der Hund ist müde.", 12, 34), 0);
            var user = StudyPrompts.UserParagraph("Russian", "B1", "German", new[] { sentence });
            Assert.Contains("Language being learned: German", user);
            Assert.Contains("[1] Kim: Der Hund ist müde.", user);
        }

        [Fact]
        public void Replies_prompts_forbid_recommending_and_number_the_options()
        {
            var system = StudyPrompts.SystemReplies("Russian", "B1", "English");
            Assert.Contains("Do not recommend an option", system);
            Assert.Contains("do not predict consequences", system);
            Assert.Contains("simple English", system);

            var user = StudyPrompts.UserReplies("Russian", "B1", "English", new[] { "Ask about the case.", "Leave." });
            Assert.Contains("[1] Ask about the case.", user);
            Assert.Contains("[2] Leave.", user);
            Assert.Contains("do not pick one", user);
        }
    }

    public class ParagraphRepliesStoreTests
    {
        private const string LongLine =
            "The squalor here is unusual and the children look happy today even though the whole building is falling apart around them. Nobody seems to care about the broken windows at all.";
        private static readonly DialogueLine Line = new DialogueLine("Kim Kitsuragi", LongLine, 29, 503);
        private static readonly DialogueLine Option1 = new DialogueLine("You", "Tell me about the case again.", 29, 582);
        private static readonly DialogueLine Option2 = new DialogueLine("You", "Nothing. Leave.", 29, 583);

        private static TranscriptEntry Entry(int seq, TranscriptEntryKind kind, string speaker, string text)
        {
            return new TranscriptEntry(seq, kind, new DialogueLine(speaker, text, 29, 500 + seq), 1, DateTime.Now);
        }

        private static TranscriptEntry[] Transcript() => new[]
        {
            Entry(1, TranscriptEntryKind.You, "You", "A reply."),
            Entry(2, TranscriptEntryKind.Line, "Kim Kitsuragi", LongLine),
            Entry(3, TranscriptEntryKind.Line, "Kim Kitsuragi", "Another short line in the same beat."),
        };

        private sealed class CardExplainer : IExplainer
        {
            public int ParagraphCalls { get; private set; }
            public int RepliesCalls { get; private set; }
            public TaskCompletionSource<ParagraphExplanation>? ParagraphPending { get; set; }
            public TaskCompletionSource<RepliesGroupExplanation>? RepliesPending { get; set; }
            public Exception? ParagraphError { get; set; }
            public Exception? RepliesError { get; set; }

            public ParagraphExplanation ParagraphAnswer { get; set; } = new ParagraphExplanation(
                "The place is poor but the children are happy.",
                "Kim describes the neighbourhood.",
                new[] { new SentenceChunk("the squalor here", "this place is very poor") },
                new[] { new ParagraphCandidate(1, "contrast") },
                "Contrast between squalor and happy children.",
                new[] { "Здесь царит нищета.", "Дети сегодня выглядят счастливыми." });

            public RepliesGroupExplanation RepliesAnswer { get; set; } = new RepliesGroupExplanation(
                new[] { new RepliesGroupOption(1, "asks about the case again", "curious"), new RepliesGroupOption(2, "drops the topic", "blunt") },
                "One asks, one declines.",
                "Notice tone.");

            public Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default)
                => Task.FromResult(new LlmExplanation("m", "r", "t"));

            public Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default)
                => Task.FromResult(new SentenceExplanation("g", Array.Empty<SentenceChunk>(), "t", "g", "n", "tr"));

            public Task<ParagraphExplanation> ExplainParagraphAsync(IReadOnlyList<ParagraphSentence> sentences, CancellationToken cancellationToken = default)
            {
                ParagraphCalls++;
                if (ParagraphError != null)
                {
                    return Task.FromException<ParagraphExplanation>(ParagraphError);
                }

                return ParagraphPending != null ? ParagraphPending.Task : Task.FromResult(ParagraphAnswer);
            }

            public Task<RepliesGroupExplanation> ExplainRepliesGroupAsync(IReadOnlyList<string> options, CancellationToken cancellationToken = default)
            {
                RepliesCalls++;
                if (RepliesError != null)
                {
                    return Task.FromException<RepliesGroupExplanation>(RepliesError);
                }

                return RepliesPending != null ? RepliesPending.Task : Task.FromResult(RepliesAnswer);
            }
        }

        private sealed class FakeTranslator : ITranslator
        {
            public int Calls { get; private set; }
            public string? LastText { get; private set; }
            public Task<string> TranslateAsync(string text, string sourceLanguage, string targetLanguage, CancellationToken cancellationToken = default)
            {
                Calls++;
                LastText = text;
                return Task.FromResult("перевод");
            }
        }

        private static LlmSettings Settings(bool configured)
        {
            return new LlmSettings
            {
                BaseUrl = "https://llm.example/v1",
                ApiKey = configured ? "key" : string.Empty,
                Model = "m",
                TargetLanguage = "Russian",
                LearnerLevel = "B1",
            };
        }

        private static StudyDependencies Dependencies(bool configured, CardExplainer explainer, FakeTranslator? translator, string dir, bool translateOnlyReplies = false)
        {
            return new StudyDependencies(
                Settings(configured),
                null,
                null,
                explainer,
                "cfg",
                null,
                translator,
                null,
                true,
                translateOnlyReplies,
                null,
                new ParagraphCache(Path.Combine(dir, "p")),
                new RepliesGroupCache(Path.Combine(dir, "r")));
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
        public async Task Paragraph_request_opens_with_the_explanation_and_reveals_translation_without_a_second_call()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-para-store-" + Guid.NewGuid().ToString("N"));
            try
            {
                var explainer = new CardExplainer { ParagraphPending = new TaskCompletionSource<ParagraphExplanation>() };
                using var store = new StudyStore(Dependencies(true, explainer, null, dir));
                store.Dispatch(new StudyIntent.Open(Line, new[] { Option1 }, Transcript()));
                store.Dispatch(new StudyIntent.ParagraphRequested(2));

                var loading = store.State.Card!;
                Assert.Equal(StudyCardScope.Paragraph, loading.Scope);
                Assert.Equal(LlmStatus.Loading, loading.ParagraphStatus);
                Assert.Equal(1, loading.RevealDepth);
                Assert.False(loading.TranslationRevealed);
                Assert.Equal(2, store.State.CardAnchorSeq);
                Assert.Equal(2, loading.ParagraphSentences.Count); // the long line has two sentences
                Assert.Equal(1, explainer.ParagraphCalls);

                explainer.ParagraphPending.SetResult(explainer.ParagraphAnswer);
                await WaitUntilAsync(() => store.State.Card!.ParagraphStatus == LlmStatus.Success);
                var card = store.State.Card!;
                Assert.Equal("The place is poor but the children are happy.", card.ParagraphInfo!.Gist);
                Assert.Equal(1, card.RevealDepth);
                Assert.False(card.TranslationRevealed);
                Assert.False(card.CanBeSaved);

                store.Dispatch(StudyIntent.RevealNext.Instance);
                Assert.Equal(2, store.State.Card!.RevealDepth);
                Assert.True(store.State.Card.TranslationRevealed);
                Assert.Equal(1, explainer.ParagraphCalls);
                Assert.Equal(LlmStatus.Success, store.State.Card.ParagraphStatus);

                // Saving a paragraph is a no-op.
                store.Dispatch(StudyIntent.SaveCard.Instance);
                Assert.False(store.State.Card!.Saved);
                Assert.True(store.State.IsOpen);

                // Dismiss and ask for the same beat again: cached, no new call, translation hidden until asked.
                store.Dispatch(StudyIntent.DismissCard.Instance);
                store.Dispatch(new StudyIntent.ParagraphRequested(2));
                Assert.Equal(1, store.State.Card!.RevealDepth); // fresh cached card opens at depth 1
                Assert.Equal(LlmStatus.Cached, store.State.Card.ParagraphStatus);
                Assert.Equal(1, explainer.ParagraphCalls);
                store.Dispatch(StudyIntent.RevealNext.Instance);
                Assert.Equal(2, store.State.Card!.RevealDepth);
                Assert.Equal(1, explainer.ParagraphCalls);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void Too_short_beat_is_refused_with_a_notice_and_no_call()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-para-short-" + Guid.NewGuid().ToString("N"));
            try
            {
                var explainer = new CardExplainer();
                using var store = new StudyStore(Dependencies(true, explainer, null, dir));
                var transcript = new[] { Entry(1, TranscriptEntryKind.Line, "Kim Kitsuragi", "Yes?") };

                store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>(), transcript));
                store.Dispatch(new StudyIntent.ParagraphRequested(1));

                Assert.Null(store.State.Card);
                Assert.Equal(ParagraphBuilder.TooShortReason, store.State.Notice);
                Assert.Equal(0, explainer.ParagraphCalls);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Fact]
        public async Task Offline_paragraph_card_uses_the_keyless_translator_for_its_translation()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-para-offline-" + Guid.NewGuid().ToString("N"));
            try
            {
                var explainer = new CardExplainer();
                var translator = new FakeTranslator();
                using var store = new StudyStore(Dependencies(false, explainer, translator, dir));
                store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>(), Transcript()));
                store.Dispatch(new StudyIntent.ParagraphRequested(2));

                var card = store.State.Card!;
                Assert.Equal(LlmStatus.NotConfigured, card.ParagraphStatus);
                Assert.Equal(1, card.RevealDepth);

                store.Dispatch(StudyIntent.TranslateTapped.Instance);
                await WaitUntilAsync(() => store.State.Card!.TranslationStatus == LlmStatus.Success);

                Assert.Equal(1, translator.Calls);
                Assert.Equal("перевод", store.State.Card!.Translation);
                Assert.Equal(2, store.State.Card.RevealDepth);
                Assert.True(store.State.Card.TranslationRevealed);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Fact]
        public async Task Translate_only_replies_blocks_translation_on_paragraph_cards()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-para-onlyreplies-" + Guid.NewGuid().ToString("N"));
            try
            {
                var explainer = new CardExplainer();
                var translator = new FakeTranslator();
                using var store = new StudyStore(Dependencies(false, explainer, translator, dir, translateOnlyReplies: true));
                store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>(), Transcript()));
                store.Dispatch(new StudyIntent.ParagraphRequested(2));
                store.Dispatch(StudyIntent.RevealNext.Instance);
                store.Dispatch(StudyIntent.TranslateTapped.Instance);
                await Task.Delay(30);

                Assert.Equal(1, store.State.Card!.RevealDepth);
                Assert.False(store.State.Card.TranslationRevealed);
                Assert.Equal(0, translator.Calls);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Fact]
        public async Task Paragraph_error_retries_through_reveal_next()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-para-error-" + Guid.NewGuid().ToString("N"));
            try
            {
                var explainer = new CardExplainer { ParagraphError = new LlmException("boom") };
                using var store = new StudyStore(Dependencies(true, explainer, null, dir));
                store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>(), Transcript()));
                store.Dispatch(new StudyIntent.ParagraphRequested(2));
                await WaitUntilAsync(() => store.State.Card!.ParagraphStatus == LlmStatus.Error);
                Assert.Equal("boom", store.State.Card!.ErrorMessage);

                explainer.ParagraphError = null;
                store.Dispatch(StudyIntent.RevealNext.Instance);
                await WaitUntilAsync(() => store.State.Card!.ParagraphStatus == LlmStatus.Success);
                Assert.Equal(2, explainer.ParagraphCalls);
                Assert.Equal("The place is poor but the children are happy.", store.State.Card!.ParagraphInfo!.Gist);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Fact]
        public async Task Replies_group_card_explains_all_options_and_is_lookup_only()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-replies-store-" + Guid.NewGuid().ToString("N"));
            try
            {
                var explainer = new CardExplainer { RepliesPending = new TaskCompletionSource<RepliesGroupExplanation>() };
                var translator = new FakeTranslator();
                using var store = new StudyStore(Dependencies(true, explainer, translator, dir));
                store.Dispatch(new StudyIntent.Open(Line, new[] { Option1, Option2 }, Transcript()));
                store.Dispatch(StudyIntent.RepliesGroupRequested.Instance);

                var loading = store.State.Card!;
                Assert.Equal(StudyCardScope.RepliesGroup, loading.Scope);
                Assert.Equal(LlmStatus.Loading, loading.RepliesStatus);
                Assert.Equal(2, loading.RepliesLines.Count);
                Assert.Null(store.State.CardAnchorSeq);
                Assert.Equal(1, explainer.RepliesCalls);

                explainer.RepliesPending.SetResult(explainer.RepliesAnswer);
                await WaitUntilAsync(() => store.State.Card!.RepliesStatus == LlmStatus.Success);
                var card = store.State.Card!;
                Assert.Equal(2, card.RepliesInfo!.Options.Count);
                Assert.Equal("One asks, one declines.", card.RepliesInfo.Difference);
                Assert.False(card.CanBeSaved);

                // No ladder, no translation, no saving.
                store.Dispatch(StudyIntent.RevealNext.Instance);
                store.Dispatch(StudyIntent.TranslateTapped.Instance);
                store.Dispatch(StudyIntent.SaveCard.Instance);
                await Task.Delay(30);
                Assert.Equal(0, translator.Calls);
                Assert.False(store.State.Card!.Saved);
                Assert.Equal(StudyCardScope.RepliesGroup, store.State.Card.Scope);

                // Cached reopen makes no new call.
                store.Dispatch(StudyIntent.DismissCard.Instance);
                store.Dispatch(StudyIntent.RepliesGroupRequested.Instance);
                Assert.Equal(LlmStatus.Cached, store.State.Card!.RepliesStatus);
                Assert.Equal(1, explainer.RepliesCalls);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void Replies_group_with_no_options_shows_a_notice_and_no_call()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-replies-none-" + Guid.NewGuid().ToString("N"));
            try
            {
                var explainer = new CardExplainer();
                using var store = new StudyStore(Dependencies(true, explainer, null, dir));
                store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>(), Transcript()));
                store.Dispatch(StudyIntent.RepliesGroupRequested.Instance);

                Assert.Null(store.State.Card);
                Assert.Equal("No reply choices on screen", store.State.Notice);
                Assert.Equal(0, explainer.RepliesCalls);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Fact]
        public async Task Sentence_request_with_an_explicit_sentence_index_opens_that_sentence()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-sentence-index-" + Guid.NewGuid().ToString("N"));
            try
            {
                var options = new LlmSettings { BaseUrl = "https://llm.example/v1", ApiKey = string.Empty, Model = "m", TargetLanguage = "Russian", LearnerLevel = "B1" };
                var explainer = new CardExplainer();
                using var store = new StudyStore(new StudyDependencies(options, null, null, explainer, "cfg"));
                var line = new DialogueLine("Kim Kitsuragi", "The squalor here is unusual. The children look happy today.", 29, 503);
                store.Dispatch(new StudyIntent.Open(line, Array.Empty<DialogueLine>()));
                store.Dispatch(new StudyIntent.SentenceRequested(line, 2, replyOption: false, sentenceIndex: 1));

                Assert.Equal(StudyCardScope.Sentence, store.State.Card!.Scope);
                Assert.Equal(1, store.State.Card.SentenceIndex);
                Assert.Equal("The children look happy today.", store.State.Card.Sentence);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }

    public class AppleParagraphRepliesKindTests
    {
        private sealed class FakeRunner : IAppleIntelligenceRunner
        {
            public string? LastKind { get; private set; }
            public string? LastUser { get; private set; }
            public Task<AppleIntelligenceProbe> ProbeAsync(CancellationToken cancellationToken = default) => Task.FromResult(new AppleIntelligenceProbe(true));

            public Task<string> CompleteAsync(string kind, string systemPrompt, string userPrompt, int maxTokens, CancellationToken cancellationToken = default)
            {
                LastKind = kind;
                LastUser = userPrompt;
                if (kind == "paragraph")
                {
                    return Task.FromResult("{\"gist\":\"g\",\"situation\":\"s\",\"chunks\":[],\"candidate_sentences\":[],\"notice\":\"n\",\"translation\":[\"t1\",\"t2\"]}");
                }

                if (kind == "replies")
                {
                    return Task.FromResult("{\"options\":[{\"index\":1,\"plain\":\"p\",\"tone\":\"t\"}],\"difference\":\"d\",\"notice\":\"n\"}");
                }

                return Task.FromResult("{}");
            }
        }

        [Fact]
        public async Task Apple_client_sends_paragraph_and_replies_kinds_and_parses_their_answers()
        {
            var settings = new LlmSettings { TargetLanguage = "Russian", LearnLanguage = "English", LearnerLevel = "B1", Provider = LlmProvider.AppleIntelligence, AppleIntelligenceAvailable = true };
            var runner = new FakeRunner();
            var client = new AppleIntelligenceClient(settings, runner);
            var line = new DialogueLine("Kim", "One sentence here. Two sentences here.", 1, 1);
            var sentences = new[]
            {
                new ParagraphSentence(1, "One sentence here.", "Kim", 1, line, 0),
                new ParagraphSentence(2, "Two sentences here.", "Kim", 1, line, 1),
            };

            var paragraph = await client.ExplainParagraphAsync(sentences);
            Assert.Equal("paragraph", runner.LastKind);
            Assert.Equal("g", paragraph.Gist);
            Assert.Equal(2, paragraph.Translations.Count);

            var replies = await client.ExplainRepliesGroupAsync(new[] { "First option." });
            Assert.Equal("replies", runner.LastKind);
            Assert.Single(replies.Options);
            Assert.Equal("d", replies.Difference);
        }
    }
}

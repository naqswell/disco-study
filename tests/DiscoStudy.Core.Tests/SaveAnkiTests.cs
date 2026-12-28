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
    public class WordStoreTests
    {
        private static readonly DateTime Noon = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);

        private sealed class TempFile : IDisposable
        {
            public TempFile()
            {
                DirectoryPath = Path.Combine(Path.GetTempPath(), "discostudy-words-" + Guid.NewGuid().ToString("N"));
                FilePath = Path.Combine(DirectoryPath, "words.json");
            }

            public string DirectoryPath { get; }

            public string FilePath { get; }

            public void Dispose()
            {
                try
                {
                    if (Directory.Exists(DirectoryPath))
                    {
                        Directory.Delete(DirectoryPath, true);
                    }
                }
                catch (IOException)
                {
                }
            }
        }

        private static SavedWordRequest Request(string word, string entryKey = "12:34", string line = "The squalor here is unusual.") =>
            new SavedWordRequest
            {
                Word = word,
                Lemma = word.ToLowerInvariant(),
                Line = line,
                Speaker = "Kim Kitsuragi",
                EntryKey = entryKey,
                Gloss = "(noun) a state of extreme poverty",
                Meaning = "нищета",
                Rephrase = "This place is very poor.",
                Translation = "Здесь царит нищета.",
                Language = "Russian",
            };

        [Fact]
        public void Save_writes_a_learning_row_and_persists_it_across_reopen()
        {
            using var temp = new TempFile();
            var store = new WordStore(temp.FilePath, () => Noon);

            var result = store.Save(Request("squalor"));

            Assert.Equal(SaveOutcome.Saved, result.Outcome);
            Assert.True(result.Added);
            Assert.Equal(1, result.SessionDeckCount);
            Assert.Equal(1, store.Count);
            Assert.Equal(1, store.DeckCount);
            Assert.True(store.Contains("12:34", "Squalor"));
            Assert.True(File.Exists(temp.FilePath));

            var row = store.Words.Single();
            Assert.Equal(1, row.Id);
            Assert.Equal("squalor", row.Word);
            Assert.Equal("squalor", row.Lemma);
            Assert.Equal("The squalor here is unusual.", row.Line);
            Assert.Equal("Kim Kitsuragi", row.Speaker);
            Assert.Equal("12:34", row.EntryKey);
            Assert.Equal("(noun) a state of extreme poverty", row.Gloss);
            Assert.Equal("нищета", row.Meaning);
            Assert.Equal("This place is very poor.", row.Rephrase);
            Assert.Equal("Здесь царит нищета.", row.Translation);
            Assert.Equal("Russian", row.Language);
            Assert.Equal("2026-12-28T12:00:00Z", row.SavedAtUtc);
            Assert.Equal(WordStore.StatusLearning, row.Status);

            var reopened = new WordStore(temp.FilePath, () => Noon);
            Assert.Equal(string.Empty, reopened.LoadError);
            var reloaded = reopened.Words.Single();
            Assert.Equal(row.Meaning, reloaded.Meaning);
            Assert.Equal(row.Gloss, reloaded.Gloss);
            Assert.Equal("2026-12-28T12:00:00Z", reloaded.SavedAtUtc);
            Assert.True(reopened.Contains("12:34", "squalor"));

            // Ids keep counting after a reload.
            Assert.Equal(2, reopened.Save(Request("gloom")).Word!.Id);
        }

        [Fact]
        public void Same_word_in_the_same_line_is_a_duplicate_but_another_line_is_new()
        {
            using var temp = new TempFile();
            var store = new WordStore(temp.FilePath, () => Noon);

            store.Save(Request("squalor"));
            var duplicate = store.Save(Request("  SQUALOR  "));

            Assert.Equal(SaveOutcome.Duplicate, duplicate.Outcome);
            Assert.False(duplicate.Added);
            Assert.Equal(1, duplicate.Word!.Id);
            Assert.Contains("Already saved", duplicate.Note);
            Assert.Equal(1, store.Count);
            Assert.Equal(1, duplicate.SessionDeckCount);

            var otherLine = store.Save(Request("squalor", entryKey: "12:35", line: "Squalor everywhere."));
            Assert.Equal(SaveOutcome.Saved, otherLine.Outcome);
            Assert.Equal(2, store.Count);
            Assert.Equal(2, otherLine.Word!.Id);
        }

        [Fact]
        public void Eighth_save_is_learning_the_ninth_to_twelfth_go_to_the_tray_and_the_thirteenth_is_refused()
        {
            using var temp = new TempFile();
            var store = new WordStore(temp.FilePath, () => Noon);

            for (var i = 1; i <= WordStore.SoftCap; i++)
            {
                var saved = store.Save(Request("word" + i));
                Assert.Equal(SaveOutcome.Saved, saved.Outcome);
                Assert.Equal(WordStore.StatusLearning, saved.Word!.Status);
                Assert.Equal(i, saved.SessionDeckCount);
            }

            for (var i = WordStore.SoftCap + 1; i <= WordStore.HardCap; i++)
            {
                var tray = store.Save(Request("word" + i));
                Assert.Equal(SaveOutcome.SavedToTray, tray.Outcome);
                Assert.True(tray.Added);
                Assert.Equal(WordStore.StatusTray, tray.Word!.Status);
                Assert.Equal(WordStore.SoftCap, tray.SessionDeckCount);
                Assert.Equal(i - WordStore.SoftCap, tray.SessionTrayCount);
                Assert.Contains("recap tray", tray.Note);
            }

            var full = store.Save(Request("word13"));
            Assert.Equal(SaveOutcome.SessionFull, full.Outcome);
            Assert.False(full.Added);
            Assert.Null(full.Word);
            Assert.Contains("Session limit", full.Note);
            Assert.Equal(WordStore.HardCap, store.Count);
            Assert.Equal(WordStore.SoftCap, store.DeckCount);
            Assert.Equal(WordStore.HardCap - WordStore.SoftCap, store.Words.Count(w => w.Status == WordStore.StatusTray));

            // Dedupe still wins over the hard cap.
            Assert.Equal(SaveOutcome.Duplicate, store.Save(Request("word1")).Outcome);
        }

        [Fact]
        public void A_twenty_minute_gap_starts_a_new_session_with_a_fresh_cap()
        {
            using var temp = new TempFile();
            var now = Noon;
            var store = new WordStore(temp.FilePath, () => now);
            for (var i = 1; i <= WordStore.SoftCap; i++)
            {
                store.Save(Request("word" + i));
            }

            Assert.Equal(SaveOutcome.SavedToTray, store.Save(Request("word9")).Outcome);

            now = now.AddMinutes(10);
            Assert.Equal(SaveOutcome.SavedToTray, store.Save(Request("word10")).Outcome);
            Assert.Equal(10, store.Words.Single(w => w.Word == "word10").Id);

            now = now.AddMinutes(21);
            var fresh = store.Save(Request("word11"));
            Assert.Equal(SaveOutcome.Saved, fresh.Outcome);
            Assert.Equal(WordStore.StatusLearning, fresh.Word!.Status);
            Assert.Equal(1, fresh.SessionDeckCount);
            Assert.Equal(0, fresh.SessionTrayCount);
            Assert.Equal(11, store.Count);
        }

        [Fact]
        public void A_corrupt_file_is_moved_aside_and_reported_instead_of_being_overwritten()
        {
            using var temp = new TempFile();
            Directory.CreateDirectory(temp.DirectoryPath);
            File.WriteAllText(temp.FilePath, "{ not json");

            var store = new WordStore(temp.FilePath, () => Noon);

            Assert.NotEqual(string.Empty, store.LoadError);
            Assert.Equal(0, store.Count);
            Assert.False(File.Exists(temp.FilePath));
            Assert.Single(Directory.GetFiles(temp.DirectoryPath, "words.json.corrupt-*"));

            Assert.Equal(SaveOutcome.Saved, store.Save(Request("squalor")).Outcome);
            Assert.True(File.Exists(temp.FilePath));
        }

        [Fact]
        public void Corrupt_files_in_the_same_second_get_unique_backup_names()
        {
            using var temp = new TempFile();
            Directory.CreateDirectory(temp.DirectoryPath);
            File.WriteAllText(temp.FilePath, "{\"words\": {}}");
            var store = new WordStore(temp.FilePath, () => Noon);
            Assert.NotEqual(string.Empty, store.LoadError);
            Assert.Single(Directory.GetFiles(temp.DirectoryPath, "words.json.corrupt-*"));

            File.WriteAllText(temp.FilePath, "{ bad again");
            var second = new WordStore(temp.FilePath, () => Noon);
            Assert.NotEqual(string.Empty, second.LoadError);
            Assert.Equal(2, Directory.GetFiles(temp.DirectoryPath, "words.json.corrupt-*").Length);
        }

        [Fact]
        public void Unknown_statuses_are_kept_verbatim_and_never_exported_while_empty_becomes_learning()
        {
            using var temp = new TempFile();
            Directory.CreateDirectory(temp.DirectoryPath);
            File.WriteAllText(temp.FilePath,
                "{\"version\":1,\"words\":[" +
                "{\"id\":1,\"word\":\"squalor\",\"line\":\"The squalor here.\",\"entryKey\":\"12:34\",\"status\":\"dropped\"}," +
                "{\"id\":2,\"word\":\"gloom\",\"line\":\"Gloom everywhere.\",\"entryKey\":\"12:35\",\"status\":\"\"}," +
                "{\"id\":3,\"word\":\"trayword\",\"line\":\"A tray word.\",\"entryKey\":\"12:36\",\"status\":\"tray\"}]}");

            var store = new WordStore(temp.FilePath, () => Noon);

            Assert.Equal("dropped", store.Words[0].Status);
            Assert.Equal(WordStore.StatusLearning, store.Words[1].Status);
            Assert.Equal(WordStore.StatusTray, store.Words[2].Status);
            var notes = AnkiExporter.BuildNotes(store.Words);
            Assert.Single(notes);
            Assert.Equal("gloom", notes[0].Word);
        }

        [Fact]
        public void Reloading_within_the_session_window_restores_the_counts_and_a_longer_gap_starts_fresh()
        {
            using var temp = new TempFile();
            var store = new WordStore(temp.FilePath, () => Noon);
            for (var i = 1; i <= WordStore.SoftCap; i++)
            {
                store.Save(Request("word" + i));
            }

            // One minute later (new process / game restart): the session continues, so the 9th save is a tray save.
            var restarted = new WordStore(temp.FilePath, () => Noon.AddMinutes(1));
            var ninth = restarted.Save(Request("word9"));
            Assert.Equal(SaveOutcome.SavedToTray, ninth.Outcome);
            Assert.Equal(WordStore.SoftCap, ninth.SessionDeckCount);
            Assert.Equal(1, ninth.SessionTrayCount);

            // Half an hour later: a new session with a fresh cap.
            var later = new WordStore(temp.FilePath, () => Noon.AddMinutes(30));
            var tenth = later.Save(Request("word10"));
            Assert.Equal(SaveOutcome.Saved, tenth.Outcome);
            Assert.Equal(1, tenth.SessionDeckCount);
            Assert.Equal(0, tenth.SessionTrayCount);
            Assert.Equal(WordStore.StatusLearning, tenth.Word!.Status);
        }

        [Fact]
        public void Failed_persist_rolls_back_counts_and_ids_and_leaves_no_row()
        {
            using var temp = new TempFile();
            Directory.CreateDirectory(temp.FilePath); // a directory in the file's place makes the move fail
            var store = new WordStore(temp.FilePath, () => Noon);

            Assert.ThrowsAny<IOException>(() => store.Save(Request("squalor")));
            Assert.Equal(0, store.Count);
            Assert.Empty(store.Words);
            Assert.False(store.Contains("12:34", "squalor"));

            Directory.Delete(temp.FilePath);
            var retry = store.Save(Request("squalor"));
            Assert.Equal(SaveOutcome.Saved, retry.Outcome);
            Assert.Equal(1, retry.Word!.Id);
            Assert.Equal(1, retry.SessionDeckCount);
            Assert.Equal(0, retry.SessionTrayCount);
        }

        [Fact]
        public void Update_answers_fills_an_empty_row_once_and_persists()
        {
            using var temp = new TempFile();
            var store = new WordStore(temp.FilePath, () => Noon);
            store.Save(new SavedWordRequest { Word = "squalor", EntryKey = "12:34", Line = "The squalor here.", Gloss = "(noun) poverty" });

            Assert.False(store.UpdateAnswers("99:99", "squalor", "m", "r", "t"));
            Assert.True(store.UpdateAnswers("12:34", "Squalor", "нищета", "This place is poor.", "Здесь нищета."));
            Assert.False(store.UpdateAnswers("12:34", "squalor", "нищета", "This place is poor.", "Здесь нищета."));

            var reloaded = new WordStore(temp.FilePath, () => Noon).Words.Single();
            Assert.Equal("нищета", reloaded.Meaning);
            Assert.Equal("This place is poor.", reloaded.Rephrase);
            Assert.Equal("Здесь нищета.", reloaded.Translation);
            Assert.Equal("(noun) poverty", reloaded.Gloss);
        }
    }

    public class SaveFlowTests
    {
        private const string SampleTsv =
            "squalor\tn\ta state of extreme poverty\t\n" +
            "stop\tv\tto come to an end\t\n";

        private static readonly DialogueLine Line = new DialogueLine("Kim Kitsuragi", "The squalor here is unusual.", 12, 34);

        private sealed class FakeExplainer : IExplainer
        {
            public int Calls { get; private set; }

            public LlmExplanation Answer { get; set; } = new LlmExplanation("нищета", "This place is very poor.", "Здесь царит нищета.");

            public TaskCompletionSource<LlmExplanation>? Pending { get; set; }

            public Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default)
            {
                Calls++;
                return Pending != null ? Pending.Task : Task.FromResult(Answer);
            }

            public Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default)
            {
                return Task.FromResult(new SentenceExplanation("gist", Array.Empty<SentenceChunk>(), string.Empty, string.Empty, string.Empty, string.Empty));
            }
        }

        private sealed class FakeTranslator : ITranslator
        {
            public Task<string> TranslateAsync(string text, string sourceLanguage, string targetLanguage, CancellationToken cancellationToken = default)
            {
                return Task.FromResult("Тут грязно.");
            }
        }

        private sealed class Workspace : IDisposable
        {
            public Workspace()
            {
                DirectoryPath = Path.Combine(Path.GetTempPath(), "discostudy-save-" + Guid.NewGuid().ToString("N"));
                Words = new WordStore(Path.Combine(DirectoryPath, "words.json"));
            }

            public string DirectoryPath { get; }

            public WordStore Words { get; }

            public void Dispose()
            {
                try
                {
                    if (Directory.Exists(DirectoryPath))
                    {
                        Directory.Delete(DirectoryPath, true);
                    }
                }
                catch (IOException)
                {
                }
            }
        }

        private static LlmSettings OfflineSettings() => new LlmSettings
        {
            ApiKey = string.Empty,
            Model = "m",
            TargetLanguage = "Russian",
            LearnerLevel = "B1",
        };

        private static LlmSettings ConfiguredSettings() => new LlmSettings
        {
            BaseUrl = "https://llm.example/v1",
            ApiKey = "k",
            Model = "m",
            TargetLanguage = "Russian",
            LearnerLevel = "B1",
        };

        private static WordNetDictionary Dictionary() => WordNetDictionary.Load(new StringReader(SampleTsv));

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
        public void Tapping_a_word_never_writes_to_the_word_store()
        {
            using var ws = new Workspace();
            using var store = new StudyStore(new StudyDependencies(OfflineSettings(), Dictionary(), null, null, "cfg", null, null, ws.Words));
            var labels = new List<string>();
            store.ObserveLabels(label => labels.Add(label.Message));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));

            Assert.NotNull(store.State.Card);
            Assert.False(store.State.Card!.Saved);
            Assert.Equal(0, ws.Words.Count);
            Assert.False(File.Exists(ws.Words.FilePath));
            Assert.DoesNotContain(labels, l => l.StartsWith("Saved", StringComparison.Ordinal));
        }

        [Fact]
        public void Saving_offline_stores_the_wordnet_gloss_and_closes_the_panel_by_default()
        {
            using var ws = new Workspace();
            using var store = new StudyStore(new StudyDependencies(OfflineSettings(), Dictionary(), null, null, "cfg", null, null, ws.Words));
            var labels = new List<string>();
            store.ObserveLabels(label => labels.Add(label.Message));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            store.Dispatch(StudyIntent.SaveCard.Instance);

            var row = ws.Words.Words.Single();
            Assert.Equal("squalor", row.Word);
            Assert.Equal("squalor", row.Lemma);
            Assert.Equal(Line.Text, row.Line);
            Assert.Equal("Kim Kitsuragi", row.Speaker);
            Assert.Equal("12:34", row.EntryKey);
            Assert.Equal("(noun) a state of extreme poverty", row.Gloss);
            Assert.Equal(string.Empty, row.Meaning);
            Assert.Equal(string.Empty, row.Rephrase);
            Assert.Equal(string.Empty, row.Translation);
            Assert.Equal("Russian", row.Language);
            Assert.Equal(WordStore.StatusLearning, row.Status);
            Assert.EndsWith("Z", row.SavedAtUtc);

            Assert.False(store.State.IsOpen);
            Assert.Null(store.State.Card);
            Assert.Contains(labels, l => l.StartsWith("Saved word \"squalor\"", StringComparison.Ordinal));
            Assert.Contains(labels, l => l == "Panel closed after save");
        }

        [Fact]
        public async Task Saving_after_the_ai_answer_includes_meaning_rephrase_and_translation()
        {
            using var ws = new Workspace();
            var explainer = new FakeExplainer();
            var cache = new ExplanationCache(Path.Combine(ws.DirectoryPath, "cache"));
            using var store = new StudyStore(new StudyDependencies(ConfiguredSettings(), Dictionary(), cache, explainer, "cfg", null, null, ws.Words));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            Assert.Equal(0, explainer.Calls); // rung 1: no AI call on tap
            store.Dispatch(StudyIntent.RevealNext.Instance); // rung 2: first call
            await WaitUntilAsync(() => store.State.Card?.Llm.Status == LlmStatus.Success);
            store.Dispatch(StudyIntent.RevealNext.Instance); // rung 3: meaning in Russian
            store.Dispatch(StudyIntent.RevealNext.Instance); // rung 4: translation
            store.Dispatch(StudyIntent.SaveCard.Instance);

            var row = ws.Words.Words.Single();
            Assert.Equal("(noun) a state of extreme poverty", row.Gloss);
            Assert.Equal("нищета", row.Meaning);
            Assert.Equal("This place is very poor.", row.Rephrase);
            Assert.Equal("Здесь царит нищета.", row.Translation);
            Assert.Equal(1, explainer.Calls);
            Assert.False(store.State.IsOpen);
        }

        [Fact]
        public async Task Saving_after_the_keyless_translate_chip_keeps_the_plain_translation()
        {
            using var ws = new Workspace();
            using var store = new StudyStore(new StudyDependencies(OfflineSettings(), Dictionary(), null, null, "cfg", null, new FakeTranslator(), ws.Words, closeAfterSave: false));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            store.Dispatch(StudyIntent.TranslateTapped.Instance);
            await WaitUntilAsync(() => store.State.Card?.TranslationStatus == LlmStatus.Success);
            store.Dispatch(StudyIntent.SaveCard.Instance);

            var row = ws.Words.Words.Single();
            Assert.Equal("Тут грязно.", row.Translation);
            Assert.Equal(string.Empty, row.Meaning);
            Assert.Equal("(noun) a state of extreme poverty", row.Gloss);
        }

        [Fact]
        public void With_close_after_save_off_the_card_shows_the_saved_state_and_a_duplicate_keeps_one_row()
        {
            using var ws = new Workspace();
            using var store = new StudyStore(new StudyDependencies(OfflineSettings(), Dictionary(), null, null, "cfg", null, null, ws.Words, closeAfterSave: false));
            var labels = new List<string>();
            store.ObserveLabels(label => labels.Add(label.Message));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            store.Dispatch(StudyIntent.SaveCard.Instance);

            Assert.True(store.State.IsOpen);
            Assert.NotNull(store.State.Card);
            Assert.True(store.State.Card!.Saved);
            Assert.Contains("Saved ✓ 1 / 8", store.State.Card.SaveNote);
            Assert.Equal(1, ws.Words.Count);

            store.Dispatch(StudyIntent.SaveCard.Instance);

            Assert.True(store.State.Card!.Saved);
            Assert.Equal("Already saved — not added again.", store.State.Card.SaveNote);
            Assert.Equal(1, ws.Words.Count);
            Assert.Contains(labels, l => l.StartsWith("Already saved:", StringComparison.Ordinal));
        }

        [Fact]
        public void Retapping_a_saved_word_marks_the_new_card_as_saved()
        {
            using var ws = new Workspace();
            using var store = new StudyStore(new StudyDependencies(OfflineSettings(), Dictionary(), null, null, "cfg", null, null, ws.Words, closeAfterSave: false));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            store.Dispatch(StudyIntent.SaveCard.Instance);
            store.Dispatch(StudyIntent.DismissCard.Instance);
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));

            Assert.NotNull(store.State.Card);
            Assert.True(store.State.Card!.Saved);
            Assert.Equal(string.Empty, store.State.Card.SaveNote);
            Assert.Equal(1, ws.Words.Count);
        }

        [Fact]
        public void A_tray_save_keeps_the_panel_open_with_the_tray_note()
        {
            using var ws = new Workspace();
            using var store = new StudyStore(new StudyDependencies(OfflineSettings(), Dictionary(), null, null, "cfg", null, null, ws.Words));
            var labels = new List<string>();
            store.ObserveLabels(label => labels.Add(label.Message));

            for (var i = 1; i <= WordStore.SoftCap; i++)
            {
                ws.Words.Save(new SavedWordRequest { Word = "word" + i, EntryKey = "1:1", Line = "Line " + i });
            }

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            store.Dispatch(StudyIntent.SaveCard.Instance);

            Assert.True(store.State.IsOpen);
            Assert.NotNull(store.State.Card);
            Assert.True(store.State.Card!.Saved);
            Assert.Contains("recap tray", store.State.Card.SaveNote);
            Assert.Equal(WordStore.StatusTray, ws.Words.Words.Single(w => w.Word == "squalor").Status);
            Assert.Contains(labels, l => l.Contains("recap tray"));
        }

        [Fact]
        public async Task Saving_while_the_ai_answer_is_loading_keeps_the_panel_open_and_fills_the_row_when_it_arrives()
        {
            using var ws = new Workspace();
            var explainer = new FakeExplainer { Pending = new TaskCompletionSource<LlmExplanation>() };
            var cache = new ExplanationCache(Path.Combine(ws.DirectoryPath, "cache"));
            using var store = new StudyStore(new StudyDependencies(ConfiguredSettings(), Dictionary(), cache, explainer, "cfg", null, null, ws.Words));
            var labels = new List<string>();
            store.ObserveLabels(label => labels.Add(label.Message));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            Assert.Equal(LlmStatus.NotFetched, store.State.Card!.Llm.Status);
            store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(LlmStatus.Loading, store.State.Card!.Llm.Status);

            store.Dispatch(StudyIntent.SaveCard.Instance);

            Assert.True(store.State.IsOpen); // no auto-close while the AI reply is still in flight
            Assert.True(store.State.Card!.Saved);
            Assert.Contains("AI answer", store.State.Card.SaveNote);
            var pending = ws.Words.Words.Single();
            Assert.Equal("(noun) a state of extreme poverty", pending.Gloss);
            Assert.Equal(string.Empty, pending.Meaning);
            Assert.DoesNotContain(labels, l => l == "Panel closed after save");

            explainer.Pending.SetResult(new LlmExplanation("нищета", "This place is very poor.", "Здесь царит нищета."));
            await WaitUntilAsync(() => store.State.Card?.Llm.Status == LlmStatus.Success);

            // At rung 2 only the rephrase is revealed, so only the rephrase reaches the row:
            // the meaning and translation stay hidden until rungs 3 and 4 are revealed.
            var filled = ws.Words.Words.Single();
            Assert.Equal("This place is very poor.", filled.Rephrase);
            Assert.Equal(string.Empty, filled.Meaning);
            Assert.Equal(string.Empty, filled.Translation);
            Assert.Contains(labels, l => l.Contains("updated with the revealed answers"));

            store.Dispatch(StudyIntent.RevealNext.Instance); // rung 3: meaning
            Assert.Equal("нищета", ws.Words.Words.Single().Meaning);
            Assert.Equal(string.Empty, ws.Words.Words.Single().Translation);

            store.Dispatch(StudyIntent.RevealNext.Instance); // rung 4: translation
            var finalRow = ws.Words.Words.Single();
            Assert.Equal("нищета", finalRow.Meaning);
            Assert.Equal("This place is very poor.", finalRow.Rephrase);
            Assert.Equal("Здесь царит нищета.", finalRow.Translation);
        }

        [Fact]
        public async Task An_already_saved_word_revealed_only_to_rung_2_never_gets_the_hidden_meaning_or_translation()
        {
            using var ws = new Workspace();
            ws.Words.Save(new SavedWordRequest { Word = "squalor", EntryKey = "12:34", Line = Line.Text, Gloss = "(noun) a state of extreme poverty" });
            var explainer = new FakeExplainer();
            var cache = new ExplanationCache(Path.Combine(ws.DirectoryPath, "cache"));
            using var store = new StudyStore(new StudyDependencies(ConfiguredSettings(), Dictionary(), cache, explainer, "cfg", null, null, ws.Words));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            Assert.True(store.State.Card!.Saved);
            store.Dispatch(StudyIntent.RevealNext.Instance); // rung 2 only

            Assert.Equal(LlmStatus.Success, store.State.Card!.Llm.Status);
            var row = ws.Words.Words.Single();
            Assert.Equal("This place is very poor.", row.Rephrase);
            Assert.Equal(string.Empty, row.Meaning);
            Assert.Equal(string.Empty, row.Translation);
        }

        [Fact]
        public void Save_on_a_sentence_card_or_without_a_card_is_a_no_op()
        {
            using var ws = new Workspace();
            using var store = new StudyStore(new StudyDependencies(OfflineSettings(), Dictionary(), null, null, "cfg", null, null, ws.Words));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(StudyIntent.SaveCard.Instance); // no card open
            Assert.Null(store.State.Card);
            Assert.Equal(0, ws.Words.Count);

            store.Dispatch(new StudyIntent.SentenceRequested(Line));
            Assert.Equal(StudyCardScope.Sentence, store.State.Card!.Scope);
            store.Dispatch(StudyIntent.SaveCard.Instance);
            Assert.Equal(StudyCardScope.Sentence, store.State.Card!.Scope);
            Assert.False(store.State.Card.Saved);
            Assert.Equal(0, ws.Words.Count);
        }

        [Fact]
        public void Save_unavailable_and_storage_failure_show_a_note_and_keep_the_panel_open()
        {
            using var temp = new Workspace();
            using (var noStore = new StudyStore(new StudyDependencies(OfflineSettings(), Dictionary(), null, null, "cfg")))
            {
                noStore.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
                noStore.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
                noStore.Dispatch(StudyIntent.SaveCard.Instance);
                Assert.True(noStore.State.IsOpen);
                Assert.NotNull(noStore.State.Card);
                Assert.False(noStore.State.Card!.Saved);
                Assert.Contains("not available", noStore.State.Card.SaveNote);
            }

            // A directory in the file's place makes the store's write fail.
            var blockedPath = Path.Combine(temp.DirectoryPath, "blocked-words");
            Directory.CreateDirectory(blockedPath);
            var blockedStore = new WordStore(blockedPath);
            var labels = new List<string>();
            using (var failing = new StudyStore(new StudyDependencies(OfflineSettings(), Dictionary(), null, null, "cfg", null, null, blockedStore)))
            {
                failing.ObserveLabels(label => labels.Add(label.Message));
                failing.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
                failing.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
                failing.Dispatch(StudyIntent.SaveCard.Instance);
                Assert.True(failing.State.IsOpen);
                Assert.NotNull(failing.State.Card);
                Assert.False(failing.State.Card!.Saved);
                Assert.Contains("Save failed", failing.State.Card.SaveNote);
                Assert.Equal(0, blockedStore.Count);
            }

            Assert.Contains(labels, l => l.StartsWith("Save failed:", StringComparison.Ordinal));
        }

        [Fact]
        public void Session_full_keeps_the_panel_open_without_marking_the_card_saved()
        {
            using var ws = new Workspace();
            for (var i = 1; i <= WordStore.HardCap; i++)
            {
                ws.Words.Save(new SavedWordRequest { Word = "word" + i, EntryKey = "1:1", Line = "Line " + i });
            }

            using var store = new StudyStore(new StudyDependencies(OfflineSettings(), Dictionary(), null, null, "cfg", null, null, ws.Words));
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            store.Dispatch(StudyIntent.SaveCard.Instance);

            Assert.True(store.State.IsOpen);
            Assert.NotNull(store.State.Card);
            Assert.False(store.State.Card!.Saved);
            Assert.Contains("Session limit", store.State.Card.SaveNote);
            Assert.Equal(WordStore.HardCap, ws.Words.Count);
        }

        [Fact]
        public void A_duplicate_save_with_close_after_save_on_keeps_the_panel_open_and_flags_the_card_saved()
        {
            using var ws = new Workspace();
            ws.Words.Save(new SavedWordRequest { Word = "squalor", EntryKey = "12:34", Line = Line.Text });
            using var store = new StudyStore(new StudyDependencies(OfflineSettings(), Dictionary(), null, null, "cfg", null, null, ws.Words));
            var labels = new List<string>();
            store.ObserveLabels(label => labels.Add(label.Message));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            Assert.True(store.State.Card!.Saved);
            store.Dispatch(StudyIntent.SaveCard.Instance);

            Assert.True(store.State.IsOpen);
            Assert.True(store.State.Card!.Saved);
            Assert.Equal("Already saved — not added again.", store.State.Card.SaveNote);
            Assert.Equal(1, ws.Words.Count);
            Assert.DoesNotContain(labels, l => l == "Panel closed after save");
        }

        [Fact]
        public void Saved_flag_and_save_note_survive_every_card_update()
        {
            var card = new StudyCard(Line, "squalor", "squalor", "squalor", WordNetStatus.Found, Array.Empty<WordNetSense>(), LlmCard.Loading());
            Assert.False(card.Saved);
            Assert.Equal(string.Empty, card.SaveNote);

            var updated = card
                .WithSave(true, "Saved to the recap tray")
                .WithLlm(LlmCard.Success(new LlmExplanation("m", "r", "t")))
                .WithTranslation(LlmStatus.Success, "tr", string.Empty)
                .WithHint("hint")
                .WithSentence(LlmStatus.NotConfigured, null, string.Empty);

            Assert.True(updated.Saved);
            Assert.Equal("Saved to the recap tray", updated.SaveNote);
            Assert.Equal("hint", updated.ActionHint);

            var duplicate = updated.WithSave(false, "Already saved — not added again.");
            Assert.True(duplicate.Saved); // never unsets a saved card
            Assert.Equal("Already saved — not added again.", duplicate.SaveNote);
        }

        [Fact]
        public void A_stale_card_saved_action_is_ignored_by_the_reducer()
        {
            var card = new StudyCard(Line, "squalor", "squalor", "squalor", WordNetStatus.Found, Array.Empty<WordNetSense>(), LlmCard.NotConfigured());
            var state = new StudyState(true, Line, Array.Empty<DialogueLine>(), card, 5);

            var next = StudyReducer.Reduce(state, new StudyAction.CardSaved(4, true, "old"));

            Assert.Same(state, next);
            var applied = StudyReducer.Reduce(state, new StudyAction.CardSaved(5, true, "Saved ✓ 1 / 8 this session"));
            Assert.True(applied.Card!.Saved);
            Assert.Equal("Saved ✓ 1 / 8 this session", applied.Card.SaveNote);
        }
    }

    public class AnkiExporterTests
    {
        private static SavedWord Word(
            string word = "squalor",
            string line = "The squalor here is unusual.",
            string entryKey = "12:34",
            string status = WordStore.StatusLearning,
            string speaker = "Kim Kitsuragi",
            string gloss = "(noun) a state of extreme poverty",
            string meaning = "нищета",
            string rephrase = "This place is very poor.",
            string translation = "Здесь царит нищета.",
            string language = "Russian") =>
            new SavedWord
            {
                Word = word,
                Line = line,
                EntryKey = entryKey,
                Status = status,
                Speaker = speaker,
                Gloss = gloss,
                Meaning = meaning,
                Rephrase = rephrase,
                Translation = translation,
                Language = language,
            };

        [Fact]
        public void Cloze_wraps_only_the_first_whole_word_match_and_escapes_html()
        {
            var cloze = AnkiExporter.ClozeSentence("\"Don't stop,\" Kim said. The stop was brief.", "stop");

            Assert.Equal("&quot;Don&#x27;t {{c1::stop}},&quot; Kim said. The stop was brief.", cloze);
            Assert.Equal(1, CountOf(cloze, "{{c1::"));
        }

        [Fact]
        public void Cloze_does_not_match_inside_a_longer_word_and_ignores_case()
        {
            Assert.Equal("The runner will {{c1::run}} fast.", AnkiExporter.ClozeSentence("The runner will run fast.", "run"));
            Assert.Equal("{{c1::squalor}} everywhere.", AnkiExporter.ClozeSentence("squalor everywhere.", "Squalor"));
            Assert.Equal("A {{c1::well-known}} fact.", AnkiExporter.ClozeSentence("A well-known fact.", "well-known"));
        }

        [Fact]
        public void Cloze_falls_back_to_an_appended_cloze_when_the_word_is_not_in_the_line()
        {
            var cloze = AnkiExporter.ClozeSentence("Nothing here.", "ghost");

            Assert.Equal("Nothing here. — {{c1::ghost}}", cloze);
            Assert.Equal(1, CountOf(cloze, "{{c1::"));
        }

        [Fact]
        public void Front_has_the_speaker_and_exactly_one_cloze()
        {
            var front = AnkiExporter.BuildFront(Word());

            Assert.Contains("<div class=\"speaker\">Kim Kitsuragi</div>", front);
            Assert.Contains("<div class=\"line\">The {{c1::squalor}} here is unusual.</div>", front);
            Assert.Equal(1, CountOf(front, "{{c1::"));
        }

        [Fact]
        public void Back_prefers_the_target_language_meaning_and_orders_rephrase_before_translation()
        {
            var back = AnkiExporter.BuildBack(Word());

            Assert.StartsWith("<div class=\"meaning\">нищета</div>", back);
            Assert.DoesNotContain("extreme poverty", back);
            Assert.Contains("<div class=\"label\">Plain English</div><div class=\"rephrase\">This place is very poor.</div>", back);
            Assert.Contains("<div class=\"label\">Translation · Russian</div><div class=\"translation\">Здесь царит нищета.</div>", back);
            Assert.True(back.IndexOf("нищета", StringComparison.Ordinal) < back.IndexOf("Plain English", StringComparison.Ordinal));
            Assert.True(back.IndexOf("Plain English", StringComparison.Ordinal) < back.IndexOf("Translation · Russian", StringComparison.Ordinal));
        }

        [Fact]
        public void Back_uses_the_wordnet_gloss_when_no_ai_meaning_was_saved()
        {
            var back = AnkiExporter.BuildBack(Word(meaning: string.Empty, rephrase: string.Empty, translation: string.Empty));

            Assert.Equal("<div class=\"meaning\">(noun) a state of extreme poverty</div>", back);
            Assert.DoesNotContain("Plain English", back);
            Assert.DoesNotContain("Translation", back);
        }

        [Fact]
        public void Back_escapes_html_keeps_line_breaks_and_handles_an_empty_word()
        {
            var back = AnkiExporter.BuildBack(Word(meaning: "<b>bold</b>\nsecond line", rephrase: string.Empty, translation: string.Empty));
            Assert.Equal("<div class=\"meaning\">&lt;b&gt;bold&lt;/b&gt;<br>second line</div>", back);

            var empty = AnkiExporter.BuildBack(Word(gloss: string.Empty, meaning: string.Empty, rephrase: string.Empty, translation: string.Empty));
            Assert.Contains("No meaning was saved", empty);
        }

        [Fact]
        public void Notes_cover_only_deck_rows_deduped_on_word_and_line_with_one_cloze_each()
        {
            var rows = new[]
            {
                Word(),
                Word(word: "SQUALOR"), // same word + line: duplicate
                Word(word: "unusual", gloss: "(adj) not common", meaning: string.Empty, rephrase: string.Empty, translation: string.Empty),
                Word(word: "trayword", entryKey: "12:35", line: "A tray word here.", status: WordStore.StatusTray),
                Word(word: "elsewhere", entryKey: "13:1", line: "Squalor elsewhere."),
            };

            var notes = AnkiExporter.BuildNotes(rows);

            Assert.Equal(3, notes.Count);
            Assert.DoesNotContain(notes, n => n.Word == "trayword");
            Assert.Equal(1, notes.Count(n => n.Word.Equals("squalor", StringComparison.OrdinalIgnoreCase)));
            Assert.All(notes, n => Assert.Equal(1, CountOf(n.Front, "{{c1::")));
            Assert.All(notes, n => Assert.Contains("disco-study", n.Tags));
            Assert.Equal("disco-study lang::russian", notes[0].Tags);
            Assert.Equal("12:34", notes[0].EntryKey);
        }

        [Fact]
        public void Front_escapes_the_speaker_and_tags_slug_the_language_like_the_python_exporter()
        {
            var escaped = AnkiExporter.BuildFront(Word(speaker: "A&B <i>"));
            Assert.Contains("A&amp;B &lt;i&gt;</div>", escaped);

            Assert.Equal("disco-study lang::russian", AnkiExporter.BuildTags(Word(language: "Russian")));
            Assert.Equal("disco-study lang::brazilian-portuguese", AnkiExporter.BuildTags(Word(language: "Brazilian Portuguese")));
            Assert.Equal("disco-study", AnkiExporter.BuildTags(Word(language: "  ")));

            var back = AnkiExporter.BuildBack(Word(translation: "<x>", language: "Klingon <y>"));
            Assert.Contains("<div class=\"label\">Translation · Klingon &lt;y&gt;</div>", back);
            Assert.Contains("<div class=\"translation\">&lt;x&gt;</div>", back);
        }

        [Fact]
        public void Normalize_word_is_length_preserving_simple_lowercase()
        {
            Assert.Equal("squalor", WordStore.NormalizeWord("  SQUALOR "));
            Assert.Equal("istanbul", WordStore.NormalizeWord("Istanbul"));
            Assert.Equal("İstanbul", WordStore.NormalizeWord("İstanbul")); // stays one char per char, same as Python
            Assert.Equal("café", WordStore.NormalizeWord("CAFÉ"));
        }

        private static int CountOf(string text, string needle)
        {
            var count = 0;
            var index = 0;
            while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }

            return count;
        }
    }
}

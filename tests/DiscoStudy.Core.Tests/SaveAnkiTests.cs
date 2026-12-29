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

        private static SavedSentenceRequest SentenceRequest(
            string sentence = "The squalor here is unusual.",
            string entryKey = "12:34") =>
            new SavedSentenceRequest
            {
                Sentence = sentence,
                Speaker = "Kim Kitsuragi",
                Line = "The squalor here is unusual. It is cold.",
                EntryKey = entryKey,
                KeyChunk = "The squalor here",
                Gist = "This place is very poor.",
                Chunks = new List<SavedChunk>
                {
                    new SavedChunk { Text = "The squalor here", Plain = "this place's extreme poverty" },
                    new SavedChunk { Text = "is unusual", Plain = "is not normal" },
                },
                Notice = "notice the contrast",
                Grammar = "subject + be + adjective",
                Tone = "matter-of-fact",
                Translation = "Здесь царит нищета.",
                Language = "Russian",
            };

        [Fact]
        public void Save_writes_a_row_and_persists_it_across_reopen()
        {
            using var temp = new TempFile();
            var store = new WordStore(temp.FilePath);

            var result = store.Save(Request("squalor"));

            Assert.Equal(SaveOutcome.Saved, result.Outcome);
            Assert.True(result.Added);
            Assert.Equal(1, result.TotalCount);
            Assert.Equal(1, store.Count);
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
            Assert.EndsWith("Z", row.SavedAtUtc);
            Assert.Equal(WordStore.StatusSaved, row.Status);

            var reopened = new WordStore(temp.FilePath);
            Assert.Equal(string.Empty, reopened.LoadError);
            var reloaded = reopened.Words.Single();
            Assert.Equal(row.Meaning, reloaded.Meaning);
            Assert.Equal(row.Gloss, reloaded.Gloss);
            Assert.Equal(row.SavedAtUtc, reloaded.SavedAtUtc);
            Assert.True(reopened.Contains("12:34", "squalor"));

            // Ids keep counting after a reload.
            Assert.Equal(2, reopened.Save(Request("gloom")).Word!.Id);
        }

        [Fact]
        public void Same_word_in_the_same_line_is_a_duplicate_but_another_line_is_new()
        {
            using var temp = new TempFile();
            var store = new WordStore(temp.FilePath);

            store.Save(Request("squalor"));
            var duplicate = store.Save(Request("  SQUALOR  "));

            Assert.Equal(SaveOutcome.Duplicate, duplicate.Outcome);
            Assert.False(duplicate.Added);
            Assert.Equal(1, duplicate.Word!.Id);
            Assert.Equal(1, duplicate.TotalCount);
            Assert.Contains("Already saved", duplicate.Note);
            Assert.Equal(1, store.Count);

            var otherLine = store.Save(Request("squalor", entryKey: "12:35", line: "Squalor everywhere."));
            Assert.Equal(SaveOutcome.Saved, otherLine.Outcome);
            Assert.Equal(2, store.Count);
            Assert.Equal(2, otherLine.Word!.Id);
        }

        [Fact]
        public void Saves_are_never_capped_and_every_saved_word_is_exported()
        {
            using var temp = new TempFile();
            var store = new WordStore(temp.FilePath);

            for (var i = 1; i <= 25; i++)
            {
                var saved = store.Save(Request("word" + i));
                Assert.Equal(SaveOutcome.Saved, saved.Outcome);
                Assert.True(saved.Added);
                Assert.Equal(i, saved.TotalCount);
                Assert.Equal(WordStore.StatusSaved, saved.Word!.Status);
            }

            Assert.Equal(25, store.Count);
            Assert.Equal(25, AnkiExporter.BuildNotes(store.Words).Count);
            Assert.Equal(SaveOutcome.Duplicate, store.Save(Request("word1")).Outcome);
        }

        [Fact]
        public void A_corrupt_file_is_moved_aside_and_reported_instead_of_being_overwritten()
        {
            using var temp = new TempFile();
            Directory.CreateDirectory(temp.DirectoryPath);
            File.WriteAllText(temp.FilePath, "{ not json");

            var store = new WordStore(temp.FilePath);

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
            var store = new WordStore(temp.FilePath);
            Assert.NotEqual(string.Empty, store.LoadError);
            Assert.Single(Directory.GetFiles(temp.DirectoryPath, "words.json.corrupt-*"));

            File.WriteAllText(temp.FilePath, "{ bad again");
            var second = new WordStore(temp.FilePath);
            Assert.NotEqual(string.Empty, second.LoadError);
            Assert.Equal(2, Directory.GetFiles(temp.DirectoryPath, "words.json.corrupt-*").Length);
        }

        [Fact]
        public void Legacy_statuses_stay_readable_and_every_saved_row_is_exported()
        {
            using var temp = new TempFile();
            Directory.CreateDirectory(temp.DirectoryPath);
            File.WriteAllText(temp.FilePath,
                "{\"version\":1,\"words\":[" +
                "{\"id\":1,\"word\":\"squalor\",\"line\":\"The squalor here.\",\"entryKey\":\"12:34\",\"status\":\"dropped\"}," +
                "{\"id\":2,\"word\":\"gloom\",\"line\":\"Gloom everywhere.\",\"entryKey\":\"12:35\",\"status\":\"\"}," +
                "{\"id\":3,\"word\":\"trayword\",\"line\":\"A tray word.\",\"entryKey\":\"12:36\",\"status\":\"tray\"}]}");

            var store = new WordStore(temp.FilePath);

            // Old files from the capped build are read as-is; the exporter no longer filters by status.
            Assert.Equal("dropped", store.Words[0].Status);
            Assert.Equal(WordStore.StatusSaved, store.Words[1].Status);
            Assert.Equal("tray", store.Words[2].Status);
            var notes = AnkiExporter.BuildNotes(store.Words);
            Assert.Equal(3, notes.Count);
            Assert.Contains(notes, n => n.Word == "squalor");
            Assert.Contains(notes, n => n.Word == "trayword");
        }

        [Fact]
        public void Failed_persist_rolls_back_ids_and_leaves_no_row()
        {
            using var temp = new TempFile();
            Directory.CreateDirectory(temp.FilePath); // a directory in the file's place makes the move fail
            var store = new WordStore(temp.FilePath);

            Assert.ThrowsAny<IOException>(() => store.Save(Request("squalor")));
            Assert.Equal(0, store.Count);
            Assert.Empty(store.Words);
            Assert.False(store.Contains("12:34", "squalor"));

            Directory.Delete(temp.FilePath);
            var retry = store.Save(Request("squalor"));
            Assert.Equal(SaveOutcome.Saved, retry.Outcome);
            Assert.Equal(1, retry.Word!.Id);
            Assert.Equal(1, retry.TotalCount);
        }

        [Fact]
        public void Update_answers_fills_an_empty_row_once_and_persists()
        {
            using var temp = new TempFile();
            var store = new WordStore(temp.FilePath);
            store.Save(new SavedWordRequest { Word = "squalor", EntryKey = "12:34", Line = "The squalor here.", Gloss = "(noun) poverty" });

            Assert.False(store.UpdateAnswers("99:99", "squalor", "m", "r", "t"));
            Assert.True(store.UpdateAnswers("12:34", "Squalor", "нищета", "This place is poor.", "Здесь нищета."));
            Assert.False(store.UpdateAnswers("12:34", "squalor", "нищета", "This place is poor.", "Здесь нищета."));

            var reloaded = new WordStore(temp.FilePath).Words.Single();
            Assert.Equal("нищета", reloaded.Meaning);
            Assert.Equal("This place is poor.", reloaded.Rephrase);
            Assert.Equal("Здесь нищета.", reloaded.Translation);
            Assert.Equal("(noun) poverty", reloaded.Gloss);
        }

        [Fact]
        public void Save_sentence_writes_a_row_and_persists_it_across_reopen()
        {
            using var temp = new TempFile();
            var store = new WordStore(temp.FilePath);

            var result = store.SaveSentence(SentenceRequest());

            Assert.Equal(SaveOutcome.Saved, result.Outcome);
            Assert.True(result.Added);
            Assert.Equal(1, result.TotalCount);
            Assert.Equal(1, store.SentenceCount);
            Assert.Equal(0, store.Count);
            Assert.True(store.ContainsSentence("12:34", "  THE SQUALOR HERE IS UNUSUAL. "));
            var row = store.Sentences.Single();
            Assert.Equal(1, row.Id);
            Assert.Equal("The squalor here is unusual.", row.Sentence);
            Assert.Equal("Kim Kitsuragi", row.Speaker);
            Assert.Equal("The squalor here is unusual. It is cold.", row.Line);
            Assert.Equal("12:34", row.EntryKey);
            Assert.Equal("The squalor here", row.KeyChunk);
            Assert.Equal("This place is very poor.", row.Gist);
            Assert.Equal(2, row.Chunks.Count);
            Assert.Equal("The squalor here", row.Chunks[0].Text);
            Assert.Equal("this place's extreme poverty", row.Chunks[0].Plain);
            Assert.Equal("notice the contrast", row.Notice);
            Assert.Equal("subject + be + adjective", row.Grammar);
            Assert.Equal("matter-of-fact", row.Tone);
            Assert.Equal("Здесь царит нищета.", row.Translation);
            Assert.Equal("Russian", row.Language);
            Assert.Equal(WordStore.StatusSaved, row.Status);
            Assert.EndsWith("Z", row.SavedAtUtc);

            var reopened = new WordStore(temp.FilePath);
            Assert.Equal(string.Empty, reopened.LoadError);
            var reloaded = reopened.Sentences.Single();
            Assert.Equal(row.Sentence, reloaded.Sentence);
            Assert.Equal(row.KeyChunk, reloaded.KeyChunk);
            Assert.Equal(row.Gist, reloaded.Gist);
            Assert.Equal(row.Chunks.Count, reloaded.Chunks.Count);
            Assert.Equal(row.Chunks[1].Plain, reloaded.Chunks[1].Plain);
            Assert.Equal(row.Translation, reloaded.Translation);

            // Ids stay unique across words and sentences.
            Assert.Equal(2, reopened.Save(Request("squalor")).Word!.Id);
            Assert.Equal(3, reopened.SaveSentence(SentenceRequest("Another sentence here.", "12:35")).Sentence!.Id);
        }

        [Fact]
        public void Same_sentence_in_the_same_line_is_a_duplicate_but_another_line_or_sentence_is_new()
        {
            using var temp = new TempFile();
            var store = new WordStore(temp.FilePath);

            store.SaveSentence(SentenceRequest());
            var duplicate = store.SaveSentence(SentenceRequest("  THE SQUALOR HERE IS UNUSUAL. "));

            Assert.Equal(SaveOutcome.Duplicate, duplicate.Outcome);
            Assert.False(duplicate.Added);
            Assert.Equal(1, duplicate.Sentence!.Id);
            Assert.Equal(1, duplicate.TotalCount);
            Assert.Contains("Already saved", duplicate.Note);
            Assert.Equal(1, store.SentenceCount);

            Assert.Equal(SaveOutcome.Saved, store.SaveSentence(SentenceRequest("It is cold.", "12:34")).Outcome);
            Assert.Equal(SaveOutcome.Saved, store.SaveSentence(SentenceRequest("The squalor here is unusual.", "12:35")).Outcome);
            Assert.Equal(3, store.SentenceCount);
        }

        [Fact]
        public void Update_sentence_answers_fills_revealed_fields_once_and_persists()
        {
            using var temp = new TempFile();
            var store = new WordStore(temp.FilePath);
            store.SaveSentence(new SavedSentenceRequest
            {
                Sentence = "The squalor here is unusual.",
                Speaker = "Kim Kitsuragi",
                Line = "The squalor here is unusual.",
                EntryKey = "12:34",
                Language = "Russian",
            });

            Assert.False(store.UpdateSentenceAnswers(new SavedSentenceRequest { Sentence = "Other.", EntryKey = "12:34", Gist = "x" }));
            var step1 = SentenceRequest();
            step1.Gist = "This place is very poor.";
            step1.Translation = string.Empty;
            step1.Notice = string.Empty;
            step1.Grammar = string.Empty;
            step1.Tone = string.Empty;
            step1.Chunks = new List<SavedChunk> { new SavedChunk { Text = "The squalor here", Plain = "extreme poverty" } };
            Assert.True(store.UpdateSentenceAnswers(step1));
            Assert.False(store.UpdateSentenceAnswers(step1));

            var row1 = store.Sentences.Single();
            Assert.Equal("The squalor here", row1.KeyChunk);
            Assert.Equal("This place is very poor.", row1.Gist);
            Assert.Single(row1.Chunks);
            Assert.Equal(string.Empty, row1.Notice);

            var step2 = SentenceRequest();
            step2.Gist = string.Empty;
            step2.KeyChunk = string.Empty;
            step2.Chunks = new List<SavedChunk>();
            step2.Translation = string.Empty;
            Assert.True(store.UpdateSentenceAnswers(step2));

            var afterStep2 = new WordStore(temp.FilePath).Sentences.Single();
            Assert.Equal("The squalor here", afterStep2.KeyChunk); // empty later request never wipes revealed fields
            Assert.Equal("This place is very poor.", afterStep2.Gist);
            Assert.Single(afterStep2.Chunks);
            Assert.Equal("notice the contrast", afterStep2.Notice);
            Assert.Equal("subject + be + adjective", afterStep2.Grammar);
            Assert.Equal("matter-of-fact", afterStep2.Tone);
            Assert.Equal(string.Empty, afterStep2.Translation);

            var step3 = SentenceRequest();
            step3.Gist = string.Empty;
            step3.KeyChunk = string.Empty;
            step3.Chunks = new List<SavedChunk>();
            step3.Notice = string.Empty;
            step3.Grammar = string.Empty;
            step3.Tone = string.Empty;
            Assert.True(store.UpdateSentenceAnswers(step3));

            var reloaded = new WordStore(temp.FilePath).Sentences.Single();
            Assert.Equal("Здесь царит нищета.", reloaded.Translation);
            Assert.Equal("Russian", reloaded.Language);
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

            public SentenceExplanation SentenceAnswer { get; set; } =
                new SentenceExplanation("gist", Array.Empty<SentenceChunk>(), string.Empty, string.Empty, string.Empty, string.Empty);

            public TaskCompletionSource<SentenceExplanation>? SentencePending { get; set; }

            public Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default)
            {
                Calls++;
                return Pending != null ? Pending.Task : Task.FromResult(Answer);
            }

            public Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default)
            {
                return SentencePending != null ? SentencePending.Task : Task.FromResult(SentenceAnswer);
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
        public void Saving_offline_stores_the_wordnet_gloss_and_keeps_the_panel_open()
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
            Assert.Equal(WordStore.StatusSaved, row.Status);
            Assert.EndsWith("Z", row.SavedAtUtc);

            Assert.True(store.State.IsOpen);
            Assert.NotNull(store.State.Card);
            Assert.True(store.State.Card!.Saved);
            Assert.Equal("Saved ✓ — word #1 in your card list.", store.State.Card.SaveNote);
            Assert.Contains(labels, l => l.StartsWith("Saved word \"squalor\"", StringComparison.Ordinal));
            Assert.DoesNotContain(labels, l => l == "Panel closed after save");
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
            Assert.True(store.State.IsOpen);
            Assert.True(store.State.Card!.Saved);
            Assert.Contains("Saved ✓", store.State.Card.SaveNote);
        }

        [Fact]
        public async Task Saving_after_the_keyless_translate_chip_keeps_the_plain_translation()
        {
            using var ws = new Workspace();
            using var store = new StudyStore(new StudyDependencies(OfflineSettings(), Dictionary(), null, null, "cfg", null, new FakeTranslator(), ws.Words));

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
        public void The_card_shows_the_saved_state_and_a_duplicate_keeps_one_row()
        {
            using var ws = new Workspace();
            using var store = new StudyStore(new StudyDependencies(OfflineSettings(), Dictionary(), null, null, "cfg", null, null, ws.Words));
            var labels = new List<string>();
            store.ObserveLabels(label => labels.Add(label.Message));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            store.Dispatch(StudyIntent.SaveCard.Instance);

            Assert.True(store.State.IsOpen);
            Assert.NotNull(store.State.Card);
            Assert.True(store.State.Card!.Saved);
            Assert.Equal("Saved ✓ — word #1 in your card list.", store.State.Card.SaveNote);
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
            using var store = new StudyStore(new StudyDependencies(OfflineSettings(), Dictionary(), null, null, "cfg", null, null, ws.Words));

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
        public void Many_existing_saves_do_not_block_a_new_one_and_it_keeps_the_panel_open()
        {
            using var ws = new Workspace();
            using var store = new StudyStore(new StudyDependencies(OfflineSettings(), Dictionary(), null, null, "cfg", null, null, ws.Words));
            var labels = new List<string>();
            store.ObserveLabels(label => labels.Add(label.Message));

            for (var i = 1; i <= 20; i++)
            {
                ws.Words.Save(new SavedWordRequest { Word = "word" + i, EntryKey = "1:1", Line = "Line " + i });
            }

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            store.Dispatch(StudyIntent.SaveCard.Instance);

            Assert.True(store.State.IsOpen); // saving keeps the card and panel visible
            Assert.True(store.State.Card!.Saved);
            Assert.Equal("Saved ✓ — word #21 in your card list.", store.State.Card.SaveNote);
            Assert.Equal(21, ws.Words.Count);
            Assert.Equal(WordStore.StatusSaved, ws.Words.Words.Single(w => w.Word == "squalor").Status);
            Assert.Contains(labels, l => l.StartsWith("Saved word \"squalor\"", StringComparison.Ordinal));
            Assert.DoesNotContain(labels, l => l.Contains("session") || l.Contains("tray") || l.Contains("limit"));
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
        public void Save_without_a_card_is_a_no_op_and_saving_a_sentence_card_writes_the_sentence_list()
        {
            using var ws = new Workspace();
            using var store = new StudyStore(new StudyDependencies(OfflineSettings(), Dictionary(), null, null, "cfg", null, null, ws.Words));
            var labels = new List<string>();
            store.ObserveLabels(label => labels.Add(label.Message));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(StudyIntent.SaveCard.Instance); // no card open
            Assert.Null(store.State.Card);
            Assert.Equal(0, ws.Words.Count);
            Assert.Equal(0, ws.Words.SentenceCount);

            store.Dispatch(new StudyIntent.SentenceRequested(Line));
            Assert.Equal(StudyCardScope.Sentence, store.State.Card!.Scope);
            store.Dispatch(StudyIntent.SaveCard.Instance);

            var row = ws.Words.Sentences.Single();
            Assert.Equal(Line.Text, row.Sentence);
            Assert.Equal("Kim Kitsuragi", row.Speaker);
            Assert.Equal(Line.Text, row.Line);
            Assert.Equal("12:34", row.EntryKey);
            Assert.Equal(string.Empty, row.KeyChunk);
            Assert.Equal(string.Empty, row.Gist);
            Assert.Empty(row.Chunks);
            Assert.Equal(string.Empty, row.Notice);
            Assert.Equal(string.Empty, row.Grammar);
            Assert.Equal(string.Empty, row.Tone);
            Assert.Equal(string.Empty, row.Translation);
            Assert.Equal("Russian", row.Language);
            Assert.Equal(WordStore.StatusSaved, row.Status);
            Assert.EndsWith("Z", row.SavedAtUtc);
            Assert.Equal(0, ws.Words.Count);
            Assert.Equal(1, ws.Words.SentenceCount);
            Assert.True(store.State.IsOpen);
            Assert.NotNull(store.State.Card);
            Assert.True(store.State.Card!.Saved);
            Assert.Equal("Saved ✓ — sentence #1 in your card list.", store.State.Card.SaveNote);
            Assert.Contains(labels, l => l.StartsWith("Saved sentence \"The squalor here is unusual.\"", StringComparison.Ordinal));
            Assert.DoesNotContain(labels, l => l == "Panel closed after save");
        }

        [Fact]
        public async Task Saving_a_sentence_card_keeps_the_english_explanation_and_adds_the_translation_only_when_revealed()
        {
            using var ws = new Workspace();
            var explainer = new FakeExplainer
            {
                SentenceAnswer = new SentenceExplanation(
                    "This place is very poor.",
                    new[]
                    {
                        new SentenceChunk("The squalor here", "this place's extreme poverty"),
                        new SentenceChunk("is unusual", "is not normal"),
                    },
                    "matter-of-fact",
                    "subject + be + adjective",
                    "notice the contrast with the previous line",
                    "Здесь царит нищета."),
            };
            var cache = new SentenceCache(Path.Combine(ws.DirectoryPath, "sentence-cache"));
            using var store = new StudyStore(new StudyDependencies(ConfiguredSettings(), Dictionary(), null, explainer, "cfg", cache, null, ws.Words));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Line));
            await WaitUntilAsync(() => store.State.Card?.SentenceStatus == LlmStatus.Success);
            Assert.Equal(2, store.State.Card!.RevealDepth);
            store.Dispatch(StudyIntent.SaveCard.Instance);

            var row = ws.Words.Sentences.Single();
            Assert.Equal("The squalor here", row.KeyChunk);
            Assert.Equal("This place is very poor.", row.Gist);
            Assert.Equal(2, row.Chunks.Count);
            Assert.Equal("The squalor here", row.Chunks[0].Text);
            Assert.Equal("this place's extreme poverty", row.Chunks[0].Plain);
            Assert.Equal("notice the contrast with the previous line", row.Notice);
            Assert.Equal("subject + be + adjective", row.Grammar);
            Assert.Equal("matter-of-fact", row.Tone);
            Assert.Equal(string.Empty, row.Translation); // hidden until Translate is pressed
            Assert.True(store.State.Card!.Saved);

            store.Dispatch(StudyIntent.RevealNext.Instance); // Translate button reveals the AI translation
            Assert.Equal(3, store.State.Card!.RevealDepth);
            Assert.Equal("Здесь царит нищета.", ws.Words.Sentences.Single().Translation);
        }

        [Fact]
        public async Task Saving_a_sentence_card_while_the_ai_answer_is_loading_keeps_the_panel_open_and_fills_the_row_when_it_arrives()
        {
            using var ws = new Workspace();
            var explainer = new FakeExplainer { SentencePending = new TaskCompletionSource<SentenceExplanation>() };
            using var store = new StudyStore(new StudyDependencies(ConfiguredSettings(), Dictionary(), null, explainer, "cfg", null, null, ws.Words));
            var labels = new List<string>();
            store.ObserveLabels(label => labels.Add(label.Message));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Line));
            Assert.Equal(LlmStatus.Loading, store.State.Card!.SentenceStatus);
            store.Dispatch(StudyIntent.SaveCard.Instance);

            Assert.True(store.State.IsOpen);
            Assert.True(store.State.Card!.Saved);
            Assert.Contains("AI answer", store.State.Card.SaveNote);
            Assert.Equal(string.Empty, ws.Words.Sentences.Single().Gist);
            Assert.DoesNotContain(labels, l => l == "Panel closed after save");

            explainer.SentencePending.SetResult(new SentenceExplanation(
                "This place is very poor.",
                new[] { new SentenceChunk("The squalor here", "extreme poverty") },
                "matter-of-fact",
                "grammar",
                "notice",
                "Здесь царит нищета."));
            await WaitUntilAsync(() => store.State.Card?.SentenceStatus == LlmStatus.Success);

            var filled = ws.Words.Sentences.Single();
            Assert.Equal("This place is very poor.", filled.Gist);
            Assert.Equal("The squalor here", filled.KeyChunk);
            Assert.Single(filled.Chunks);
            Assert.Equal("extreme poverty", filled.Chunks[0].Plain);
            Assert.Equal("notice", filled.Notice);
            Assert.Equal("grammar", filled.Grammar);
            Assert.Equal("matter-of-fact", filled.Tone);
            Assert.Equal(string.Empty, filled.Translation); // still hidden until the Translate button
            Assert.Contains(labels, l => l.Contains("Saved sentence") && l.Contains("updated with the revealed answers"));

            store.Dispatch(StudyIntent.RevealNext.Instance); // Translate button
            Assert.Equal("Здесь царит нищета.", ws.Words.Sentences.Single().Translation);

            store.Dispatch(StudyIntent.Close.Instance);
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Line));
            Assert.True(store.State.Card!.Saved);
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
        public void A_duplicate_save_keeps_the_panel_open_and_flags_the_card_saved()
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
        public void Saved_sentence_request_snapshots_only_revealed_fields()
        {
            var info = new SentenceExplanation(
                "This place is very poor.",
                new[]
                {
                    new SentenceChunk("The squalor here", "extreme poverty"),
                    new SentenceChunk("is unusual", "is not normal"),
                },
                "matter-of-fact",
                "subject + be + adjective",
                "notice the contrast",
                "Здесь царит нищета.");

            var depth0 = SavedSentenceRequest.FromCard(
                StudyCard.CreateSentence(Line, Line.Text, 0, 1, LlmStatus.Cached, info, string.Empty, revealDepth: 0),
                "Russian");
            Assert.Equal(Line.Text, depth0.Sentence);
            Assert.Equal("Kim Kitsuragi", depth0.Speaker);
            Assert.Equal("12:34", depth0.EntryKey);
            Assert.Equal("Russian", depth0.Language);
            Assert.Equal(string.Empty, depth0.Gist);
            Assert.Empty(depth0.Chunks);
            Assert.Equal(string.Empty, depth0.KeyChunk);
            Assert.Equal(string.Empty, depth0.Notice);
            Assert.Equal(string.Empty, depth0.Translation);

            var depth1 = SavedSentenceRequest.FromCard(
                StudyCard.CreateSentence(Line, Line.Text, 0, 1, LlmStatus.Success, info, string.Empty, revealDepth: 1),
                "Russian");
            Assert.Equal("This place is very poor.", depth1.Gist);
            Assert.Equal(2, depth1.Chunks.Count);
            Assert.Equal("The squalor here", depth1.KeyChunk);
            Assert.Equal(string.Empty, depth1.Notice);
            Assert.Equal(string.Empty, depth1.Grammar);
            Assert.Equal(string.Empty, depth1.Tone);
            Assert.Equal(string.Empty, depth1.Translation);

            var depth2 = SavedSentenceRequest.FromCard(
                StudyCard.CreateSentence(Line, Line.Text, 0, 1, LlmStatus.Success, info, string.Empty, revealDepth: 2),
                "Russian");
            Assert.Equal("notice the contrast", depth2.Notice);
            Assert.Equal("subject + be + adjective", depth2.Grammar);
            Assert.Equal("matter-of-fact", depth2.Tone);
            Assert.Equal(string.Empty, depth2.Translation);

            var depth3 = SavedSentenceRequest.FromCard(
                StudyCard.CreateSentence(Line, Line.Text, 0, 1, LlmStatus.Success, info, string.Empty, revealDepth: 3),
                "Russian");
            Assert.Equal("Здесь царит нищета.", depth3.Translation);

            var keyless = SavedSentenceRequest.FromCard(
                StudyCard.CreateSentence(Line, Line.Text, 0, 1, LlmStatus.NotConfigured, null, string.Empty, revealDepth: 3)
                    .WithTranslation(LlmStatus.Success, "Тут грязно.", string.Empty),
                "Russian");
            Assert.Equal("Тут грязно.", keyless.Translation);
            Assert.Equal(string.Empty, keyless.Gist);
            Assert.Equal(string.Empty, keyless.KeyChunk);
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
        public void A_stale_card_saved_message_is_ignored_by_the_reducer()
        {
            var card = new StudyCard(Line, "squalor", "squalor", "squalor", WordNetStatus.Found, Array.Empty<WordNetSense>(), LlmCard.NotConfigured());
            var state = new StudyState(true, Line, Array.Empty<DialogueLine>(), card, 5);

            var next = StudyReducer.Reduce(state, new StudyMsg.CardSaved(4, true, "old"));

            Assert.Same(state, next);
            var applied = StudyReducer.Reduce(state, new StudyMsg.CardSaved(5, true, "Saved ✓ 1 / 8 this session"));
            Assert.True(applied.Card!.Saved);
            Assert.Equal("Saved ✓ 1 / 8 this session", applied.Card.SaveNote);
        }
    }

    public class AnkiExporterTests
    {
        private static SavedSentence Sentence(
            string sentence = "The squalor here is unusual.",
            string entryKey = "12:34",
            string speaker = "Kim Kitsuragi",
            string keyChunk = "The squalor here",
            string gist = "This place is very poor.",
            string notice = "notice the contrast",
            string grammar = "subject + be + adjective",
            string tone = "matter-of-fact",
            string translation = "Здесь царит нищета.",
            string language = "Russian") =>
            new SavedSentence
            {
                Sentence = sentence,
                Line = "The squalor here is unusual. It is cold.",
                EntryKey = entryKey,
                Speaker = speaker,
                KeyChunk = keyChunk,
                Gist = gist,
                Chunks = new List<SavedChunk>
                {
                    new SavedChunk { Text = "The squalor here", Plain = "this place's extreme poverty" },
                    new SavedChunk { Text = "is unusual", Plain = "is not normal" },
                },
                Notice = notice,
                Grammar = grammar,
                Tone = tone,
                Translation = translation,
                Language = language,
            };

        private static SavedWord Word(
            string word = "squalor",
            string line = "The squalor here is unusual.",
            string entryKey = "12:34",
            string status = WordStore.StatusSaved,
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
            Assert.Contains("<div class=\"label\">Simpler version</div><div class=\"rephrase\">This place is very poor.</div>", back);
            Assert.Contains("<div class=\"label\">Translation · Russian</div><div class=\"translation\">Здесь царит нищета.</div>", back);
            Assert.True(back.IndexOf("нищета", StringComparison.Ordinal) < back.IndexOf("Simpler version", StringComparison.Ordinal));
            Assert.True(back.IndexOf("Simpler version", StringComparison.Ordinal) < back.IndexOf("Translation · Russian", StringComparison.Ordinal));
        }

        [Fact]
        public void Back_uses_the_wordnet_gloss_when_no_ai_meaning_was_saved()
        {
            var back = AnkiExporter.BuildBack(Word(meaning: string.Empty, rephrase: string.Empty, translation: string.Empty));

            Assert.Equal("<div class=\"meaning\">(noun) a state of extreme poverty</div>", back);
            Assert.DoesNotContain("Simpler version", back);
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
        public void Notes_cover_every_saved_row_deduped_on_word_and_line_with_one_cloze_each()
        {
            var rows = new[]
            {
                Word(),
                Word(word: "SQUALOR"), // same word + line: duplicate
                Word(word: "unusual", gloss: "(adj) not common", meaning: string.Empty, rephrase: string.Empty, translation: string.Empty),
                Word(word: "legacy_tray_word", entryKey: "12:35", line: "A tray word here.", status: "tray"),
                Word(word: "elsewhere", entryKey: "13:1", line: "Squalor elsewhere."),
            };

            var notes = AnkiExporter.BuildNotes(rows);

            Assert.Equal(4, notes.Count);
            Assert.Contains(notes, n => n.Word == "legacy_tray_word");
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
        public void Sentence_front_clozes_the_key_chunk_and_falls_back_to_the_whole_sentence()
        {
            var front = AnkiExporter.BuildSentenceFront(Sentence());

            Assert.Contains("<div class=\"speaker\">Kim Kitsuragi</div>", front);
            Assert.Contains("<div class=\"line\">{{c1::The squalor here}} is unusual.</div>", front);
            Assert.Equal(1, CountOf(front, "{{c1::"));

            var whole = AnkiExporter.BuildSentenceFront(Sentence(keyChunk: string.Empty, sentence: "Don't <stop> now."));
            Assert.Contains("<div class=\"line\">{{c1::Don&#x27;t &lt;stop&gt; now.}}</div>", whole);
            Assert.Equal(1, CountOf(whole, "{{c1::"));

            Assert.Contains("A&amp;B &lt;i&gt;</div>", AnkiExporter.BuildSentenceFront(Sentence(speaker: "A&B <i>")));
        }

        [Fact]
        public void Sentence_back_orders_gist_breakdown_notice_grammar_tone_and_translation()
        {
            var back = AnkiExporter.BuildSentenceBack(Sentence());

            Assert.StartsWith("<div class=\"label\">Gist</div><div class=\"gist\">This place is very poor.</div>", back);
            Assert.Contains("<div class=\"label\">Breakdown</div>", back);
            Assert.Contains("<div class=\"chunk\">“The squalor here” — this place&#x27;s extreme poverty</div>", back);
            Assert.Contains("<div class=\"label\">What to notice</div><div class=\"notice\">notice the contrast</div>", back);
            Assert.Contains("<div class=\"label\">Grammar</div><div class=\"grammar\">subject + be + adjective</div>", back);
            Assert.Contains("<div class=\"label\">Tone</div><div class=\"tone\">matter-of-fact</div>", back);
            Assert.Contains("<div class=\"label\">Translation · Russian</div><div class=\"translation\">Здесь царит нищета.</div>", back);
            Assert.True(back.IndexOf("Gist", StringComparison.Ordinal) < back.IndexOf("Breakdown", StringComparison.Ordinal));
            Assert.True(back.IndexOf("Breakdown", StringComparison.Ordinal) < back.IndexOf("What to notice", StringComparison.Ordinal));
            Assert.True(back.IndexOf("What to notice", StringComparison.Ordinal) < back.IndexOf("Grammar", StringComparison.Ordinal));
            Assert.True(back.IndexOf("Grammar", StringComparison.Ordinal) < back.IndexOf("Tone", StringComparison.Ordinal));
            Assert.True(back.IndexOf("Tone", StringComparison.Ordinal) < back.IndexOf("Translation · Russian", StringComparison.Ordinal));

            var empty = new SavedSentence { Sentence = "Nothing saved.", Speaker = "Kim" };
            Assert.Contains("No explanation was saved with this sentence.", AnkiExporter.BuildSentenceBack(empty));

            var escaped = AnkiExporter.BuildSentenceBack(Sentence(
                keyChunk: "<k>",
                gist: "<b>bold</b>\nsecond line",
                notice: string.Empty,
                grammar: string.Empty,
                tone: string.Empty,
                translation: "<x>",
                language: "Klingon <y>"));
            Assert.Contains("<div class=\"gist\">&lt;b&gt;bold&lt;/b&gt;<br>second line</div>", escaped);
            Assert.DoesNotContain("What to notice", escaped);
            Assert.Contains("<div class=\"label\">Translation · Klingon &lt;y&gt;</div>", escaped);
            Assert.Contains("<div class=\"translation\">&lt;x&gt;</div>", escaped);
        }

        [Fact]
        public void Sentence_notes_dedupe_on_line_and_sentence_with_sentence_model_and_key()
        {
            var rows = new[]
            {
                Sentence(),
                Sentence(sentence: "  THE SQUALOR HERE IS UNUSUAL. "), // duplicate
                Sentence(sentence: "It is cold.", keyChunk: "It is cold"),
                Sentence(sentence: "The squalor here is unusual.", entryKey: "12:35"),
            };

            var notes = AnkiExporter.BuildSentenceNotes(rows);

            Assert.Equal(3, notes.Count);
            Assert.All(notes, n => Assert.Equal(AnkiExporter.SentenceModelName, n.Model));
            Assert.All(notes, n => Assert.Equal(1, CountOf(n.Front, "{{c1::")));
            Assert.Equal("disco-study lang::russian", notes[0].Tags);
            Assert.Equal("12:34", notes[0].EntryKey);
            Assert.Equal("12:34\n" + WordStore.NormalizeWord("The squalor here is unusual."), notes[0].Key);
            Assert.Equal("It is cold", notes[1].Word);
            Assert.Equal("disco-study", AnkiExporter.BuildSentenceTags(Sentence(language: "  ")));
            Assert.Equal("disco-study lang::brazilian-portuguese", AnkiExporter.BuildSentenceTags(Sentence(language: "Brazilian Portuguese")));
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

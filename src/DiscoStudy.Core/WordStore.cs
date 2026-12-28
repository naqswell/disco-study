using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiscoStudy.Core
{
    /// <summary>One saved word or phrase together with the line it was mined from and the answers shown.</summary>
    public sealed class SavedWord
    {
        public int Id { get; set; }

        /// <summary>The tapped token or dragged phrase as it appears in the line.</summary>
        public string Word { get; set; } = string.Empty;

        /// <summary>Dictionary base form, when known.</summary>
        public string Lemma { get; set; } = string.Empty;

        /// <summary>The full dialogue line (or reply option) the word was tapped in.</summary>
        public string Line { get; set; } = string.Empty;

        public string Speaker { get; set; } = string.Empty;

        /// <summary>Stable line key, "conversationId:entryId".</summary>
        public string EntryKey { get; set; } = string.Empty;

        /// <summary>WordNet gloss(es) shown on the card at save time, "(pos) gloss" per line.</summary>
        public string Gloss { get; set; } = string.Empty;

        /// <summary>AI meaning in the target language, if it had been fetched before saving.</summary>
        public string Meaning { get; set; } = string.Empty;

        /// <summary>AI plain-English rephrase of the line, if fetched.</summary>
        public string Rephrase { get; set; } = string.Empty;

        /// <summary>Translation of the line in the target language, if fetched or requested.</summary>
        public string Translation { get; set; } = string.Empty;

        public string Language { get; set; } = string.Empty;

        /// <summary>UTC timestamp, ISO-8601 ("2026-12-28T10:15:00Z").</summary>
        public string SavedAtUtc { get; set; } = string.Empty;

        /// <summary>
        /// Free-form label kept for forward compatibility ("saved" for new rows; old files may say
        /// "learning"/"tray"). The mod does not manage learning and the exporter exports every row.
        /// </summary>
        public string Status { get; set; } = WordStore.StatusSaved;
    }

    /// <summary>Everything the view sends when the reader explicitly saves the open word/phrase card.</summary>
    public sealed class SavedWordRequest
    {
        public string Word { get; set; } = string.Empty;

        public string Lemma { get; set; } = string.Empty;

        public string Line { get; set; } = string.Empty;

        public string Speaker { get; set; } = string.Empty;

        public string EntryKey { get; set; } = string.Empty;

        public string Gloss { get; set; } = string.Empty;

        public string Meaning { get; set; } = string.Empty;

        public string Rephrase { get; set; } = string.Empty;

        public string Translation { get; set; } = string.Empty;

        public string Language { get; set; } = string.Empty;

        /// <summary>
        /// Snapshots whatever answers the card is showing right now: the WordNet gloss, and the AI
        /// meaning / rephrase / translation when the AI block has answered. A keyless translation
        /// requested with the chip is kept too when the AI did not provide one. Only what the
        /// reader actually revealed is included: rung 2 adds the plain-English rephrase, rung 3
        /// the meaning in the target language, rung 4 the translation.
        /// </summary>
        public static SavedWordRequest FromCard(StudyCard card, string language)
        {
            if (card == null)
            {
                throw new ArgumentNullException(nameof(card));
            }

            var meaning = string.Empty;
            var rephrase = string.Empty;
            var translation = string.Empty;
            var llm = card.Llm;
            var explanation = (llm.Status == LlmStatus.Success || llm.Status == LlmStatus.Cached) ? llm.Explanation : null;
            if (explanation != null)
            {
                if (card.RevealDepth >= 3)
                {
                    meaning = explanation.MeaningHere;
                }

                if (card.RevealDepth >= 2)
                {
                    rephrase = explanation.Rephrase;
                }

                if (card.RevealDepth >= card.FinalDepth)
                {
                    translation = explanation.Translation;
                }
            }

            if (translation.Length == 0 && card.TranslationStatus == LlmStatus.Success && card.TranslationRevealed)
            {
                translation = card.Translation;
            }

            return new SavedWordRequest
            {
                Word = card.Word,
                Lemma = card.Lemma,
                Line = card.Line.Text,
                Speaker = card.Line.Speaker,
                EntryKey = card.Line.Key,
                Gloss = StudyFormat.SavedGloss(card),
                Meaning = meaning ?? string.Empty,
                Rephrase = rephrase ?? string.Empty,
                Translation = translation ?? string.Empty,
                Language = language ?? string.Empty,
            };
        }
    }

    public enum SaveOutcome
    {
        /// <summary>A new row was added to the saved word list.</summary>
        Saved,

        /// <summary>This word in this line was already saved; nothing was added.</summary>
        Duplicate,
    }

    public sealed class SaveResult
    {
        public SaveResult(SaveOutcome outcome, SavedWord? word, int totalCount, string note)
        {
            Outcome = outcome;
            Word = word;
            TotalCount = totalCount;
            Note = note ?? string.Empty;
        }

        public SaveOutcome Outcome { get; }

        /// <summary>The new or existing row.</summary>
        public SavedWord? Word { get; }

        /// <summary>Number of saved words after this save attempt.</summary>
        public int TotalCount { get; }

        /// <summary>Short line shown on the card after the save attempt.</summary>
        public string Note { get; }

        public bool Added => Outcome == SaveOutcome.Saved;
    }

    /// <summary>
    /// The local saved-word list: words/phrases the reader explicitly added with Save, with their
    /// line context and the answers shown at save time. One small JSON file beside the caches. No
    /// native dependencies (works in the IL2CPP plugin on macOS and Windows alike), human-readable,
    /// and easy for the Anki exporter to read.
    ///
    /// The mod only mines cards: there are no session caps, trays or learning statuses here. How
    /// the words are learned is up to the reader (Anki deck options, scheduling, or whatever they
    /// like). Tapping a word never writes to this list; only an explicit Save does.
    /// </summary>
    public sealed class WordStore
    {
        public const string StatusSaved = "saved";

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
            // Keep quotes, apostrophes and Cyrillic readable in the local file instead of \uXXXX.
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        private readonly string _path;
        private readonly object _gate = new object();
        private readonly List<SavedWord> _words = new List<SavedWord>();
        private int _nextId = 1;
        private bool _unreadableOnDisk;

        public WordStore(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new ArgumentException("A file path is required.", nameof(path));
            }

            _path = path;
            Load();
        }

        public string FilePath => _path;

        /// <summary>Non-empty when the existing file could not be read (it was moved aside and the store starts empty).</summary>
        public string LoadError { get; private set; } = string.Empty;

        public int Count
        {
            get
            {
                lock (_gate)
                {
                    return _words.Count;
                }
            }
        }

        /// <summary>Snapshot of all saved rows, oldest first.</summary>
        public IReadOnlyList<SavedWord> Words
        {
            get
            {
                lock (_gate)
                {
                    return _words.ToArray();
                }
            }
        }

        /// <summary>True when this word (normalised, case-insensitive) was already saved from this line.</summary>
        public bool Contains(string entryKey, string word)
        {
            lock (_gate)
            {
                return FindLocked(entryKey, word) != null;
            }
        }

        /// <summary>
        /// Explicit save. Dedupes on line + word (so the same word tapped twice, or in the same line
        /// after reopening the panel, never creates a second row), persists immediately and has no
        /// per-session limit: every saved word is meant for the Anki export.
        /// </summary>
        public SaveResult Save(SavedWordRequest request)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            lock (_gate)
            {
                var word = (request.Word ?? string.Empty).Trim();
                if (word.Length == 0)
                {
                    throw new ArgumentException("A word is required.", nameof(request));
                }

                var entryKey = request.EntryKey ?? string.Empty;
                var existing = FindLocked(entryKey, word);
                if (existing != null)
                {
                    return new SaveResult(
                        SaveOutcome.Duplicate,
                        existing,
                        _words.Count,
                        "Already saved — not added again.");
                }

                var row = new SavedWord
                {
                    Id = _nextId,
                    Word = word,
                    Lemma = (request.Lemma ?? string.Empty).Trim(),
                    Line = request.Line ?? string.Empty,
                    Speaker = request.Speaker ?? string.Empty,
                    EntryKey = entryKey,
                    Gloss = (request.Gloss ?? string.Empty).Trim(),
                    Meaning = (request.Meaning ?? string.Empty).Trim(),
                    Rephrase = (request.Rephrase ?? string.Empty).Trim(),
                    Translation = (request.Translation ?? string.Empty).Trim(),
                    Language = (request.Language ?? string.Empty).Trim(),
                    SavedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    Status = StatusSaved,
                };
                _words.Add(row);
                _nextId++;
                try
                {
                    PersistLocked();
                }
                catch (Exception)
                {
                    // Roll back on any failure so memory always matches what is on disk.
                    _words.Remove(row);
                    _nextId--;
                    throw;
                }

                return new SaveResult(SaveOutcome.Saved, row, _words.Count, "Saved ✓");
            }
        }

        /// <summary>
        /// Fills in the AI answers of a word that was saved while the AI reply was still loading
        /// (or before it was fetched). Only non-empty fields are written; nothing changes when the
        /// row is unknown or already has those answers. Returns true when the row changed.
        /// </summary>
        public bool UpdateAnswers(string entryKey, string word, string? meaning, string? rephrase, string? translation)
        {
            lock (_gate)
            {
                var row = FindLocked(entryKey ?? string.Empty, word ?? string.Empty);
                if (row == null)
                {
                    return false;
                }

                var newMeaning = meaning ?? string.Empty;
                var newRephrase = rephrase ?? string.Empty;
                var newTranslation = translation ?? string.Empty;
                var oldMeaning = row.Meaning;
                var oldRephrase = row.Rephrase;
                var oldTranslation = row.Translation;
                var changed = false;
                if (newMeaning.Trim().Length > 0 && row.Meaning != newMeaning.Trim())
                {
                    row.Meaning = newMeaning.Trim();
                    changed = true;
                }

                if (newRephrase.Trim().Length > 0 && row.Rephrase != newRephrase.Trim())
                {
                    row.Rephrase = newRephrase.Trim();
                    changed = true;
                }

                if (newTranslation.Trim().Length > 0 && row.Translation != newTranslation.Trim())
                {
                    row.Translation = newTranslation.Trim();
                    changed = true;
                }

                if (!changed)
                {
                    return false;
                }

                try
                {
                    PersistLocked();
                }
                catch (Exception)
                {
                    row.Meaning = oldMeaning;
                    row.Rephrase = oldRephrase;
                    row.Translation = oldTranslation;
                    throw;
                }

                return true;
            }
        }

        private SavedWord? FindLocked(string entryKey, string word)
        {
            var key = NormalizeWord(word);
            var entry = entryKey ?? string.Empty;
            for (var i = 0; i < _words.Count; i++)
            {
                var row = _words[i];
                if (row.EntryKey == entry && NormalizeWord(row.Word) == key)
                {
                    return row;
                }
            }

            return null;
        }

        /// <summary>
        /// Dedupe key for a word: trimmed, simple (length-preserving) lowercase per char - the same
        /// rule as tools/anki/export_anki.py (a dotless/dotted I stays as it is instead of expanding).
        /// </summary>
        public static string NormalizeWord(string? word)
        {
            var trimmed = (word ?? string.Empty).Trim();
            var builder = new StringBuilder(trimmed.Length);
            foreach (var c in trimmed)
            {
                builder.Append(char.ToLowerInvariant(c));
            }

            return builder.ToString();
        }

        private sealed class WordFile
        {
            public int Version { get; set; } = 1;

            public List<SavedWord> Words { get; set; } = new List<SavedWord>();
        }

        private void Load()
        {
            if (!File.Exists(_path))
            {
                return;
            }

            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(text))
                {
                    return;
                }

                var file = JsonSerializer.Deserialize<WordFile>(text, JsonOptions);
                if (file?.Words == null)
                {
                    return;
                }

                foreach (var row in file.Words)
                {
                    if (row == null || string.IsNullOrWhiteSpace(row.Word))
                    {
                        continue;
                    }

                    row.Word = row.Word.Trim();
                    if (string.IsNullOrWhiteSpace(row.Status))
                    {
                        row.Status = StatusSaved;
                    }
                    else
                    {
                        row.Status = row.Status.Trim();
                    }

                    if (row.Id <= 0 || _words.Any(w => w.Id == row.Id))
                    {
                        row.Id = _nextId;
                    }

                    _words.Add(row);
                    if (row.Id >= _nextId)
                    {
                        _nextId = row.Id + 1;
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is JsonException || e is UnauthorizedAccessException || e is NotSupportedException)
            {
                // Keep the unreadable file for inspection instead of overwriting it on the next save.
                LoadError = e.Message;
                _words.Clear();
                _nextId = 1;
                try
                {
                    File.Move(_path, UniqueBackupPath("corrupt"));
                }
                catch (Exception)
                {
                    // Could not move it aside: PersistLocked backs the old bytes up before saving.
                    _unreadableOnDisk = true;
                }
            }
        }

        private string UniqueBackupPath(string marker)
        {
            var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);
            return _path + "." + marker + "-" + stamp + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
        }

        private void PersistLocked()
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            if (_unreadableOnDisk && File.Exists(_path))
            {
                // The old file could not be moved aside on load; copy its bytes to a backup first.
                // If even that fails the exception aborts the save and the old file is untouched.
                File.Copy(_path, UniqueBackupPath("corrupt"), overwrite: false);
                _unreadableOnDisk = false;
            }

            var payload = JsonSerializer.Serialize(new WordFile { Version = 1, Words = _words }, JsonOptions);
            var temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, payload, new UTF8Encoding(false));
                if (File.Exists(_path))
                {
                    try
                    {
                        File.Replace(temp, _path, null);
                    }
                    catch (Exception e) when (e is IOException || e is PlatformNotSupportedException || e is UnauthorizedAccessException)
                    {
                        File.Delete(_path);
                        File.Move(temp, _path);
                    }
                }
                else
                {
                    File.Move(temp, _path);
                }
            }
            finally
            {
                if (File.Exists(temp))
                {
                    try
                    {
                        File.Delete(temp);
                    }
                    catch (Exception)
                    {
                        // best effort cleanup of the unique temp file
                    }
                }
            }
        }
    }
}

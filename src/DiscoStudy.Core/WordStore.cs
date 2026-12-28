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

        /// <summary>"learning" (in the deck) or "tray" (saved after the soft cap; kept only at recap).</summary>
        public string Status { get; set; } = WordStore.StatusLearning;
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
        /// requested with the chip is kept too when the AI did not provide one.
        /// </summary>
        public static SavedWordRequest FromCard(StudyCard card, string language)
        {
            if (card == null)
            {
                throw new ArgumentNullException(nameof(card));
            }

            // Only what the reader actually revealed is saved: rung 2 adds the plain-English
            // rephrase, rung 3 the meaning in the target language, rung 4 the translation. An
            // attached but hidden cached answer never ends up on the Anki back by accident.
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
        /// <summary>Saved into the deck (within the soft cap).</summary>
        Saved,

        /// <summary>Past the soft cap: saved to the recap tray, not in the deck yet.</summary>
        SavedToTray,

        /// <summary>This word in this line was already saved; nothing was added.</summary>
        Duplicate,

        /// <summary>The hard session cap is reached; nothing was added.</summary>
        SessionFull,
    }

    public sealed class SaveResult
    {
        public SaveResult(SaveOutcome outcome, SavedWord? word, int sessionDeckCount, int sessionTrayCount, string note)
        {
            Outcome = outcome;
            Word = word;
            SessionDeckCount = sessionDeckCount;
            SessionTrayCount = sessionTrayCount;
            Note = note ?? string.Empty;
        }

        public SaveOutcome Outcome { get; }

        /// <summary>The new or existing row; null when the session cap refused the save.</summary>
        public SavedWord? Word { get; }

        public int SessionDeckCount { get; }

        public int SessionTrayCount { get; }

        public int SessionTotalCount => SessionDeckCount + SessionTrayCount;

        /// <summary>Short line shown on the card after the save attempt.</summary>
        public string Note { get; }

        public bool Added => Outcome == SaveOutcome.Saved || Outcome == SaveOutcome.SavedToTray;
    }

    /// <summary>
    /// The local word list: saved words with their line context and the answers shown at save time.
    /// One small JSON file beside the caches. No native dependencies (works in the IL2CPP plugin on
    /// macOS and Windows alike), human-readable, and easy for the Python Anki exporter to read.
    ///
    /// A "session" is a block of play: a gap of <see cref="SessionGap"/> without a save starts a
    /// new one. The first <see cref="SoftCap"/> saves of a session go to the deck ("learning");
    /// the next ones up to <see cref="HardCap"/> go to the recap tray ("tray"); after that saves
    /// are refused for the rest of the session. Tapping a word never writes here.
    /// </summary>
    public sealed class WordStore
    {
        public const int SoftCap = 8;
        public const int HardCap = 12;
        public const string StatusLearning = "learning";
        public const string StatusTray = "tray";

        private static readonly TimeSpan SessionGap = TimeSpan.FromMinutes(20);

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
        private readonly Func<DateTime> _utcNow;
        private readonly object _gate = new object();
        private readonly List<SavedWord> _words = new List<SavedWord>();
        private int _nextId = 1;
        private DateTime? _lastSaveUtc;
        private int _sessionDeck;
        private int _sessionTray;
        private bool _unreadableOnDisk;

        public WordStore(string path, Func<DateTime>? utcNow = null)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new ArgumentException("A file path is required.", nameof(path));
            }

            _path = path;
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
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

        /// <summary>Rows saved into the deck ("learning") so far.</summary>
        public int DeckCount
        {
            get
            {
                lock (_gate)
                {
                    return _words.Count(w => w.Status == StatusLearning);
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
        /// after reopening the panel, never creates a second row), applies the session caps and
        /// persists immediately.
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
                        _sessionDeck,
                        _sessionTray,
                        "Already saved — not added again.");
                }

                var now = _utcNow().ToUniversalTime();
                var previousLast = _lastSaveUtc;
                var previousDeck = _sessionDeck;
                var previousTray = _sessionTray;
                BeginSessionIfIdle(now);

                string status;
                if (_sessionDeck < SoftCap)
                {
                    status = StatusLearning;
                    _sessionDeck++;
                }
                else if (_sessionDeck + _sessionTray < HardCap)
                {
                    status = StatusTray;
                    _sessionTray++;
                }
                else
                {
                    _sessionDeck = previousDeck;
                    _sessionTray = previousTray;
                    return new SaveResult(
                        SaveOutcome.SessionFull,
                        null,
                        _sessionDeck,
                        _sessionTray,
                        "Session limit reached (" + HardCap + " saved). Review the recap before saving more.");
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
                    SavedAtUtc = now.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    Status = status,
                };
                _words.Add(row);
                _nextId++;
                _lastSaveUtc = now;
                try
                {
                    PersistLocked();
                }
                catch (Exception)
                {
                    // Roll back on any failure so memory always matches what is on disk.
                    _words.Remove(row);
                    _nextId--;
                    _lastSaveUtc = previousLast;
                    _sessionDeck = previousDeck;
                    _sessionTray = previousTray;
                    throw;
                }

                if (status == StatusLearning)
                {
                    return new SaveResult(
                        SaveOutcome.Saved,
                        row,
                        _sessionDeck,
                        _sessionTray,
                        "Saved ✓ " + _sessionDeck + " / " + SoftCap + " this session");
                }

                return new SaveResult(
                    SaveOutcome.SavedToTray,
                    row,
                    _sessionDeck,
                    _sessionTray,
                    "Saved to the recap tray (" + (_sessionDeck + _sessionTray) + " / " + HardCap + " this session). " +
                    "Tray words count only if you keep them at the recap.");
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

        private void BeginSessionIfIdle(DateTime now)
        {
            if (_lastSaveUtc == null || now - _lastSaveUtc.Value > SessionGap || now < _lastSaveUtc.Value)
            {
                _sessionDeck = 0;
                _sessionTray = 0;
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
                    // Only a missing status defaults to the deck; unknown values (e.g. a future
                    // "known"/"dropped") are kept verbatim and never exported by AnkiExporter.
                    row.Status = string.IsNullOrWhiteSpace(row.Status) ? StatusLearning : row.Status.Trim();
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

                RestoreSessionLocked();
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

        /// <summary>
        /// A game restart inside the same 20-minute window continues the current session: restores
        /// the last-save time and the deck / tray counts of the trailing block of saves that are no
        /// more than <see cref="SessionGap"/> apart.
        /// </summary>
        private void RestoreSessionLocked()
        {
            var now = _utcNow().ToUniversalTime();
            DateTime? newest = null;
            var deck = 0;
            var tray = 0;
            for (var i = _words.Count - 1; i >= 0; i--)
            {
                if (!DateTime.TryParse(
                        _words[i].SavedAtUtc,
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                        out var savedUtc))
                {
                    break;
                }

                if (newest != null && newest.Value - savedUtc > SessionGap)
                {
                    break;
                }

                newest = savedUtc;
                if (_words[i].Status == StatusTray)
                {
                    tray++;
                }
                else if (_words[i].Status == StatusLearning)
                {
                    deck++;
                }
            }

            if (newest != null && now - newest.Value <= SessionGap)
            {
                _lastSaveUtc = newest;
                _sessionDeck = deck;
                _sessionTray = tray;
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

using System;
using System.Collections.Generic;
using System.Text;

namespace DiscoStudy.Core
{
    /// <summary>One Anki note: a sentence with the saved word clozed on the front and the answers on the back.</summary>
    public sealed class AnkiNote
    {
        public AnkiNote(string front, string back, string tags, string word, string entryKey)
        {
            Front = front ?? string.Empty;
            Back = back ?? string.Empty;
            Tags = tags ?? string.Empty;
            Word = word ?? string.Empty;
            EntryKey = entryKey ?? string.Empty;
        }

        /// <summary>HTML: speaker + the line with one {{c1::…}} cloze (the "Text" field).</summary>
        public string Front { get; }

        /// <summary>HTML: meaning (target language or WordNet gloss), plain-English rephrase, translation.</summary>
        public string Back { get; }

        public string Tags { get; }

        public string Word { get; }

        public string EntryKey { get; }
    }

    /// <summary>
    /// Turns saved words into Anki sentence-cloze notes. Rules shared with tools/anki/export_anki.py
    /// (keep the two in sync): one note per deck word ("learning" only, tray rows excluded), one
    /// cloze per note, no duplicates for word + line, original line kept verbatim except for the cloze.
    /// </summary>
    public static class AnkiExporter
    {
        public const string DeckName = "Disco Study";
        public const string ModelName = "DiscoStudy Sentence Cloze";
        public const string BaseTag = "disco-study";

        /// <summary>Builds one note per deck word (tray rows are left for the recap), deduped on line + word.</summary>
        public static IReadOnlyList<AnkiNote> BuildNotes(IEnumerable<SavedWord> words)
        {
            var notes = new List<AnkiNote>();
            if (words == null)
            {
                return notes;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var word in words)
            {
                if (word == null || word.Status != WordStore.StatusLearning || string.IsNullOrWhiteSpace(word.Word) || string.IsNullOrWhiteSpace(word.Line))
                {
                    continue;
                }

                var dedupeKey = (word.EntryKey ?? string.Empty) + "\n" + WordStore.NormalizeWord(word.Word);
                if (!seen.Add(dedupeKey))
                {
                    continue;
                }

                notes.Add(new AnkiNote(
                    BuildFront(word),
                    BuildBack(word),
                    BuildTags(word),
                    word.Word,
                    word.EntryKey ?? string.Empty));
            }

            return notes;
        }

        /// <summary>Speaker line above the original line with exactly one cloze around the saved word.</summary>
        public static string BuildFront(SavedWord word)
        {
            var builder = new StringBuilder();
            var speaker = (word.Speaker ?? string.Empty).Trim();
            if (speaker.Length > 0)
            {
                builder.Append("<div class=\"speaker\">").Append(Escape(speaker)).Append("</div>");
            }

            builder.Append("<div class=\"line\">").Append(ClozeSentence(word.Line ?? string.Empty, word.Word ?? string.Empty)).Append("</div>");
            return builder.ToString();
        }

        /// <summary>
        /// The line as HTML with the saved word wrapped in {{c1::…}}: first whole-word match,
        /// case-insensitive. Everything else is HTML-escaped. If the word is not found verbatim in
        /// the line (e.g. a hand-edited file), the cloze is appended so the note still has one.
        /// </summary>
        public static string ClozeSentence(string line, string word)
        {
            line = line ?? string.Empty;
            word = (word ?? string.Empty).Trim();
            if (word.Length == 0)
            {
                return Escape(line);
            }

            var index = FindOccurrence(line, word);
            if (index < 0)
            {
                return Escape(line) + " — {{c1::" + Escape(word) + "}}";
            }

            return Escape(line.Substring(0, index)) +
                   "{{c1::" + Escape(line.Substring(index, word.Length)) + "}}" +
                   Escape(line.Substring(index + word.Length));
        }

        /// <summary>Back of the card: meaning in the target language (else the WordNet gloss), rephrase, translation.</summary>
        public static string BuildBack(SavedWord word)
        {
            var builder = new StringBuilder();
            var meaning = (word.Meaning ?? string.Empty).Trim();
            var gloss = (word.Gloss ?? string.Empty).Trim();
            var rephrase = (word.Rephrase ?? string.Empty).Trim();
            var translation = (word.Translation ?? string.Empty).Trim();

            var primary = meaning.Length > 0 ? meaning : gloss;
            if (primary.Length > 0)
            {
                builder.Append("<div class=\"meaning\">").Append(Multiline(primary)).Append("</div>");
            }

            if (rephrase.Length > 0)
            {
                builder.Append("<div class=\"label\">Plain English</div>");
                builder.Append("<div class=\"rephrase\">").Append(Multiline(rephrase)).Append("</div>");
            }

            if (translation.Length > 0)
            {
                var language = (word.Language ?? string.Empty).Trim();
                var label = language.Length > 0 ? "Translation · " + language : "Translation";
                builder.Append("<div class=\"label\">").Append(Escape(label)).Append("</div>");
                builder.Append("<div class=\"translation\">").Append(Multiline(translation)).Append("</div>");
            }

            if (builder.Length == 0)
            {
                builder.Append("<div class=\"muted\">No meaning was saved with this word.</div>");
            }

            return builder.ToString();
        }

        public static string BuildTags(SavedWord word)
        {
            var tags = new List<string> { BaseTag };
            var language = Slug(word.Language);
            if (language.Length > 0)
            {
                tags.Add("lang::" + language);
            }

            return string.Join(" ", tags);
        }

        private static int FindOccurrence(string line, string word)
        {
            var start = 0;
            while (start <= line.Length - word.Length)
            {
                var index = line.IndexOf(word, start, StringComparison.OrdinalIgnoreCase);
                if (index < 0)
                {
                    return -1;
                }

                var beforeOk = index == 0 || !IsWordChar(line[index - 1]) || !IsWordChar(word[0]);
                var afterIndex = index + word.Length;
                var afterOk = afterIndex >= line.Length || !IsWordChar(line[afterIndex]) || !IsWordChar(word[word.Length - 1]);
                if (beforeOk && afterOk)
                {
                    return index;
                }

                start = index + 1;
            }

            return -1;
        }

        private static bool IsWordChar(char c) => char.IsLetterOrDigit(c);

        /// <summary>Escapes only the HTML-significant characters (keeps non-ASCII text and "·" readable).</summary>
        private static string Escape(string text)
        {
            var value = text ?? string.Empty;
            var builder = new StringBuilder(value.Length + 16);
            foreach (var c in value)
            {
                switch (c)
                {
                    case '&':
                        builder.Append("&amp;");
                        break;
                    case '<':
                        builder.Append("&lt;");
                        break;
                    case '>':
                        builder.Append("&gt;");
                        break;
                    case '"':
                        builder.Append("&quot;");
                        break;
                    case '\'':
                        builder.Append("&#x27;");
                        break;
                    default:
                        builder.Append(c);
                        break;
                }
            }

            return builder.ToString();
        }

        private static string Multiline(string text) => Escape(text).Replace("\r\n", "\n").Replace("\n", "<br>");

        private static string Slug(string? text)
        {
            var value = (text ?? string.Empty).Trim().ToLowerInvariant();
            var builder = new StringBuilder(value.Length);
            foreach (var c in value)
            {
                if (char.IsLetterOrDigit(c))
                {
                    builder.Append(c);
                }
                else if (c == ' ' || c == '-' || c == '_')
                {
                    if (builder.Length > 0 && builder[builder.Length - 1] != '-')
                    {
                        builder.Append('-');
                    }
                }
            }

            return builder.ToString().Trim('-');
        }
    }
}

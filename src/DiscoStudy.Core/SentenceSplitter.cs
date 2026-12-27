using System;
using System.Collections.Generic;

namespace DiscoStudy.Core
{
    /// <summary>Splits a dialogue line into sentences for the sentence card (S key).</summary>
    public static class SentenceSplitter
    {
        public static IReadOnlyList<string> Split(string? text)
        {
            var sentences = new List<string>();
            if (string.IsNullOrWhiteSpace(text))
            {
                return sentences;
            }

            var line = text!.Trim();
            var start = 0;
            var i = 0;
            while (i < line.Length)
            {
                var c = line[i];
                if (c != '.' && c != '!' && c != '?' && c != '\u2026')
                {
                    i++;
                    continue;
                }

                // A single period after an abbreviation ("Mr.", "Dr.", "p.m.", an initial) or
                // inside a decimal number ("3.5") is not a sentence boundary.
                if (c == '.' && ((i + 1 < line.Length && char.IsDigit(line[i + 1])) || IsAbbreviation(line, i)))
                {
                    i++;
                    continue;
                }

                // Consume the terminator run and any closing quotes/brackets after it.
                var j = i;
                while (j < line.Length && (line[j] == '.' || line[j] == '!' || line[j] == '?' || line[j] == '\u2026'))
                {
                    j++;
                }

                while (j < line.Length && (line[j] == '"' || line[j] == '\'' || line[j] == '\u201d' || line[j] == '\u2019' || line[j] == ')' || line[j] == ']'))
                {
                    j++;
                }

                // A boundary only if the sentence ends here or the next non-space character
                // starts a new sentence (uppercase letter, opening quote or bracket).
                var k = j;
                while (k < line.Length && char.IsWhiteSpace(line[k]))
                {
                    k++;
                }

                var isBoundary = k >= line.Length;
                if (!isBoundary && IsSentenceStart(line[k]))
                {
                    isBoundary = true;
                }

                if (isBoundary)
                {
                    AddSentence(sentences, line.Substring(start, j - start));
                    start = k;
                    i = k;
                }
                else
                {
                    i = j;
                }
            }

            if (start < line.Length)
            {
                AddSentence(sentences, line.Substring(start));
            }

            if (sentences.Count == 0)
            {
                sentences.Add(line);
            }

            return sentences;
        }

        public static int CountWords(string? text)
        {
            var count = 0;
            foreach (var _ in DialogueTokenizer.Words(text))
            {
                count++;
            }

            return count;
        }

        /// <summary>
        /// A dragged range counts as a sentence when it is long (7+ words) or ends like a sentence.
        /// Shorter ranges are phrase cards.
        /// </summary>
        public static bool IsSentenceLike(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            if (CountWords(text) >= 7)
            {
                return true;
            }

            var trimmed = text!.Trim();
            var last = trimmed.Length > 0 ? trimmed[trimmed.Length - 1] : ' ';
            return last == '?' || last == '!' || last == '.' || last == '"' || last == '\u201d';
        }

        private static readonly HashSet<string> Abbreviations = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "mr", "mrs", "ms", "dr", "st", "prof", "jr", "sr", "vs", "etc", "eg", "ie", "mt", "ft",
            "ave", "blvd", "rd", "inc", "ltd", "co", "gov", "gen", "col", "capt", "lt", "sgt", "rev",
            "hon", "pres", "approx", "dept", "est", "fig", "misc", "vol", "no", "jan", "feb", "mar",
            "apr", "jun", "jul", "aug", "sep", "sept", "oct", "nov", "dec",
        };

        /// <summary>True when the period at <paramref name="dot"/> ends an abbreviation or an initial.</summary>
        private static bool IsAbbreviation(string line, int dot)
        {
            var k = dot - 1;
            while (k >= 0 && (char.IsLetter(line[k]) || line[k] == '\'' || line[k] == '\u2019'))
            {
                k--;
            }

            var length = dot - k - 1;
            if (length <= 0)
            {
                return false;
            }

            var word = line.Substring(k + 1, length);
            return word.Length == 1 || Abbreviations.Contains(word);
        }

        private static bool IsSentenceStart(char c)
        {
            return char.IsUpper(c) || c == '"' || c == '\'' || c == '\u201c' || c == '\u2018' || c == '(' || c == '[' || char.IsDigit(c);
        }

        private static void AddSentence(List<string> sentences, string value)
        {
            var trimmed = value.Trim();
            if (trimmed.Length > 0)
            {
                sentences.Add(trimmed);
            }
        }
    }
}

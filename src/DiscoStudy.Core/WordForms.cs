using System;
using System.Collections.Generic;
using System.Text;

namespace DiscoStudy.Core
{
    /// <summary>
    /// Guesses which base forms a raw English word token may have, so "stopped", "hoping",
    /// "studies" or "Kim's" can find their WordNet entries without a full lemmatizer.
    /// Irregular forms come from the WordNet exception lists in the dictionary.
    /// </summary>
    public static class WordForms
    {
        private static bool IsVowel(char c) => c == 'a' || c == 'e' || c == 'i' || c == 'o' || c == 'u';

        public static string Normalize(string? word)
        {
            if (string.IsNullOrEmpty(word))
            {
                return string.Empty;
            }

            var start = 0;
            var end = word!.Length - 1;
            while (start <= end && !char.IsLetterOrDigit(word[start]))
            {
                start++;
            }

            while (end >= start && !char.IsLetterOrDigit(word[end]))
            {
                end--;
            }

            if (start > end)
            {
                return string.Empty;
            }

            // The pack builder applies the same fold: NFC, lowercase, drop the combining dot left
            // by Turkish İ, and fold Greek final sigma (ς) to σ so case variants match.
            return word.Substring(start, end - start + 1)
                .Normalize(NormalizationForm.FormC)
                .ToLowerInvariant()
                .Replace('\u0130', 'i') // ToLowerInvariant leaves Turkish İ unchanged
                .Replace("\u0307", string.Empty)
                .Replace('\u03c2', '\u03c3')
                .Replace('\u2019', '\'')
                .Replace('\u2018', '\'');
        }

        public static IReadOnlyList<string> Candidates(string? rawWord)
        {
            var word = Normalize(rawWord);
            var result = new List<string>();
            if (word.Length == 0)
            {
                return result;
            }

            void Add(string value)
            {
                if (value.Length > 0 && !result.Contains(value))
                {
                    result.Add(value);
                }
            }

            Add(word);

            // Hyphenated tokens: also try the pieces joined by a space (WordNet stores some that way).
            if (word.IndexOf('-') > 0)
            {
                Add(word.Replace('-', ' '));
            }

            // A few frequent irregular -s/-es forms whose regular stem collides with a real word
            // (does -> doe, goes -> goe): resolve them before the morphology guesses.
            if (word == "does")
            {
                Add("do");
            }
            else if (word == "goes")
            {
                Add("go");
            }

            // Possessive: detective's -> detective.
            var stem = word;
            if (word.EndsWith("'s", StringComparison.Ordinal) && word.Length > 3)
            {
                stem = word.Substring(0, word.Length - 2);
                Add(stem);
            }

            if (stem.IndexOf('\'') >= 0)
            {
                return result;
            }

            // Plural / third person singular.
            if (stem.EndsWith("ies", StringComparison.Ordinal) && stem.Length > 3)
            {
                Add(stem.Substring(0, stem.Length - 3) + "y");
            }

            if (stem.EndsWith("ves", StringComparison.Ordinal) && stem.Length > 3)
            {
                Add(stem.Substring(0, stem.Length - 3) + "f");
                Add(stem.Substring(0, stem.Length - 3) + "fe");
            }

            // Plain -s comes before -es: notes -> note (not "not"), uses -> use (not "us"),
            // cares -> care (not "car"), sites -> site (not "sit").
            if (stem.EndsWith("s", StringComparison.Ordinal) && !stem.EndsWith("ss", StringComparison.Ordinal) && stem.Length > 2)
            {
                Add(stem.Substring(0, stem.Length - 1));
            }

            if (stem.EndsWith("es", StringComparison.Ordinal) && stem.Length > 2)
            {
                Add(stem.Substring(0, stem.Length - 2));
            }

            // Past tense / -ed.
            if (stem.EndsWith("ied", StringComparison.Ordinal) && stem.Length > 3)
            {
                Add(stem.Substring(0, stem.Length - 3) + "y");
            }

            if (stem.EndsWith("ed", StringComparison.Ordinal) && stem.Length > 3)
            {
                var baseForm = stem.Substring(0, stem.Length - 2);
                Add(baseForm + "e");
                Add(baseForm);
                AddUndoubled(Add, baseForm);
            }

            // Progressive / -ing.
            if (stem.EndsWith("ing", StringComparison.Ordinal) && stem.Length > 4)
            {
                var baseForm = stem.Substring(0, stem.Length - 3);
                Add(baseForm + "e");
                Add(baseForm);
                AddUndoubled(Add, baseForm);
            }

            // Comparative / superlative and derivations.
            // happier -> happy, easiest -> easy (the -ier/-iest forms come before the generic -er/-est).
            if (stem.EndsWith("iest", StringComparison.Ordinal) && stem.Length > 5)
            {
                Add(stem.Substring(0, stem.Length - 4) + "y");
            }

            if (stem.EndsWith("ier", StringComparison.Ordinal) && stem.Length > 4)
            {
                Add(stem.Substring(0, stem.Length - 3) + "y");
            }

            if (stem.EndsWith("est", StringComparison.Ordinal) && stem.Length > 4)
            {
                var baseForm = stem.Substring(0, stem.Length - 3);
                Add(baseForm + "e");
                Add(baseForm);
                AddUndoubled(Add, baseForm);
            }

            if (stem.EndsWith("er", StringComparison.Ordinal) && stem.Length > 3)
            {
                var baseForm = stem.Substring(0, stem.Length - 2);
                Add(baseForm + "e");
                Add(baseForm);
                AddUndoubled(Add, baseForm);
            }

            if (stem.EndsWith("ily", StringComparison.Ordinal) && stem.Length > 4)
            {
                Add(stem.Substring(0, stem.Length - 3) + "y");
            }

            if (stem.EndsWith("ly", StringComparison.Ordinal) && stem.Length > 3)
            {
                Add(stem.Substring(0, stem.Length - 2));
            }

            return result;
        }

        private static void AddUndoubled(Action<string> add, string baseForm)
        {
            // stopped -> stop, running -> run, bigger -> big.
            if (baseForm.Length >= 2)
            {
                var last = baseForm[baseForm.Length - 1];
                var before = baseForm[baseForm.Length - 2];
                if (last == before && !IsVowel(last))
                {
                    add(baseForm.Substring(0, baseForm.Length - 1));
                }
            }
        }
    }
}

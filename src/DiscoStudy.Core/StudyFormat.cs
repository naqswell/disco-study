using System;
using System.Collections.Generic;

namespace DiscoStudy.Core
{
    /// <summary>Card text helpers shared by the saved-row snapshot and the panel.</summary>
    public static class StudyFormat
    {
        public const int MaxSensesShown = 3;

        /// <summary>Keep each sense short enough for the card's WordNet box (cut at a word boundary).</summary>
        public const int MaxGlossChars = 110;

        public const string WordNetUnavailableMessage =
            "WordNet data is not loaded. Put wordnet-en.tsv into BepInEx/plugins/DiscoStudy/data/.";

        public const string WordNetLanguageMessage =
            "The WordNet dictionary is available only when learning English.";

        public static string CardWord(StudyCard card)
        {
            return card.Lemma.Length > 0 && card.Lemma != card.NormalizedWord
                ? card.Word + "  →  " + card.Lemma
                : card.Word;
        }

        /// <summary>
        /// The WordNet glosses shown on the card, as saved with a word and shown on the Anki back:
        /// "(pos) gloss" per line, up to <see cref="MaxSensesShown"/> senses. Empty when there is none.
        /// </summary>
        public static string SavedGloss(StudyCard card)
        {
            if (card == null || card.Senses.Count == 0)
            {
                return string.Empty;
            }

            var parts = new List<string>();
            for (var i = 0; i < card.Senses.Count && i < MaxSensesShown; i++)
            {
                var sense = card.Senses[i];
                parts.Add("(" + sense.PartOfSpeech + ") " + sense.Gloss);
            }

            return string.Join("\n", parts);
        }

        public static string Clip(string? value, int max)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            return value!.Length <= max ? value : value.Substring(0, max) + "…";
        }

        /// <summary>
        /// Clips to <paramref name="max"/> characters at the last word boundary before the limit
        /// (never mid-word when there is any word break, even a short prefix) and appends an
        /// ellipsis. Only a single word longer than <paramref name="max"/> is cut at the limit.
        /// </summary>
        public static string ClipWords(string? value, int max)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            if (value!.Length <= max)
            {
                return value;
            }

            var cut = value.Substring(0, Math.Max(1, max));
            var lastBreak = cut.LastIndexOfAny(new[] { ' ', '\n', '\r', '\t' });
            if (lastBreak > 0)
            {
                cut = cut.Substring(0, lastBreak);
            }

            return cut.TrimEnd(' ', '\n', '\r', '\t', ',', ';', ':', '-', '.') + "…";
        }
    }
}

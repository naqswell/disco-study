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
            "No free dictionary is available. Add wordnet-en.tsv in BepInEx/plugins/DiscoStudy/data/ or a language pack in data/language-packs/, or use Translate.";

        public const string WordNetLanguageMessage =
            "No dictionary pack is installed for this language pair. Add a Wiktionary pack in BepInEx/plugins/DiscoStudy/data/language-packs/, or use Translate.";

        /// <summary>Maximum translations shown per sense on the card / saved back.</summary>
        public const int MaxTranslationsShown = 4;

        public static string CardWord(StudyCard card)
        {
            return card.Lemma.Length > 0 && card.Lemma != card.NormalizedWord
                ? card.Word + "  →  " + card.Lemma
                : card.Word;
        }

        /// <summary>
        /// One sense as text: "(pos) gloss" plus target-language translations when the sense has
        /// them (language packs and the free web dictionary). Empty-string glosses fall back to
        /// the translations.
        /// </summary>
        public static string SenseLine(WordNetSense sense, int maxTranslations = MaxTranslationsShown)
        {
            if (sense == null)
            {
                return string.Empty;
            }

            var translations = TranslationsText(sense.Translations, maxTranslations);
            string body;
            if (sense.Gloss.Length > 0)
            {
                body = translations.Length > 0 ? sense.Gloss + " — " + translations : sense.Gloss;
            }
            else
            {
                body = translations;
            }

            return "(" + sense.PartOfSpeech + ") " + body;
        }

        public static string TranslationsText(IReadOnlyList<string>? translations, int max = MaxTranslationsShown)
        {
            if (translations == null || translations.Count == 0)
            {
                return string.Empty;
            }

            var shown = new List<string>();
            for (var i = 0; i < translations.Count && shown.Count < max; i++)
            {
                var value = (translations[i] ?? string.Empty).Trim();
                if (value.Length > 0 && !shown.Contains(value))
                {
                    shown.Add(value);
                }
            }

            return string.Join(", ", shown);
        }

        /// <summary>
        /// The dictionary senses shown on the card, as saved with a word and shown on the Anki back:
        /// "(pos) gloss [— translations]" per line, up to <see cref="MaxSensesShown"/> senses.
        /// Empty when there is none.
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
                parts.Add(SenseLine(card.Senses[i]));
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

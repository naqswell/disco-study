using System;
using System.Collections.Generic;

namespace DiscoStudy.Core
{
    /// <summary>Turns study state into the strings shown on the panel: title, card, WordNet, LLM and status.</summary>
    public static class StudyFormat
    {
        public const int MaxSensesShown = 3;

        /// <summary>Keep each sense short enough for the card's WordNet box (cut at a word boundary).</summary>
        public const int MaxGlossChars = 110;

        public const int MaxSynonymsShown = 3;

        public const string WordNetUnavailableMessage =
            "WordNet data is not loaded. Put wordnet-en.tsv into BepInEx/plugins/DiscoStudy/data/.";

        public const string WordNetLanguageMessage =
            "The WordNet dictionary is available only when learning English.";

        public static string Title(StudyState state)
        {
            return state.Line != null && !string.IsNullOrEmpty(state.Line.Speaker)
                ? "Disco Study · " + state.Line.Speaker
                : "Disco Study";
        }

        public static string CardWord(StudyCard card)
        {
            return card.Lemma.Length > 0 && card.Lemma != card.NormalizedWord
                ? card.Word + "  →  " + card.Lemma
                : card.Word;
        }

        public static string WordNet(StudyCard card)
        {
            if (card.WordNetStatus == WordNetStatus.Unavailable)
            {
                return WordNetUnavailableMessage;
            }

            if (card.WordNetStatus == WordNetStatus.NotAvailableForLanguage)
            {
                return WordNetLanguageMessage;
            }

            if (card.Senses.Count == 0)
            {
                return "WordNet: no entry for \"" + card.Word + "\".";
            }

            var lines = new List<string>();
            var shown = 0;
            foreach (var sense in card.Senses)
            {
                if (shown >= MaxSensesShown)
                {
                    break;
                }

                var gloss = ClipWords(sense.Gloss, MaxGlossChars);
                var line = (shown + 1) + ". (" + sense.PartOfSpeech + ") " + gloss;
                if (sense.Synonyms.Count > 0)
                {
                    var synonyms = new List<string>();
                    for (var i = 0; i < sense.Synonyms.Count && i < MaxSynonymsShown; i++)
                    {
                        synonyms.Add(sense.Synonyms[i]);
                    }

                    var more = sense.Synonyms.Count > MaxSynonymsShown ? ", …" : string.Empty;
                    line += "  [syn: " + string.Join(", ", synonyms) + more + "]";
                }

                lines.Add(line);
                shown++;
            }

            return string.Join("\n", lines);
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

        public static string Llm(LlmCard llm, string targetLanguage, string configFilePath)
        {
            switch (llm.Status)
            {
                case LlmStatus.Loading:
                    return "Asking the LLM…";

                case LlmStatus.Success:
                case LlmStatus.Cached:
                {
                    var explanation = llm.Explanation ?? new LlmExplanation(string.Empty, string.Empty, string.Empty);
                    var language = targetLanguage.ToUpperInvariant();
                    return "MEANING IN " + language + ":\n" + explanation.MeaningHere + "\n\n" +
                           "SIMPLER VERSION:\n" + explanation.Rephrase + "\n\n" +
                           "TRANSLATION (" + language + "):\n" + explanation.Translation;
                }

                case LlmStatus.NotConfigured:
                    return "LLM is not configured. Set Llm.ApiKey (and BaseUrl / Model if needed) in " + configFilePath +
                           " to get the meaning in this line, a simpler rephrase and a translation into " + targetLanguage + ".";

                case LlmStatus.NotInitialised:
                    return "LLM client is not initialised.";

                case LlmStatus.Error:
                    return "LLM error: " + llm.ErrorMessage;

                default:
                    return string.Empty;
            }
        }

        public static string Status(LlmCard llm)
        {
            switch (llm.Status)
            {
                case LlmStatus.Loading:
                    return "LLM request…";
                case LlmStatus.Cached:
                    return "LLM answer (cache)";
                case LlmStatus.Success:
                    return "LLM answer";
                case LlmStatus.NotConfigured:
                    return "Offline: WordNet only";
                case LlmStatus.Error:
                    return "LLM error";
                default:
                    return string.Empty;
            }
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

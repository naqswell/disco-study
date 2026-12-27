using System.Collections.Generic;

namespace DiscoStudy.Core
{
    /// <summary>Turns study state into the strings shown on the panel: title, card, WordNet, LLM and status.</summary>
    public static class StudyFormat
    {
        public const int MaxSensesShown = 2;

        public const string WordNetUnavailableMessage =
            "WordNet data is not loaded. Put wordnet-en.tsv into BepInEx/plugins/DiscoStudy/data/.";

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

                var line = (shown + 1) + ". (" + sense.PartOfSpeech + ") " + sense.Gloss;
                if (sense.Synonyms.Count > 0)
                {
                    line += "  [syn: " + string.Join(", ", sense.Synonyms) + "]";
                }

                lines.Add(line);
                shown++;
            }

            return string.Join("\n", lines);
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
                           "PLAIN ENGLISH:\n" + explanation.Rephrase + "\n\n" +
                           "TRANSLATION (" + language + "):\n" + explanation.Translation;
                }

                case LlmStatus.NotConfigured:
                    return "LLM is not configured. Set Llm.ApiKey (and BaseUrl / Model if needed) in " + configFilePath +
                           " to get the meaning in this line, a plain-English rephrase and a translation into " + targetLanguage + ".";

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
    }
}

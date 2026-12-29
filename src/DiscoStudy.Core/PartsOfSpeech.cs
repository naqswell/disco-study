using System;

namespace DiscoStudy.Core
{
    /// <summary>Normalises part-of-speech codes from WordNet, Wiktionary/Kaikki and the free dictionary.</summary>
    public static class PartsOfSpeech
    {
        public static string Normalize(string? pos)
        {
            var value = (pos ?? string.Empty).Trim().ToLowerInvariant();
            switch (value)
            {
                case "":
                    return "word";
                case "n":
                case "noun":
                    return "noun";
                case "v":
                case "verb":
                    return "verb";
                case "a":
                case "adj":
                case "adjective":
                    return "adjective";
                case "r":
                case "adv":
                case "adverb":
                    return "adverb";
                case "pron":
                case "pronoun":
                    return "pronoun";
                case "prep":
                case "preposition":
                    return "preposition";
                case "conj":
                case "conjunction":
                    return "conjunction";
                case "det":
                case "determiner":
                    return "determiner";
                case "num":
                case "numeral":
                    return "numeral";
                case "intj":
                case "interjection":
                    return "interjection";
                case "particle":
                    return "particle";
                case "phrase":
                    return "phrase";
                default:
                    return value.Length > 24 ? value.Substring(0, 24) : value;
            }
        }
    }
}

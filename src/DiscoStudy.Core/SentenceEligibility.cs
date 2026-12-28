using System;
using System.Collections.Generic;

namespace DiscoStudy.Core
{
    /// <summary>
    /// Decides whether a line / sentence is worth a sentence card. Tiny lines ("Yes?", "Huh.",
    /// "One moment."), interjections, onomatopoeia / stage directions ("*burp*") and short
    /// skill-voice one-liners are refused with a short reason instead of spending an LLM call.
    /// </summary>
    public static class SentenceEligibility
    {
        public const string TooShortReason = "Too short — tap a word";
        public const string ShortSkillReason = "Short skill line — tap a word";
        public const int MinWords = 4;
        public const int MinContentWords = 3;
        public const int MinSkillWords = 10;

        // The 24 skills that speak in Disco Elysium (skill-voice lines).
        private static readonly HashSet<string> Skills = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Logic", "Encyclopedia", "Rhetoric", "Drama", "Conceptualization", "Volition",
            "Inland Empire", "Empathy", "Authority", "Esprit de Corps", "Suggestion", "Savoir Faire",
            "Interfacing", "Composure", "Physical Instrument", "Pain Threshold", "Electrochemistry",
            "Shivers", "Half Light", "Hand/Eye Coordination", "Perception", "Reaction Speed",
            "Visual Calculus", "Endurance",
        };

        // Function words that carry little meaning on their own (plus interjections and fillers).
        private static readonly HashSet<string> FunctionWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // articles, pronouns, determiners
            "a", "an", "the", "i", "me", "my", "mine", "myself", "you", "your", "yours", "yourself",
            "he", "him", "his", "himself", "she", "her", "hers", "herself", "it", "its", "itself",
            "we", "us", "our", "ours", "ourselves", "they", "them", "their", "theirs", "themselves",
            "this", "that", "these", "those", "who", "whom", "whose", "which", "what", "there",
            // auxiliaries, modals, contractions
            "am", "is", "are", "was", "were", "be", "been", "being", "have", "has", "had", "do", "does",
            "did", "will", "would", "shall", "should", "can", "could", "may", "might", "must", "let",
            "im", "i'm", "youre", "you're", "hes", "he's", "shes", "she's", "its", "it's", "were", "we're",
            "theyre", "they're", "ive", "i've", "youve", "you've", "weve", "we've", "theyve", "they've",
            "id", "i'd", "you'd", "he'd", "she'd", "we'd", "they'd", "ill", "i'll", "you'll", "he'll",
            "she'll", "we'll", "they'll", "dont", "don't", "doesnt", "doesn't", "didnt", "didn't",
            "isnt", "isn't", "arent", "aren't", "wasnt", "wasn't", "werent", "weren't", "cant", "can't",
            "couldnt", "couldn't", "wont", "won't", "wouldnt", "wouldn't", "shouldnt", "shouldn't",
            "hasnt", "hasn't", "havent", "haven't", "hadnt", "hadn't", "thats", "that's", "whats", "what's",
            // conjunctions and negation (prepositions count as content words here so real lines
            // like "I want to talk about you." stay eligible)
            "and", "or", "but", "nor", "so", "yet", "not", "no", "yes",
            // interjections / fillers / onomatopoeia habit words
            "oh", "ah", "uh", "um", "uhm", "hmm", "hm", "eh", "hey", "hi", "hello", "bye", "goodbye",
            "yeah", "yep", "yup", "nope", "nah", "okay", "ok", "well", "wow", "whoa", "ooh", "ouch",
            "oops", "ha", "haha", "huh", "please", "thanks", "thank", "sorry", "sure", "fine", "right",
            "god", "jeez", "jesus", "christ", "damn", "hell", "fuck", "shit", "crap", "man", "dude",
        };

        /// <summary>True when the text can get a sentence card; false for tiny, filler or short skill lines.</summary>
        public static bool IsEligible(string? text, string? speaker = null)
        {
            return Reason(text, speaker).Length == 0;
        }

        /// <summary>Empty when eligible; otherwise the short reason shown to the reader ("Too short — tap a word", ...).</summary>
        public static string Reason(string? text, string? speaker = null)
        {
            var trimmed = (text ?? string.Empty).Trim();
            if (trimmed.Length == 0)
            {
                return TooShortReason;
            }

            // Onomatopoeia / stage directions written between asterisks or wrapped in parentheses.
            if ((trimmed.Length >= 2 && trimmed[0] == '*' && trimmed[trimmed.Length - 1] == '*') ||
                (trimmed.Length >= 2 && trimmed[0] == '(' && trimmed[trimmed.Length - 1] == ')'))
            {
                return TooShortReason;
            }

            var words = SplitWords(trimmed);
            if (words.Count < MinWords)
            {
                return TooShortReason;
            }

            var content = 0;
            foreach (var word in words)
            {
                if (!FunctionWords.Contains(word))
                {
                    content++;
                }
            }

            if (content < MinContentWords)
            {
                return TooShortReason;
            }

            if (IsSkillSpeaker(speaker) && words.Count < MinSkillWords)
            {
                return ShortSkillReason;
            }

            return string.Empty;
        }

        private static bool IsSkillSpeaker(string? speaker)
        {
            var name = (speaker ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                return false;
            }

            // "Inland Empire", "Half Light" etc.; also tolerate a "Skill" suffix if the game ever adds one.
            if (name.EndsWith(" Skill", StringComparison.OrdinalIgnoreCase))
            {
                name = name.Substring(0, name.Length - " Skill".Length).Trim();
            }

            return Skills.Contains(name);
        }

        private static List<string> SplitWords(string text)
        {
            var words = new List<string>();
            var current = new System.Text.StringBuilder();
            foreach (var raw in text)
            {
                var c = raw == '\u2019' || raw == '\u02BC' ? '\'' : raw; // curly apostrophes are apostrophes too
                if (char.IsLetterOrDigit(c) || c == '\'')
                {
                    if (c != '\'')
                    {
                        current.Append(char.ToLowerInvariant(c));
                    }
                }
                else if (current.Length > 0)
                {
                    words.Add(current.ToString());
                    current.Clear();
                }
            }

            if (current.Length > 0)
            {
                words.Add(current.ToString());
            }

            return words;
        }
    }
}

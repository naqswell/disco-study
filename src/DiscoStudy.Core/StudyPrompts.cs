namespace DiscoStudy.Core
{
    /// <summary>
    /// Prompts for the LLM lookup card. Nothing here is tied to one language: the target
    /// language is inserted by name, so any language the chosen model understands works.
    /// </summary>
    public static class StudyPrompts
    {
        /// <summary>Bump when any prompt changes so cached answers from older prompts are not reused.</summary>
        public const string Version = "3";

        /// <summary>Trims a configured learner level and falls back to B1; shared by prompts and cache keys.</summary>
        public static string NormalizeLevel(string? learnerLevel)
        {
            return string.IsNullOrWhiteSpace(learnerLevel) ? "B1" : learnerLevel!.Trim();
        }

        public static string System(string targetLanguage, string learnerLevel = "B1")
        {
            var level = NormalizeLevel(learnerLevel);
            return
                "You are an English vocabulary tutor inside the video game Disco Elysium. " +
                "The player reads the game in English and wants to learn it. " +
                "The player's explanation language is " + targetLanguage + ". The learner's English level is " + level + ". " +
                "For one word or phrase from a dialogue line, reply with ONLY a JSON object with exactly these keys:\n" +
                "{\n" +
                "  \"word_meaning\": \"1-2 short sentences (max 25 words) in " + targetLanguage + ": what the word or phrase means in this line, its base form and nuance\",\n" +
                "  \"rephrase\": \"the whole line rewritten in one short sentence of clear English at " + level + " level, keeping the word or a simple form of it\",\n" +
                "  \"translation\": \"the whole line translated naturally into " + targetLanguage + " in one short sentence\"\n" +
                "}\n" +
                "Keep it short and concrete: the answer must fit on a small game overlay card. No markdown, no commentary, JSON only.";
        }

        public static string SystemSentence(string targetLanguage, string learnerLevel)
        {
            var level = NormalizeLevel(learnerLevel);
            return
                "You are an English language teacher helping a learner who is playing the video game Disco Elysium in English. " +
                "The player's explanation language is " + targetLanguage + ". The learner's English level is " + level + ". " +
                "For one sentence from the game, reply with ONLY a JSON object with exactly these keys:\n" +
                "{\n" +
                "  \"gist\": \"1-2 short sentences (max 30 words) in plain English at " + level + " level: what the speaker means\",\n" +
                "  \"clauses\": [\"2-4 short verbatim chunks of the sentence (max 10 words each), followed by - and its short plain-English meaning\"],\n" +
                "  \"tone\": \"the tone or register in a few words in " + targetLanguage + "\",\n" +
                "  \"grammar\": \"one grammar point worth noticing, one short sentence in " + targetLanguage + "\",\n" +
                "  \"notice\": \"one short line in " + targetLanguage + " about what to notice here\",\n" +
                "  \"translation\": \"the sentence translated naturally into " + targetLanguage + " (max 2 sentences)\"\n" +
                "}\n" +
                "Keep every field short and concrete: the answer must fit on a small game overlay card. No markdown, no commentary, JSON only.";
        }

        public static string UserSentence(string targetLanguage, string learnerLevel, string speaker, string sentence)
        {
            return
                "Target language: " + targetLanguage + "\n" +
                "Learner level: " + NormalizeLevel(learnerLevel) + "\n" +
                "Speaker: " + (string.IsNullOrEmpty(speaker) ? "(unknown)" : speaker) + "\n" +
                "Sentence: " + sentence;
        }

        public static string User(string targetLanguage, string learnerLevel, string speaker, string line, string word)
        {
            return
                "Target language: " + targetLanguage + "\n" +
                "Learner level: " + NormalizeLevel(learnerLevel) + "\n" +
                "Speaker: " + (string.IsNullOrEmpty(speaker) ? "(unknown)" : speaker) + "\n" +
                "Line: " + line + "\n" +
                "Word or phrase to explain: " + word;
        }
    }
}

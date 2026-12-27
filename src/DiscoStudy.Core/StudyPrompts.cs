namespace DiscoStudy.Core
{
    /// <summary>
    /// Prompts for the LLM lookup card. Nothing here is tied to one language: the target
    /// language is inserted by name, so any language the chosen model understands works.
    /// </summary>
    public static class StudyPrompts
    {
        /// <summary>Bump when any prompt changes so cached answers from older prompts are not reused.</summary>
        public const string Version = "2";

        public static string System(string targetLanguage, string learnerLevel = "B1")
        {
            var level = string.IsNullOrWhiteSpace(learnerLevel) ? "B1" : learnerLevel.Trim();
            return
                "You are an English vocabulary tutor inside the video game Disco Elysium. " +
                "The player reads the game in English and wants to learn it. " +
                "The player's explanation language is " + targetLanguage + ". The learner's English level is " + level + ". " +
                "For one word or phrase from a dialogue line, reply with ONLY a JSON object with exactly these keys:\n" +
                "{\n" +
                "  \"word_meaning\": \"1-2 short sentences in " + targetLanguage + ": what the word or phrase means in this line, its base form and nuance\",\n" +
                "  \"rephrase\": \"the whole line rewritten in clear, simple English at " + level + " level with the same meaning\",\n" +
                "  \"translation\": \"the whole line translated naturally into " + targetLanguage + "\"\n" +
                "}\n" +
                "Keep it short and concrete. No markdown, no commentary, JSON only.";
        }

        public static string SystemSentence(string targetLanguage, string learnerLevel)
        {
            return
                "You are an English language teacher helping a learner who is playing the video game Disco Elysium in English. " +
                "The player's explanation language is " + targetLanguage + ". The learner's English level is " + learnerLevel + ". " +
                "For one sentence from the game, reply with ONLY a JSON object with exactly these keys:\n" +
                "{\n" +
                "  \"gist\": \"the meaning of the whole sentence in plain, simple English at " + learnerLevel + " level\",\n" +
                "  \"clauses\": [\"the sentence broken into 2-4 short chunks, each with its meaning in simple English\"],\n" +
                "  \"tone\": \"the tone or register of the sentence in one short line in " + targetLanguage + "\",\n" +
                "  \"grammar\": \"one grammar point worth noticing in this sentence, in " + targetLanguage + "\",\n" +
                "  \"notice\": \"one short takeaway line in " + targetLanguage + " about what to notice here\",\n" +
                "  \"translation\": \"the sentence translated naturally into " + targetLanguage + "\"\n" +
                "}\n" +
                "Keep everything short and concrete. No markdown, no commentary, JSON only.";
        }

        public static string UserSentence(string targetLanguage, string learnerLevel, string speaker, string sentence)
        {
            return
                "Target language: " + targetLanguage + "\n" +
                "Learner level: " + learnerLevel + "\n" +
                "Speaker: " + (string.IsNullOrEmpty(speaker) ? "(unknown)" : speaker) + "\n" +
                "Sentence: " + sentence;
        }

        public static string User(string targetLanguage, string learnerLevel, string speaker, string line, string word)
        {
            return
                "Target language: " + targetLanguage + "\n" +
                "Learner level: " + learnerLevel + "\n" +
                "Speaker: " + (string.IsNullOrEmpty(speaker) ? "(unknown)" : speaker) + "\n" +
                "Line: " + line + "\n" +
                "Word or phrase to explain: " + word;
        }
    }
}

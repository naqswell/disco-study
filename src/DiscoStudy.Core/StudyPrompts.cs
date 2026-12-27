namespace DiscoStudy.Core
{
    /// <summary>
    /// Prompts for the LLM lookup card. Nothing here is tied to one language: the target
    /// language is inserted by name, so any language the chosen model understands works.
    /// </summary>
    public static class StudyPrompts
    {
        public static string System(string targetLanguage)
        {
            return
                "You are an English vocabulary tutor inside the video game Disco Elysium. " +
                "The player reads the game in English and wants to learn it. " +
                "The player's explanation language is " + targetLanguage + ". " +
                "For one word or phrase from a dialogue line, reply with ONLY a JSON object with exactly these keys:\n" +
                "{\n" +
                "  \"word_meaning\": \"1-2 short sentences in " + targetLanguage + ": what the word or phrase means in this line, its base form and nuance\",\n" +
                "  \"rephrase\": \"the whole line rewritten in clear, simple B1 English with the same meaning\",\n" +
                "  \"translation\": \"the whole line translated naturally into " + targetLanguage + "\"\n" +
                "}\n" +
                "Keep it short and concrete. No markdown, no commentary, JSON only.";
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

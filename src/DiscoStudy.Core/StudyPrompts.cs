using System.Collections.Generic;
using System.Text;

namespace DiscoStudy.Core
{
    /// <summary>
    /// Prompts for the LLM lookup and sentence cards. Nothing here is tied to one language: both the
    /// language being learned and the explanation/target language are inserted by name, so any
    /// language pair the chosen model understands works.
    /// The learner level drives a short level guide inside the prompt (see <see cref="LevelGuide"/>).
    /// </summary>
    public static class StudyPrompts
    {
        /// <summary>Bump when any prompt changes so cached answers from older prompts are not reused.</summary>
        public const string Version = "6";

        /// <summary>Fallback learner level when Study.LearnerLevel is empty.</summary>
        public const string DefaultLearnerLevel = "B1";

        /// <summary>Default language being learned when Study.LearnLanguage is empty.</summary>
        public const string DefaultLearnLanguage = "English";

        /// <summary>Trims a configured learner level and falls back to the default; shared by prompts and cache keys.</summary>
        public static string NormalizeLevel(string? learnerLevel)
        {
            return string.IsNullOrWhiteSpace(learnerLevel) ? DefaultLearnerLevel : learnerLevel!.Trim();
        }

        /// <summary>Trims a language name and falls back to the given default when empty.</summary>
        public static string NormalizeLanguage(string? language, string fallback = DefaultLearnLanguage)
        {
            return string.IsNullOrWhiteSpace(language) ? fallback : language!.Trim();
        }

        /// <summary>A2-B1 (and unknown levels): simple language, short sentences, no grammar terms.</summary>
        public static bool IsSimpleLevel(string? learnerLevel)
        {
            var level = NormalizeLevel(learnerLevel).ToUpperInvariant();
            return level != "B2" && level != "C1" && level != "C2";
        }

        /// <summary>The level rules that replace the old one-size-fits-all "simple" wording.</summary>
        public static string LevelGuide(string? learnerLevel, string? learnLanguage = null)
        {
            var learn = NormalizeLanguage(learnLanguage);
            return IsSimpleLevel(learnerLevel)
                ? "Level guide: use only the top-2,000 most common " + learn + " words; at most 15 words per sentence; no grammar terms (use everyday words, not grammar jargon)."
                : "Level guide: idiom and nuance are allowed; explain in plain words; grammar may name structures (inversion, ellipsis, participle clause) when useful.";
        }

        public static string System(string targetLanguage, string learnerLevel = "B1", string learnLanguage = "English")
        {
            var level = NormalizeLevel(learnerLevel);
            var target = NormalizeLanguage(targetLanguage, DefaultLearnLanguage);
            var learn = NormalizeLanguage(learnLanguage);
            return
                "You are a " + learn + " tutor for a learner whose explanation language is " + target +
                " and whose CEFR level is " + level + ", playing Disco Elysium (literary C1-C2 " + learn + "). " +
                "Explain only the given line and word or phrase. The line is an NPC line or a reply option the player is considering. " +
                "Never mention plot or anything outside the line. Never invent a meaning for a name. " +
                LevelGuide(level, learn) + " " +
                "Reply with ONLY a JSON object with exactly these keys:\n" +
                "{\n" +
                "  \"is_name\": false,\n" +
                "  \"word_meaning\": \"in " + target + ", <= 2 short sentences (max 25 words): what the word or phrase means IN THIS LINE first, then its base form; no grammar terms\",\n" +
                "  \"rephrase\": \"the whole line in " + level + " " + learn + ", same meaning, keeping the word or a simple form of it so its meaning is clear\",\n" +
                "  \"translation\": \"natural " + target + " translation of the line\"\n" +
                "}\n" +
                "Proper name or made-up word: \"is_name\": true and a short note in word_meaning. No markdown, no commentary, JSON only.";
        }

        public static string SystemSentence(string targetLanguage, string learnerLevel, string learnLanguage = "English")
        {
            var level = NormalizeLevel(learnerLevel);
            var target = NormalizeLanguage(targetLanguage, DefaultLearnLanguage);
            var learn = NormalizeLanguage(learnLanguage);
            var grammar = IsSimpleLevel(level)
                ? "everyday words, no grammar terms; may be empty"
                : "may name structures (inversion, ellipsis, participle clause); may be empty";
            return
                "You are a " + learn + " teacher for a " + level + " learner reading Disco Elysium (C1-C2). " +
                "Explain everything in simple " + learn + " at " + level + " — do NOT write the explanation in " + target + ". " +
                "Only the translation field is in " + target + ". " +
                LevelGuide(level, learn) + " " +
                "Explain only the sentence below. The context is for understanding only - do not explain it. " +
                "Do not reveal or guess plot or outcomes. " +
                "Reply with ONLY a JSON object with exactly these keys:\n" +
                "{\n" +
                "  \"gist\": \"1-2 " + learn + " sentences at " + level + ": what the speaker means\",\n" +
                "  \"chunks\": [{\"text\": \"verbatim words from the sentence\", \"plain\": \"what this part means, simple " + level + " " + learn + "\"}],\n" +
                "  \"grammar\": \"one point in simple " + level + " " + learn + ", " + grammar + "\",\n" +
                "  \"notice\": \"one line in simple " + level + " " + learn + ": what to notice; name a reusable everyday phrase if there is one\",\n" +
                "  \"tone\": \"one line in simple " + level + " " + learn + "\",\n" +
                "  \"translation\": \"natural " + target + " translation\"\n" +
                "}\n" +
                "2-4 chunks. \"text\" must be copied exactly from the sentence; never add words that are not in it. No markdown, no commentary, JSON only.";
        }

        public static string UserSentence(
            string targetLanguage,
            string learnerLevel,
            string speaker,
            string sentence,
            string context = "",
            bool replyOption = false,
            string learnLanguage = "English")
        {
            var learn = NormalizeLanguage(learnLanguage);
            var builder = new StringBuilder();
            builder.Append("Target language: ").Append(NormalizeLanguage(targetLanguage, DefaultLearnLanguage)).Append('\n');
            builder.Append("Language being learned: ").Append(learn).Append('\n');
            builder.Append("Learner level: ").Append(NormalizeLevel(learnerLevel)).Append('\n');
            builder.Append("Speaker: ").Append(string.IsNullOrEmpty(speaker) ? "(unknown)" : speaker).Append('\n');
            if (!string.IsNullOrWhiteSpace(context))
            {
                builder.Append("Context (do not explain): ").Append(context!.Trim()).Append('\n');
            }

            if (replyOption)
            {
                builder.Append("Note: one of the player's reply options, not yet chosen; do not judge it, do not say what it leads to.\n");
            }

            builder.Append("Sentence: ").Append(sentence);
            return builder.ToString();
        }

        public static string User(
            string targetLanguage,
            string learnerLevel,
            string speaker,
            string line,
            string word,
            bool replyOption = false,
            string learnLanguage = "English")
        {
            var learn = NormalizeLanguage(learnLanguage);
            var builder = new StringBuilder();
            builder.Append("Target language: ").Append(NormalizeLanguage(targetLanguage, DefaultLearnLanguage)).Append('\n');
            builder.Append("Language being learned: ").Append(learn).Append('\n');
            builder.Append("Learner level: ").Append(NormalizeLevel(learnerLevel)).Append('\n');
            builder.Append("Speaker: ").Append(string.IsNullOrEmpty(speaker) ? "(unknown)" : speaker).Append('\n');
            builder.Append(replyOption ? "Line (a reply option the player is considering): " : "Line: ").Append(line).Append('\n');
            builder.Append("Word or phrase to explain: ").Append(word);
            return builder.ToString();
        }

        /// <summary>System prompt for a paragraph card (one dialogue-beat breakdown in simple learned language).</summary>
        public static string SystemParagraph(string targetLanguage, string learnerLevel = "B1", string learnLanguage = "English")
        {
            var level = NormalizeLevel(learnerLevel);
            var target = NormalizeLanguage(targetLanguage, DefaultLearnLanguage);
            var learn = NormalizeLanguage(learnLanguage);
            return
                "You are a " + learn + " teacher for a " + level + " learner reading Disco Elysium (C1-C2). " +
                "Explain everything in simple " + learn + " at " + level + " — do NOT write the explanation in " + target + ". " +
                "Only the per-sentence translations are in " + target + ". " +
                LevelGuide(level, learn) + " " +
                "Explain only the dialogue paragraph below (the beat since the player's last reply). The sentences are numbered in order in brackets. " +
                "Do not reveal or guess plot or outcomes. " +
                "Reply with ONLY a JSON object with exactly these keys:\n" +
                "{\n" +
                "  \"gist\": \"1-2 " + learn + " sentences at " + level + ": the main idea of the paragraph\",\n" +
                "  \"situation\": \"1-2 " + learn + " sentences: who speaks to whom, what they want or what just happened\",\n" +
                "  \"chunks\": [{\"text\": \"verbatim words from the paragraph\", \"plain\": \"what this part means, simple " + level + " " + learn + "\"}],\n" +
                "  \"candidate_sentences\": [{\"index\": 2, \"why\": \"one short " + learn + " line: why this sentence is worth a closer look\"}],\n" +
                "  \"notice\": \"one line in simple " + level + " " + learn + ": what to notice overall\",\n" +
                "  \"translation\": [\"natural " + target + " translation of sentence 1\", \"natural " + target + " translation of sentence 2\"]\n" +
                "}\n" +
                "2-4 chunks copied verbatim from the paragraph; 1-3 candidate_sentences using the sentence numbers shown in brackets; " +
                "one translation per numbered sentence, in the same order. Never add words that are not in the paragraph. No markdown, no commentary, JSON only.";
        }

        public static string UserParagraph(
            string targetLanguage,
            string learnerLevel,
            string learnLanguage,
            IReadOnlyList<ParagraphSentence> sentences)
        {
            var learn = NormalizeLanguage(learnLanguage);
            var builder = new StringBuilder();
            builder.Append("Target language: ").Append(NormalizeLanguage(targetLanguage, DefaultLearnLanguage)).Append('\n');
            builder.Append("Language being learned: ").Append(learn).Append('\n');
            builder.Append("Learner level: ").Append(NormalizeLevel(learnerLevel)).Append('\n');
            builder.Append("Paragraph (sentences numbered in order):\n");
            if (sentences != null)
            {
                foreach (var sentence in sentences)
                {
                    builder.Append('[').Append(sentence.Index).Append("] ");
                    builder.Append(string.IsNullOrWhiteSpace(sentence.Speaker) ? "(unknown)" : sentence.Speaker).Append(": ");
                    builder.AppendLine(sentence.Text);
                }
            }

            return builder.ToString().TrimEnd();
        }

        /// <summary>System prompt for a replies-group card (each reply option's plain meaning + tone, no recommendation).</summary>
        public static string SystemReplies(string targetLanguage, string learnerLevel = "B1", string learnLanguage = "English")
        {
            var level = NormalizeLevel(learnerLevel);
            var target = NormalizeLanguage(targetLanguage, DefaultLearnLanguage);
            var learn = NormalizeLanguage(learnLanguage);
            return
                "You are a " + learn + " teacher for a " + level + " learner reading Disco Elysium (C1-C2). " +
                "The player is looking at their reply options in a dialogue; the explanation is in simple " + learn + " at " + level + " (not in " + target + "). " +
                LevelGuide(level, learn) + " " +
                "For each numbered reply option, say in plain simple " + learn + " what it commits the player to saying and its tone. " +
                "Do not recommend an option, do not choose a best reply, do not predict consequences or outcomes, do not reveal plot. " +
                "Reply with ONLY a JSON object with exactly these keys:\n" +
                "{\n" +
                "  \"options\": [{\"index\": 1, \"plain\": \"simple " + level + " " + learn + ": what this reply says or commits you to\", \"tone\": \"one or two " + learn + " words, e.g. honest, evasive, joking, aggressive\"}],\n" +
                "  \"difference\": \"one or two " + learn + " sentences: how the options differ from each other\",\n" +
                "  \"notice\": \"one line in simple " + level + " " + learn + ": what to notice about the wording\"\n" +
                "}\n" +
                "Use the option number from the list and include every option once. No markdown, no commentary, JSON only.";
        }

        public static string UserReplies(
            string targetLanguage,
            string learnerLevel,
            string learnLanguage,
            IReadOnlyList<string> options)
        {
            var learn = NormalizeLanguage(learnLanguage);
            var builder = new StringBuilder();
            builder.Append("Target language: ").Append(NormalizeLanguage(targetLanguage, DefaultLearnLanguage)).Append('\n');
            builder.Append("Language being learned: ").Append(learn).Append('\n');
            builder.Append("Learner level: ").Append(NormalizeLevel(learnerLevel)).Append('\n');
            builder.Append("Reply options (not yet chosen; do not pick one):\n");
            if (options != null)
            {
                for (var i = 0; i < options.Count; i++)
                {
                    builder.Append('[').Append(i + 1).Append("] ").AppendLine(options[i] ?? string.Empty);
                }
            }

            return builder.ToString().TrimEnd();
        }
    }
}

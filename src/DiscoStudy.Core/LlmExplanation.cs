using System;
using System.Text.Json;

namespace DiscoStudy.Core
{
    /// <summary>The three answers shown on the lookup card.</summary>
    public sealed class LlmExplanation
    {
        public LlmExplanation(string meaningHere, string rephrase, string translation)
        {
            MeaningHere = meaningHere ?? string.Empty;
            Rephrase = rephrase ?? string.Empty;
            Translation = translation ?? string.Empty;
        }

        /// <summary>What the word means in this sentence, in the target language.</summary>
        public string MeaningHere { get; }

        /// <summary>The whole line rewritten in simple English.</summary>
        public string Rephrase { get; }

        /// <summary>The whole line translated into the target language.</summary>
        public string Translation { get; }

        public bool IsEmpty => MeaningHere.Length == 0 && Rephrase.Length == 0 && Translation.Length == 0;

        /// <summary>Parses the model's content; tolerates code fences and text around the JSON object.</summary>
        public static LlmExplanation FromModelContent(string? content)
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                return new LlmExplanation(string.Empty, string.Empty, string.Empty);
            }

            var start = content!.IndexOf('{');
            var end = content.LastIndexOf('}');
            if (start < 0 || end <= start)
            {
                return new LlmExplanation(string.Empty, string.Empty, content.Trim());
            }

            try
            {
                using var document = JsonDocument.Parse(content.Substring(start, end - start + 1));
                var root = document.RootElement;
                return new LlmExplanation(
                    ReadString(root, "word_meaning", "meaning_here", "meaningHere", "meaning"),
                    ReadString(root, "rephrase", "rephrase_en", "simple_english"),
                    ReadString(root, "translation", "translation_here", "translation_target"));
            }
            catch (JsonException)
            {
                return new LlmExplanation(string.Empty, string.Empty, content.Trim());
            }
        }

        private static string ReadString(JsonElement root, params string[] names)
        {
            if (root.ValueKind != JsonValueKind.Object)
            {
                return string.Empty;
            }

            foreach (var name in names)
            {
                if (root.TryGetProperty(name, out var value))
                {
                    return value.ValueKind switch
                    {
                        JsonValueKind.String => value.GetString() ?? string.Empty,
                        JsonValueKind.Null => string.Empty,
                        _ => value.ToString(),
                    };
                }
            }

            return string.Empty;
        }
    }
}

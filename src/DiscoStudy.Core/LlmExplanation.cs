using System;
using System.Text.Json;

namespace DiscoStudy.Core
{
    /// <summary>The three answers shown on the lookup card.</summary>
    public sealed class LlmExplanation
    {
        public LlmExplanation(string meaningHere, string rephrase, string translation, bool isName = false)
        {
            MeaningHere = meaningHere ?? string.Empty;
            Rephrase = rephrase ?? string.Empty;
            Translation = translation ?? string.Empty;
            IsName = isName;
        }

        /// <summary>What the word means in this sentence, in the target language.</summary>
        public string MeaningHere { get; }

        /// <summary>The whole line rewritten in simple English.</summary>
        public string Rephrase { get; }

        /// <summary>The whole line translated into the target language.</summary>
        public string Translation { get; }

        /// <summary>The model says the tapped word is a proper name or a made-up word (no real meaning to learn).</summary>
        public bool IsName { get; }

        public bool IsEmpty => MeaningHere.Length == 0 && Rephrase.Length == 0 && Translation.Length == 0 && !IsName;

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
                    ReadString(root, "translation", "translation_here", "translation_target"),
                    ReadBool(root, "is_name", "isName", "proper_name"));
            }
            catch (JsonException)
            {
                return new LlmExplanation(string.Empty, string.Empty, content.Trim());
            }
        }

        private static bool ReadBool(JsonElement root, params string[] names)
        {
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (var name in names)
            {
                if (!root.TryGetProperty(name, out var value))
                {
                    continue;
                }

                switch (value.ValueKind)
                {
                    case JsonValueKind.True:
                        return true;
                    case JsonValueKind.String:
                        var text = value.GetString();
                        if (string.Equals(text, "true", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(text, "yes", StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }

                        break;
                }
            }

            return false;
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

using System;
using System.Collections.Generic;
using System.Text.Json;

namespace DiscoStudy.Core
{
    /// <summary>The teacher-like breakdown of one sentence shown on the sentence card.</summary>
    public sealed class SentenceExplanation
    {
        public SentenceExplanation(
            string gist,
            IReadOnlyList<string> clauses,
            string tone,
            string grammar,
            string notice,
            string translation)
        {
            Gist = gist ?? string.Empty;
            Clauses = clauses ?? Array.Empty<string>();
            Tone = tone ?? string.Empty;
            Grammar = grammar ?? string.Empty;
            Notice = notice ?? string.Empty;
            Translation = translation ?? string.Empty;
        }

        /// <summary>The sentence's meaning in plain, simple English.</summary>
        public string Gist { get; }

        /// <summary>Chunk-by-chunk meaning, in order.</summary>
        public IReadOnlyList<string> Clauses { get; }

        public string Tone { get; }

        /// <summary>One grammar point worth noticing.</summary>
        public string Grammar { get; }

        /// <summary>A single takeaway line.</summary>
        public string Notice { get; }

        /// <summary>The sentence translated into the target language.</summary>
        public string Translation { get; }

        public bool IsEmpty => Gist.Length == 0 && Translation.Length == 0 && Clauses.Count == 0 && Grammar.Length == 0 && Tone.Length == 0 && Notice.Length == 0;

        /// <summary>Parses the model's content; tolerates code fences and text around the JSON object.</summary>
        public static SentenceExplanation FromModelContent(string? content)
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                return new SentenceExplanation(string.Empty, Array.Empty<string>(), string.Empty, string.Empty, string.Empty, string.Empty);
            }

            var start = content!.IndexOf('{');
            var end = content.LastIndexOf('}');
            if (start < 0 || end <= start)
            {
                return new SentenceExplanation(content.Trim(), Array.Empty<string>(), string.Empty, string.Empty, string.Empty, string.Empty);
            }

            try
            {
                using var document = JsonDocument.Parse(content.Substring(start, end - start + 1));
                var root = document.RootElement;
                return new SentenceExplanation(
                    ReadString(root, "gist", "gist_en", "summary", "meaning"),
                    ReadClauses(root),
                    ReadString(root, "tone", "register"),
                    ReadString(root, "grammar", "grammar_point", "grammar_note"),
                    ReadString(root, "notice", "what_to_notice", "takeaway"),
                    ReadString(root, "translation", "translation_here", "translation_target"));
            }
            catch (JsonException)
            {
                return new SentenceExplanation(content.Trim(), Array.Empty<string>(), string.Empty, string.Empty, string.Empty, string.Empty);
            }
        }

        private static IReadOnlyList<string> ReadClauses(JsonElement root)
        {
            var clauses = new List<string>();
            foreach (var name in new[] { "clauses", "breakdown", "chunks" })
            {
                if (!root.TryGetProperty(name, out var value))
                {
                    continue;
                }

                if (value.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in value.EnumerateArray())
                    {
                        var text = item.ValueKind == JsonValueKind.String ? item.GetString() : item.ToString();
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            clauses.Add(text!.Trim());
                        }
                    }
                }
                else if (value.ValueKind == JsonValueKind.String)
                {
                    var text = value.GetString();
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        clauses.Add(text!.Trim());
                    }
                }

                if (clauses.Count > 0)
                {
                    break;
                }
            }

            return clauses;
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

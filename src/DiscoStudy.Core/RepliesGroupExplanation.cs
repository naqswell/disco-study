using System;
using System.Collections.Generic;
using System.Text.Json;

namespace DiscoStudy.Core
{
    /// <summary>One reply option explained in simple language (1-based option number + plain meaning + tone).</summary>
    public sealed class RepliesGroupOption
    {
        public RepliesGroupOption(int index, string plain, string tone)
        {
            Index = index;
            Plain = plain ?? string.Empty;
            Tone = tone ?? string.Empty;
        }

        public int Index { get; }

        public string Plain { get; }

        public string Tone { get; }
    }

    /// <summary>What the player's reply options each commit them to, how they differ, and what to notice.</summary>
    public sealed class RepliesGroupExplanation
    {
        public const int MaxOptions = 12;

        public RepliesGroupExplanation(IReadOnlyList<RepliesGroupOption> options, string difference, string notice)
        {
            Options = options ?? Array.Empty<RepliesGroupOption>();
            Difference = difference ?? string.Empty;
            Notice = notice ?? string.Empty;
        }

        public IReadOnlyList<RepliesGroupOption> Options { get; }

        public string Difference { get; }

        public string Notice { get; }

        public bool IsEmpty => Options.Count == 0 && Difference.Length == 0 && Notice.Length == 0;

        public static RepliesGroupExplanation Empty() =>
            new RepliesGroupExplanation(Array.Empty<RepliesGroupOption>(), string.Empty, string.Empty);

        /// <summary>
        /// Parses the model's JSON answer; option numbers are validated against the number of
        /// reply options, duplicates/dropped items are skipped, at most <see cref="MaxOptions"/>
        /// are kept. Valid JSON that is not an object is rejected; plain prose is kept as the
        /// difference line.
        /// </summary>
        public static RepliesGroupExplanation FromModelContent(string? content, int optionCount = 0)
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                return Empty();
            }

            var trimmed = content!.Trim();
            if (LlmExplanation.TryParse(trimmed, out var whole))
            {
                using (whole)
                {
                    return whole!.RootElement.ValueKind == JsonValueKind.Object
                        ? ReadRoot(whole.RootElement, optionCount)
                        : Empty();
                }
            }

            var start = trimmed.IndexOf('{');
            var end = trimmed.LastIndexOf('}');
            if (start >= 0 && end > start && LlmExplanation.TryParse(trimmed.Substring(start, end - start + 1), out var inner))
            {
                using (inner)
                {
                    if (inner!.RootElement.ValueKind == JsonValueKind.Object)
                    {
                        return ReadRoot(inner.RootElement, optionCount);
                    }
                }
            }

            return new RepliesGroupExplanation(Array.Empty<RepliesGroupOption>(), trimmed, string.Empty);
        }

        private static RepliesGroupExplanation ReadRoot(JsonElement root, int optionCount)
        {
            var options = new List<RepliesGroupOption>();
            JsonElement array = default;
            var found = false;
            foreach (var name in new[] { "options", "replies", "choices" })
            {
                if (root.TryGetProperty(name, out array) && array.ValueKind == JsonValueKind.Array)
                {
                    found = true;
                    break;
                }
            }

            if (found)
            {
                var max = optionCount > 0 ? Math.Min(optionCount, MaxOptions) : MaxOptions;
                var seen = new HashSet<int>();
                foreach (var item in array.EnumerateArray())
                {
                    if (options.Count >= max)
                    {
                        break;
                    }

                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var index = ReadInt(item, "index", "option", "number", "i");
                    if (optionCount > 0 && (index < 1 || index > optionCount))
                    {
                        continue;
                    }

                    if (index < 1 || !seen.Add(index))
                    {
                        continue;
                    }

                    var plain = ReadString(item, "plain", "simple", "rephrase", "meaning").Trim();
                    var tone = ReadString(item, "tone", "register", "style").Trim();
                    if (plain.Length == 0 && tone.Length == 0)
                    {
                        continue;
                    }

                    options.Add(new RepliesGroupOption(index, plain, tone));
                }

                options.Sort((a, b) => a.Index.CompareTo(b.Index));
            }

            return new RepliesGroupExplanation(
                options,
                ReadString(root, "difference", "how_they_differ", "diff").Trim(),
                ReadString(root, "notice", "what_to_notice", "takeaway").Trim());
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

        private static int ReadInt(JsonElement root, params string[] names)
        {
            foreach (var name in names)
            {
                if (!root.TryGetProperty(name, out var value))
                {
                    continue;
                }

                if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
                {
                    return number;
                }

                if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out var parsed))
                {
                    return parsed;
                }
            }

            return 0;
        }
    }
}

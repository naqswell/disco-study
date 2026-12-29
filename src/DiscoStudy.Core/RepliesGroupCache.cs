using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace DiscoStudy.Core
{
    /// <summary>Disk cache for replies-group explanations (keyed by the reply option keys, not the request).</summary>
    public sealed class RepliesGroupCache
    {
        private readonly string _directory;

        public RepliesGroupCache(string directory)
        {
            _directory = directory ?? throw new ArgumentNullException(nameof(directory));
            Directory.CreateDirectory(_directory);
        }

        public static string BuildKey(
            string targetLanguage,
            string model,
            string repliesId,
            string learnerLevel = "",
            string promptVersion = "",
            string learnLanguage = "")
        {
            return ExplanationCache.BuildKey(targetLanguage, model, repliesId ?? string.Empty, "replies", learnerLevel, promptVersion, learnLanguage);
        }

        public bool TryGet(string key, out RepliesGroupExplanation explanation)
        {
            explanation = null!;
            var path = Path.Combine(_directory, key + ".json");
            if (!File.Exists(path))
            {
                return false;
            }

            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return false;
                }

                var options = new List<RepliesGroupOption>();
                if (root.TryGetProperty("options", out var array) && array.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in array.EnumerateArray())
                    {
                        if (options.Count >= RepliesGroupExplanation.MaxOptions)
                        {
                            break;
                        }

                        if (item.ValueKind != JsonValueKind.Object)
                        {
                            continue;
                        }

                        if (item.TryGetProperty("index", out var indexElement) && indexElement.ValueKind == JsonValueKind.Number && indexElement.TryGetInt32(out var index) && index >= 1)
                        {
                            options.Add(new RepliesGroupOption(index, Read(item, "plain"), Read(item, "tone")));
                        }
                    }
                }

                explanation = new RepliesGroupExplanation(options, Read(root, "difference"), Read(root, "notice"));
                return !explanation.IsEmpty;
            }
            catch (Exception e) when (e is IOException || e is JsonException || e is UnauthorizedAccessException)
            {
                return false;
            }
        }

        public void Set(string key, RepliesGroupExplanation explanation)
        {
            try
            {
                var options = new List<Dictionary<string, object>>();
                foreach (var option in explanation.Options)
                {
                    options.Add(new Dictionary<string, object>
                    {
                        ["index"] = option.Index,
                        ["plain"] = option.Plain,
                        ["tone"] = option.Tone,
                    });
                }

                var payload = JsonSerializer.Serialize(new
                {
                    options,
                    difference = explanation.Difference,
                    notice = explanation.Notice,
                });
                var path = Path.Combine(_directory, key + ".json");
                var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temp, payload, Encoding.UTF8);
                    ExplanationCache.ReplaceFile(temp, path);
                }
                finally
                {
                    if (File.Exists(temp))
                    {
                        try
                        {
                            File.Delete(temp);
                        }
                        catch (Exception)
                        {
                            // best effort cleanup of the unique temp file
                        }
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // A cache write failure must never break a lookup.
            }
        }

        private static string Read(JsonElement root, string name)
        {
            return root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : string.Empty;
        }
    }
}

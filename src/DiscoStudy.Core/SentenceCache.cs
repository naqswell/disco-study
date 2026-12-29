using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace DiscoStudy.Core
{
    /// <summary>
    /// Disk cache for sentence-card explanations: one JSON file per (language, model, entry,
    /// sentence), so asking for the same sentence again is instant and costs nothing.
    /// </summary>
    public sealed class SentenceCache
    {
        private readonly string _directory;

        public SentenceCache(string directory)
        {
            _directory = directory ?? throw new ArgumentNullException(nameof(directory));
            Directory.CreateDirectory(_directory);
        }

        public static string BuildKey(
            string targetLanguage,
            string model,
            string entryKey,
            int sentenceIndex,
            string sentence,
            string learnerLevel = "",
            string promptVersion = "",
            string learnLanguage = "")
        {
            return ExplanationCache.BuildKey(targetLanguage, model, entryKey, "sentence:" + sentenceIndex + ":" + sentence, learnerLevel, promptVersion, learnLanguage);
        }

        public bool TryGet(string key, out SentenceExplanation explanation)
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

                var chunks = new List<SentenceChunk>();
                if (root.TryGetProperty("chunks", out var array) && array.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in array.EnumerateArray())
                    {
                        if (chunks.Count >= SentenceExplanation.MaxChunks)
                        {
                            break;
                        }

                        if (item.ValueKind != JsonValueKind.Object)
                        {
                            continue;
                        }

                        var text = Read(item, "text").Trim();
                        var plain = Read(item, "plain").Trim();
                        if (text.Length > 0 && plain.Length > 0)
                        {
                            chunks.Add(new SentenceChunk(text, plain));
                        }
                    }
                }

                explanation = new SentenceExplanation(
                    Read(root, "gist"),
                    chunks,
                    Read(root, "tone"),
                    Read(root, "grammar"),
                    Read(root, "notice"),
                    Read(root, "translation"));
                return !explanation.IsEmpty;
            }
            catch (Exception e) when (e is IOException || e is JsonException || e is UnauthorizedAccessException)
            {
                return false;
            }
        }

        public void Set(string key, SentenceExplanation explanation)
        {
            try
            {
                var chunks = new List<Dictionary<string, string>>();
                foreach (var chunk in explanation.Chunks)
                {
                    chunks.Add(new Dictionary<string, string> { ["text"] = chunk.Text, ["plain"] = chunk.Plain });
                }

                var payload = JsonSerializer.Serialize(new
                {
                    gist = explanation.Gist,
                    chunks,
                    tone = explanation.Tone,
                    grammar = explanation.Grammar,
                    notice = explanation.Notice,
                    translation = explanation.Translation,
                });
                var path = Path.Combine(_directory, key + ".json");
                var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temp, payload, Encoding.UTF8);
                    // Atomic overwrite: an existing cache file is replaced in one step, so a
                    // concurrent reader never sees a missing entry.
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

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace DiscoStudy.Core
{
    /// <summary>
    /// Disk cache for paragraph-card explanations: one JSON file per (language, learn language,
    /// model, level, prompt version, paragraph id). Paragraph ids are the member entry keys, never text.
    /// </summary>
    public sealed class ParagraphCache
    {
        private readonly string _directory;

        public ParagraphCache(string directory)
        {
            _directory = directory ?? throw new ArgumentNullException(nameof(directory));
            Directory.CreateDirectory(_directory);
        }

        public static string BuildKey(
            string targetLanguage,
            string model,
            string paragraphId,
            string learnerLevel = "",
            string promptVersion = "",
            string learnLanguage = "")
        {
            return ExplanationCache.BuildKey(targetLanguage, model, paragraphId ?? string.Empty, "paragraph", learnerLevel, promptVersion, learnLanguage);
        }

        public bool TryGet(string key, out ParagraphExplanation explanation)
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
                if (root.TryGetProperty("chunks", out var chunkArray) && chunkArray.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in chunkArray.EnumerateArray())
                    {
                        if (chunks.Count >= ParagraphExplanation.MaxChunks)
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

                var candidates = new List<ParagraphCandidate>();
                if (root.TryGetProperty("candidates", out var candidateArray) && candidateArray.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in candidateArray.EnumerateArray())
                    {
                        if (candidates.Count >= ParagraphExplanation.MaxCandidates)
                        {
                            break;
                        }

                        if (item.ValueKind != JsonValueKind.Object)
                        {
                            continue;
                        }

                        if (item.TryGetProperty("index", out var indexElement) && indexElement.ValueKind == JsonValueKind.Number && indexElement.TryGetInt32(out var index) && index >= 1)
                        {
                            candidates.Add(new ParagraphCandidate(index, Read(item, "why").Trim()));
                        }
                    }
                }

                var translations = new List<string>();
                if (root.TryGetProperty("translations", out var translationArray) && translationArray.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in translationArray.EnumerateArray())
                    {
                        translations.Add(item.ValueKind == JsonValueKind.String ? (item.GetString() ?? string.Empty).Trim() : string.Empty);
                    }
                }

                explanation = new ParagraphExplanation(
                    Read(root, "gist"),
                    Read(root, "situation"),
                    chunks,
                    candidates,
                    Read(root, "notice"),
                    translations);
                return !explanation.IsEmpty;
            }
            catch (Exception e) when (e is IOException || e is JsonException || e is UnauthorizedAccessException)
            {
                return false;
            }
        }

        public void Set(string key, ParagraphExplanation explanation)
        {
            try
            {
                var chunks = new List<Dictionary<string, string>>();
                foreach (var chunk in explanation.Chunks)
                {
                    chunks.Add(new Dictionary<string, string> { ["text"] = chunk.Text, ["plain"] = chunk.Plain });
                }

                var candidates = new List<Dictionary<string, object>>();
                foreach (var candidate in explanation.Candidates)
                {
                    candidates.Add(new Dictionary<string, object> { ["index"] = candidate.Index, ["why"] = candidate.Why });
                }

                var payload = JsonSerializer.Serialize(new
                {
                    gist = explanation.Gist,
                    situation = explanation.Situation,
                    chunks,
                    candidates,
                    notice = explanation.Notice,
                    translations = explanation.Translations,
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

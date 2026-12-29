using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DiscoStudy.Core
{
    /// <summary>
    /// Disk cache for LLM explanations: one small JSON file per (target language, model,
    /// conversation/entry, word), so repeated lookups are instant and cost nothing.
    /// </summary>
    public sealed class ExplanationCache
    {
        private readonly string _directory;

        public ExplanationCache(string directory)
        {
            _directory = directory ?? throw new ArgumentNullException(nameof(directory));
            Directory.CreateDirectory(_directory);
        }

        public static string BuildKey(
            string targetLanguage,
            string model,
            string entryKey,
            string word,
            string learnerLevel = "",
            string promptVersion = "",
            string learnLanguage = "")
        {
            var raw = string.Join(
                "\n",
                targetLanguage ?? string.Empty,
                learnLanguage ?? string.Empty,
                model ?? string.Empty,
                entryKey ?? string.Empty,
                (word ?? string.Empty).ToLowerInvariant(),
                learnerLevel ?? string.Empty,
                promptVersion ?? string.Empty);
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
            var builder = new StringBuilder(hash.Length * 2);
            foreach (var b in hash)
            {
                builder.Append(b.ToString("x2"));
            }

            return builder.ToString();
        }

        public bool TryGet(string key, out LlmExplanation explanation)
        {
            explanation = null!;
            var path = PathFor(key);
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

                explanation = new LlmExplanation(
                    Read(root, "meaningHere"),
                    Read(root, "rephrase"),
                    Read(root, "translation"),
                    ReadBool(root, "isName", "is_name"));
                return !explanation.IsEmpty;
            }
            catch (Exception e) when (e is IOException || e is JsonException || e is UnauthorizedAccessException)
            {
                return false;
            }
        }

        public void Set(string key, LlmExplanation explanation)
        {
            try
            {
                var payload = JsonSerializer.Serialize(new
                {
                    meaningHere = explanation.MeaningHere,
                    rephrase = explanation.Rephrase,
                    translation = explanation.Translation,
                    isName = explanation.IsName,
                });
                var path = PathFor(key);
                var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temp, payload, Encoding.UTF8);
                    // Atomic overwrite: an existing cache file is replaced in one step, so a
                    // concurrent reader never sees a missing entry.
                    ReplaceFile(temp, path);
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

        /// <summary>
        /// Moves <paramref name="temp"/> onto <paramref name="path"/> in one filesystem step.
        /// File.Replace is an atomic rename when the destination exists; File.Move handles the
        /// first write. Both are retried in the other mode for the race between them, so two
        /// concurrent writers can never leave the cache entry missing.
        /// </summary>
        internal static void ReplaceFile(string temp, string path)
        {
            try
            {
                File.Replace(temp, path, null);
            }
            catch (FileNotFoundException)
            {
                try
                {
                    File.Move(temp, path);
                }
                catch (IOException)
                {
                    File.Replace(temp, path, null);
                }
            }
        }

        private string PathFor(string key) => Path.Combine(_directory, key + ".json");

        private static string Read(JsonElement root, string name)
        {
            return root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : string.Empty;
        }

        private static bool ReadBool(JsonElement root, params string[] names)
        {
            foreach (var name in names)
            {
                if (root.TryGetProperty(name, out var value))
                {
                    if (value.ValueKind == JsonValueKind.True)
                    {
                        return true;
                    }

                    if (value.ValueKind == JsonValueKind.String &&
                        string.Equals(value.GetString(), "true", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}

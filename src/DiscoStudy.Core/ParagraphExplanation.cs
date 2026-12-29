using System;
using System.Collections.Generic;
using System.Text.Json;

namespace DiscoStudy.Core
{
    /// <summary>A sentence the model suggests looking at more closely (1-based sentence number + why).</summary>
    public sealed class ParagraphCandidate
    {
        public ParagraphCandidate(int index, string why)
        {
            Index = index;
            Why = why ?? string.Empty;
        }

        public int Index { get; }

        public string Why { get; }
    }

    /// <summary>The teacher-like breakdown of a paragraph card (a dialogue beat).</summary>
    public sealed class ParagraphExplanation
    {
        public const int MaxChunks = 4;
        public const int MaxCandidates = 3;

        public ParagraphExplanation(
            string gist,
            string situation,
            IReadOnlyList<SentenceChunk> chunks,
            IReadOnlyList<ParagraphCandidate> candidates,
            string notice,
            IReadOnlyList<string> translations)
        {
            Gist = gist ?? string.Empty;
            Situation = situation ?? string.Empty;
            Chunks = chunks ?? Array.Empty<SentenceChunk>();
            Candidates = candidates ?? Array.Empty<ParagraphCandidate>();
            Notice = notice ?? string.Empty;
            Translations = translations ?? Array.Empty<string>();
        }

        public string Gist { get; }

        public string Situation { get; }

        public IReadOnlyList<SentenceChunk> Chunks { get; }

        public IReadOnlyList<ParagraphCandidate> Candidates { get; }

        public string Notice { get; }

        /// <summary>Per-sentence translations aligned with the numbered sentences (may be shorter/empty).</summary>
        public IReadOnlyList<string> Translations { get; }

        public bool HasTranslation
        {
            get
            {
                foreach (var translation in Translations)
                {
                    if (translation.Length > 0)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        public bool IsEmpty => Gist.Length == 0 && Situation.Length == 0 && Chunks.Count == 0 && Notice.Length == 0 && !HasTranslation;

        public static ParagraphExplanation Empty() =>
            new ParagraphExplanation(string.Empty, string.Empty, Array.Empty<SentenceChunk>(), Array.Empty<ParagraphCandidate>(), string.Empty, Array.Empty<string>());

        /// <summary>
        /// Parses the model's JSON answer. Chunks must match whole words of the paragraph text
        /// (verbatim, validated against the numbered sentences), candidate sentence numbers must be
        /// in range, and at most <see cref="MaxChunks"/> / <see cref="MaxCandidates"/> items are kept.
        /// Valid JSON that is not an object is rejected; plain prose is kept as the gist.
        /// </summary>
        public static ParagraphExplanation FromModelContent(string? content, IReadOnlyList<ParagraphSentence>? sentences = null)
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
                        ? ReadRoot(whole.RootElement, sentences)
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
                        return ReadRoot(inner.RootElement, sentences);
                    }
                }
            }

            return new ParagraphExplanation(trimmed, string.Empty, Array.Empty<SentenceChunk>(), Array.Empty<ParagraphCandidate>(), string.Empty, Array.Empty<string>());
        }

        private static ParagraphExplanation ReadRoot(JsonElement root, IReadOnlyList<ParagraphSentence>? sentences)
        {
            var sentenceCount = sentences != null ? sentences.Count : 0;
            var combined = string.Empty;
            if (sentences != null && sentences.Count > 0)
            {
                var builder = new System.Text.StringBuilder();
                foreach (var sentence in sentences)
                {
                    if (sentence.Text.Length == 0)
                    {
                        continue;
                    }

                    if (builder.Length > 0)
                    {
                        builder.Append(' ');
                    }

                    builder.Append(sentence.Text);
                }

                combined = SentenceExplanation.NormalizeSpace(builder.ToString());
            }

            return new ParagraphExplanation(
                ReadString(root, "gist", "gist_en", "summary", "meaning"),
                ReadString(root, "situation", "context", "what_happens", "who_wants_what"),
                ReadChunks(root, combined),
                ReadCandidates(root, sentenceCount),
                ReadString(root, "notice", "what_to_notice", "takeaway"),
                ReadTranslations(root, sentenceCount));
        }

        private static IReadOnlyList<SentenceChunk> ReadChunks(JsonElement root, string combined)
        {
            var chunks = new List<SentenceChunk>();
            if (!TryGetArray(root, new[] { "chunks", "clauses", "breakdown", "phrases" }, out var array))
            {
                return chunks;
            }

            foreach (var item in array.EnumerateArray())
            {
                if (chunks.Count >= MaxChunks)
                {
                    break;
                }

                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var text = SentenceExplanation.NormalizeSpace(ReadString(item, "text", "chunk", "verbatim", "span", "phrase"));
                var plain = ReadString(item, "plain", "gloss", "meaning", "simple").Trim();
                if (text.Length == 0 || plain.Length == 0)
                {
                    continue;
                }

                if (combined.Length > 0)
                {
                    var verbatim = SentenceExplanation.FindVerbatim(combined, text);
                    if (verbatim == null)
                    {
                        continue; // invented words never reach the card
                    }

                    text = verbatim;
                }

                chunks.Add(new SentenceChunk(text, plain));
            }

            return chunks;
        }

        private static IReadOnlyList<ParagraphCandidate> ReadCandidates(JsonElement root, int sentenceCount)
        {
            var candidates = new List<ParagraphCandidate>();
            if (!TryGetArray(root, new[] { "candidate_sentences", "sentences", "key_sentences", "closer_look" }, out var array))
            {
                return candidates;
            }

            var seen = new HashSet<int>();
            foreach (var item in array.EnumerateArray())
            {
                if (candidates.Count >= MaxCandidates)
                {
                    break;
                }

                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var index = ReadInt(item, "index", "sentence", "number", "sentence_index");
                if (sentenceCount > 0 && (index < 1 || index > sentenceCount))
                {
                    continue;
                }

                if (index < 1 || !seen.Add(index))
                {
                    continue;
                }

                var why = ReadString(item, "why", "reason", "note").Trim();
                candidates.Add(new ParagraphCandidate(index, why));
            }

            return candidates;
        }

        private static IReadOnlyList<string> ReadTranslations(JsonElement root, int sentenceCount)
        {
            var translations = new List<string>();
            var limit = sentenceCount > 0 ? sentenceCount : 24;
            if (root.TryGetProperty("translation", out var translation) || root.TryGetProperty("translations", out translation))
            {
                if (translation.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in translation.EnumerateArray())
                    {
                        if (translations.Count >= limit)
                        {
                            break;
                        }

                        translations.Add(item.ValueKind == JsonValueKind.String ? (item.GetString() ?? string.Empty).Trim() : string.Empty);
                    }
                }
                else if (translation.ValueKind == JsonValueKind.String)
                {
                    var text = (translation.GetString() ?? string.Empty).Trim();
                    if (text.Length > 0)
                    {
                        translations.Add(text);
                    }
                }
            }

            // Trim trailing empty translations so a shorter array reads naturally.
            while (translations.Count > 0 && translations[translations.Count - 1].Length == 0)
            {
                translations.RemoveAt(translations.Count - 1);
            }

            return translations;
        }

        private static bool TryGetArray(JsonElement root, string[] names, out JsonElement array)
        {
            foreach (var name in names)
            {
                if (root.TryGetProperty(name, out array) && array.ValueKind == JsonValueKind.Array)
                {
                    return true;
                }
            }

            array = default;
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

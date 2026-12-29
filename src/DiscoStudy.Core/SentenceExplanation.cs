using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;

namespace DiscoStudy.Core
{
    /// <summary>One verbatim chunk of the sentence with its plain-English meaning.</summary>
    public sealed class SentenceChunk
    {
        public SentenceChunk(string text, string plain)
        {
            Text = text ?? string.Empty;
            Plain = plain ?? string.Empty;
        }

        /// <summary>Words copied from the sentence itself (validated as a substring before being kept).</summary>
        public string Text { get; }

        /// <summary>What this part means, in simple English.</summary>
        public string Plain { get; }
    }

    /// <summary>The teacher-like breakdown of one sentence shown on the sentence card.</summary>
    public sealed class SentenceExplanation
    {
        public const int MaxChunks = 4;

        public SentenceExplanation(
            string gist,
            IReadOnlyList<SentenceChunk> chunks,
            string tone,
            string grammar,
            string notice,
            string translation)
        {
            Gist = gist ?? string.Empty;
            Chunks = chunks ?? Array.Empty<SentenceChunk>();
            Tone = tone ?? string.Empty;
            Grammar = grammar ?? string.Empty;
            Notice = notice ?? string.Empty;
            Translation = translation ?? string.Empty;
        }

        /// <summary>The sentence's meaning in plain, simple English.</summary>
        public string Gist { get; }

        /// <summary>Chunk-by-chunk meaning, in order: verbatim text + plain gloss, at most <see cref="MaxChunks"/>.</summary>
        public IReadOnlyList<SentenceChunk> Chunks { get; }

        public string Tone { get; }

        /// <summary>One grammar point worth noticing.</summary>
        public string Grammar { get; }

        /// <summary>A single takeaway line.</summary>
        public string Notice { get; }

        /// <summary>The sentence translated into the target language.</summary>
        public string Translation { get; }

        public bool IsEmpty => Gist.Length == 0 && Translation.Length == 0 && Chunks.Count == 0 && Grammar.Length == 0 && Tone.Length == 0 && Notice.Length == 0;

        /// <summary>
        /// Parses the model's content; tolerates code fences and text around the JSON object.
        /// <c>chunks</c> items are <c>{"text": "verbatim words", "plain": "gloss"}</c>. When
        /// <paramref name="sentence"/> is given, a chunk whose <c>text</c> is not a whitespace-
        /// normalized, case-insensitive substring of the sentence is dropped (invented words never
        /// reach the card). At most <see cref="MaxChunks"/> chunks are kept.
        /// </summary>
        public static SentenceExplanation FromModelContent(string? content, string? sentence = null)
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                return new SentenceExplanation(string.Empty, Array.Empty<SentenceChunk>(), string.Empty, string.Empty, string.Empty, string.Empty);
            }

            var trimmed = content!.Trim();

            // Whole content as JSON: only an object carries the card fields. Valid JSON of
            // another kind (array, string, number, null) is rejected instead of being kept as gist.
            if (LlmExplanation.TryParse(trimmed, out var whole))
            {
                using (whole)
                {
                    return whole!.RootElement.ValueKind == JsonValueKind.Object
                        ? ReadRoot(whole.RootElement, sentence)
                        : new SentenceExplanation(string.Empty, Array.Empty<SentenceChunk>(), string.Empty, string.Empty, string.Empty, string.Empty);
                }
            }

            // Prose or a code fence around a JSON object: extract the outermost {...}.
            var start = trimmed.IndexOf('{');
            var end = trimmed.LastIndexOf('}');
            if (start >= 0 && end > start && LlmExplanation.TryParse(trimmed.Substring(start, end - start + 1), out var inner))
            {
                using (inner)
                {
                    if (inner!.RootElement.ValueKind == JsonValueKind.Object)
                    {
                        return ReadRoot(inner.RootElement, sentence);
                    }
                }
            }

            // Plain non-JSON text: keep it as the gist, as before.
            return new SentenceExplanation(trimmed, Array.Empty<SentenceChunk>(), string.Empty, string.Empty, string.Empty, string.Empty);
        }

        private static SentenceExplanation ReadRoot(JsonElement root, string? sentence)
        {
            return new SentenceExplanation(
                ReadString(root, "gist", "gist_en", "summary", "meaning"),
                ReadChunks(root, sentence),
                ReadString(root, "tone", "register"),
                ReadString(root, "grammar", "grammar_point", "grammar_note"),
                ReadString(root, "notice", "what_to_notice", "takeaway"),
                ReadString(root, "translation", "translation_here", "translation_target"));
        }

        private static IReadOnlyList<SentenceChunk> ReadChunks(JsonElement root, string? sentence)
        {
            var chunks = new List<SentenceChunk>();
            if (root.ValueKind != JsonValueKind.Object)
            {
                return chunks;
            }

            JsonElement array = default;
            var found = false;
            foreach (var name in new[] { "chunks", "clauses", "breakdown" })
            {
                if (root.TryGetProperty(name, out array) && array.ValueKind == JsonValueKind.Array)
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                return chunks;
            }

            var normalizedSentence = NormalizeSpace(sentence);
            foreach (var item in array.EnumerateArray())
            {
                if (chunks.Count >= MaxChunks)
                {
                    break;
                }

                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue; // only {"text", "plain"} objects are grounded chunks
                }

                var text = NormalizeSpace(ReadString(item, "text", "chunk", "verbatim", "span"));
                var plain = ReadString(item, "plain", "gloss", "meaning", "simple").Trim();
                if (text.Length == 0 || plain.Length == 0)
                {
                    continue;
                }

                if (normalizedSentence.Length > 0)
                {
                    // Grounded: the chunk must match whole words of the sentence (case-insensitive
                    // after whitespace normalisation). The sentence's own casing and punctuation
                    // are kept, so the card always quotes the original text verbatim.
                    var verbatim = FindVerbatim(normalizedSentence, text);
                    if (verbatim == null)
                    {
                        continue;
                    }

                    text = verbatim;
                }

                chunks.Add(new SentenceChunk(text, plain));
            }

            return chunks;
        }

        /// <summary>
        /// Finds <paramref name="text"/> inside <paramref name="sentence"/> as whole words (letters,
        /// digits and apostrophes count as word characters) and returns the sentence's own slice
        /// (original casing/punctuation). Returns null when there is no such match.
        /// </summary>
        internal static string? FindVerbatim(string sentence, string text)
        {
            var start = 0;
            while (start <= sentence.Length - text.Length)
            {
                var index = sentence.IndexOf(text, start, StringComparison.OrdinalIgnoreCase);
                if (index < 0)
                {
                    return null;
                }

                var beforeOk = index == 0 || !IsWordChar(sentence[index - 1]) || !IsWordChar(text[0]);
                var after = index + text.Length;
                var afterOk = after >= sentence.Length || !IsWordChar(sentence[after]) || !IsWordChar(text[text.Length - 1]);
                if (beforeOk && afterOk)
                {
                    return sentence.Substring(index, text.Length);
                }

                start = index + 1;
            }

            return null;
        }

        private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '\'' || c == '\u2019';

        /// <summary>Collapses whitespace runs to single spaces and trims, so line breaks in a sentence do not break matching.</summary>
        internal static string NormalizeSpace(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            var builder = new StringBuilder(text!.Length);
            var pendingSpace = false;
            foreach (var c in text.Trim())
            {
                if (char.IsWhiteSpace(c))
                {
                    pendingSpace = true;
                    continue;
                }

                if (pendingSpace && builder.Length > 0)
                {
                    builder.Append(' ');
                }

                pendingSpace = false;
                builder.Append(c);
            }

            return builder.ToString();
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

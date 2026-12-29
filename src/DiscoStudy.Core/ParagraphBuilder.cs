using System;
using System.Collections.Generic;
using System.Text;

namespace DiscoStudy.Core
{
    /// <summary>One sentence inside a paragraph card, numbered 1..N across the beat.</summary>
    public sealed class ParagraphSentence
    {
        public ParagraphSentence(int index, string text, string speaker, int entrySeq, DialogueLine entryLine, int sentenceIndexInEntry)
        {
            Index = index;
            Text = text ?? string.Empty;
            Speaker = speaker ?? string.Empty;
            EntrySeq = entrySeq;
            EntryLine = entryLine ?? throw new ArgumentNullException(nameof(entryLine));
            SentenceIndexInEntry = sentenceIndexInEntry;
        }

        /// <summary>1-based sentence number shown to the model and the reader.</summary>
        public int Index { get; }

        public string Text { get; }

        public string Speaker { get; }

        /// <summary>Seq of the transcript entry this sentence came from.</summary>
        public int EntrySeq { get; }

        public DialogueLine EntryLine { get; }

        /// <summary>0-based sentence index inside <see cref="EntryLine"/>.</summary>
        public int SentenceIndexInEntry { get; }
    }

    /// <summary>The dialogue beat that makes up a paragraph card: entries, flattened sentences, cache id.</summary>
    public sealed class ParagraphSnapshot
    {
        public ParagraphSnapshot(
            IReadOnlyList<ParagraphSentence> sentences,
            IReadOnlyList<TranscriptEntry> entries,
            string paragraphId,
            int wordCount,
            int targetSeq)
        {
            Sentences = sentences ?? Array.Empty<ParagraphSentence>();
            Entries = entries ?? Array.Empty<TranscriptEntry>();
            ParagraphId = paragraphId ?? string.Empty;
            WordCount = wordCount;
            TargetSeq = targetSeq;
        }

        public IReadOnlyList<ParagraphSentence> Sentences { get; }

        public IReadOnlyList<TranscriptEntry> Entries { get; }

        /// <summary>Member entry keys joined in order, e.g. "29:575-29:580" (never the text).</summary>
        public string ParagraphId { get; }

        public int WordCount { get; }

        public int TargetSeq { get; }

        /// <summary>The paragraph text with sentences joined by spaces (used for keyless translation).</summary>
        public string ParagraphText
        {
            get
            {
                var builder = new StringBuilder();
                foreach (var sentence in Sentences)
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

                return builder.ToString();
            }
        }
    }

    /// <summary>
    /// Builds a paragraph card's input from the rolling transcript: the beat ending at the
    /// target entry = at most 5 entries / 120 words since the player's last spoken (You) line.
    /// A one-entry beat is just that entry; beats under 25 words are refused with a short notice.
    /// </summary>
    public static class ParagraphBuilder
    {
        public const int MaxEntries = 5;
        public const int MaxWords = 120;
        public const int MinWords = 25;
        public const string TooShortReason = "Beat too short — tap a word";

        public static ParagraphSnapshot? Build(IReadOnlyList<TranscriptEntry>? transcript, int? targetSeq)
        {
            if (transcript == null || transcript.Count == 0)
            {
                return null;
            }

            var targetIndex = transcript.Count - 1;
            if (targetSeq.HasValue)
            {
                targetIndex = -1;
                for (var i = transcript.Count - 1; i >= 0; i--)
                {
                    if (transcript[i].Seq == targetSeq.Value)
                    {
                        targetIndex = i;
                        break;
                    }
                }

                if (targetIndex < 0)
                {
                    return null;
                }
            }

            var target = transcript[targetIndex];
            var picked = new List<TranscriptEntry>
            {
                target,
            };

            // A spoken "You" line is the player's choice: a paragraph ending at it is just that
            // line (and too short); otherwise walk back through the lines since the last "You".
            if (target.Kind != TranscriptEntryKind.You)
            {
                for (var i = targetIndex - 1; i >= 0 && picked.Count < MaxEntries; i--)
                {
                    var candidate = transcript[i];
                    if (candidate.ConversationId != target.ConversationId || candidate.Kind == TranscriptEntryKind.You)
                    {
                        break;
                    }

                    picked.Add(candidate);
                }
            }

            picked.Reverse();

            // Trim from the top until the word cap is met; never drop the target entry.
            var wordCount = CountWords(picked);
            while (picked.Count > 1 && wordCount > MaxWords)
            {
                wordCount -= CountWords(picked[0]);
                picked.RemoveAt(0);
            }

            var sentences = new List<ParagraphSentence>();
            var index = 1;
            foreach (var entry in picked)
            {
                var parts = SentenceSplitter.Split(entry.Line.Text);
                for (var s = 0; s < parts.Count; s++)
                {
                    sentences.Add(new ParagraphSentence(index++, parts[s], entry.Line.Speaker, entry.Seq, entry.Line, s));
                }
            }

            var id = new StringBuilder();
            foreach (var entry in picked)
            {
                if (id.Length > 0)
                {
                    id.Append('-');
                }

                id.Append(entry.ConversationId).Append(':').Append(entry.EntryId);
            }

            return new ParagraphSnapshot(sentences, picked, id.ToString(), wordCount, target.Seq);
        }

        /// <summary>Empty when the snapshot is eligible for a paragraph card; otherwise the top-row notice.</summary>
        public static string Reason(ParagraphSnapshot? snapshot)
        {
            if (snapshot == null)
            {
                return TooShortReason;
            }

            if (snapshot.Entries.Count == 0 || snapshot.WordCount < MinWords || snapshot.Sentences.Count == 0)
            {
                return TooShortReason;
            }

            return string.Empty;
        }

        public static bool IsEligible(ParagraphSnapshot? snapshot) => Reason(snapshot).Length == 0;

        private static int CountWords(IReadOnlyList<TranscriptEntry> entries)
        {
            var count = 0;
            foreach (var entry in entries)
            {
                count += CountWords(entry);
            }

            return count;
        }

        private static int CountWords(TranscriptEntry entry)
        {
            var count = 0;
            foreach (var _ in DialogueTokenizer.Words(entry.Line.Text))
            {
                count++;
            }

            return count;
        }
    }
}

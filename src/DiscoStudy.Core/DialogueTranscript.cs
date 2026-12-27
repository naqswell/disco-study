using System;
using System.Collections.Generic;

namespace DiscoStudy.Core
{
    public enum TranscriptEntryKind
    {
        /// <summary>An NPC line or a skill voice.</summary>
        Line,

        /// <summary>The player's own spoken reply (speaker "You").</summary>
        You,
    }

    /// <summary>One entry of the rolling dialogue transcript (the chat history of the panel).</summary>
    public sealed class TranscriptEntry
    {
        public TranscriptEntry(int seq, TranscriptEntryKind kind, DialogueLine line, int beatId, DateTime capturedAtLocal)
        {
            Seq = seq;
            Kind = kind;
            Line = line ?? throw new ArgumentNullException(nameof(line));
            BeatId = beatId;
            CapturedAtLocal = capturedAtLocal;
        }

        /// <summary>Monotonic identity inside the current transcript (restarts when it resets).</summary>
        public int Seq { get; }

        public TranscriptEntryKind Kind { get; }

        public DialogueLine Line { get; }

        /// <summary>Entries between two "You" replies share a beat.</summary>
        public int BeatId { get; }

        public DateTime CapturedAtLocal { get; }

        public int ConversationId => Line.ConversationId;

        public int EntryId => Line.EntryId;

        /// <summary>Stable cache key: conversation:entry (a line heard twice shares its cache).</summary>
        public string Key => Line.Key;
    }

    public enum TranscriptAppendResult
    {
        /// <summary>Empty text (root entries and other silent callbacks).</summary>
        Ignored,

        /// <summary>The same line arrived twice through the two hooks.</summary>
        Duplicate,

        /// <summary>A new entry was appended at the end.</summary>
        Appended,

        /// <summary>Same key as the last entry but different text: that entry was updated in place.</summary>
        Updated,
    }

    /// <summary>
    /// Append-only dialogue transcript with the dedupe rules for the two capture hooks:
    /// blank text is ignored; the same key as the last entry with the same text is a duplicate;
    /// the same key as the last entry with different text updates it in place; the same key among
    /// the last two entries is a duplicate; the same key further back is a real re-occurrence and
    /// appends a new entry. A new conversation resets the transcript; the oldest entries are
    /// dropped beyond <see cref="Capacity"/>.
    /// </summary>
    public sealed class DialogueTranscript
    {
        public const int DefaultCapacity = 60;

        private readonly List<TranscriptEntry> _entries = new List<TranscriptEntry>();
        private int _nextSeq = 1;
        private int _beatId = 1;
        private int _conversationId = -1;

        public DialogueTranscript(int capacity = DefaultCapacity)
        {
            Capacity = Math.Max(1, capacity);
        }

        public int Capacity { get; }

        public int ConversationId => _conversationId;

        public IReadOnlyList<TranscriptEntry> Entries => _entries;

        public TranscriptEntry? Last => _entries.Count > 0 ? _entries[_entries.Count - 1] : null;

        public TranscriptAppendResult Append(string? speaker, string? text, int conversationId, int entryId, DateTime capturedAtLocal, out TranscriptEntry? entry)
        {
            entry = null;
            if (string.IsNullOrWhiteSpace(text))
            {
                return TranscriptAppendResult.Ignored;
            }

            var trimmed = text!.Trim();
            var name = (speaker ?? string.Empty).Trim();

            if (_conversationId != conversationId)
            {
                Reset();
                _conversationId = conversationId;
            }

            var last = Last;
            if (last != null && last.ConversationId == conversationId && last.EntryId == entryId)
            {
                if (last.Line.Speaker == name && last.Line.Text == trimmed)
                {
                    entry = last;
                    return TranscriptAppendResult.Duplicate;
                }

                // The late hook carries the complete text for the same entry: update in place.
                var kind = IsPlayer(name) ? TranscriptEntryKind.You : TranscriptEntryKind.Line;
                var updated = new TranscriptEntry(last.Seq, kind, new DialogueLine(name, trimmed, conversationId, entryId), last.BeatId, capturedAtLocal);
                _entries[_entries.Count - 1] = updated;
                entry = updated;
                return TranscriptAppendResult.Updated;
            }

            // Same key among the last two entries: the other hook fired again for the same line.
            if (_entries.Count >= 2)
            {
                var secondLast = _entries[_entries.Count - 2];
                if (secondLast.ConversationId == conversationId && secondLast.EntryId == entryId)
                {
                    entry = secondLast;
                    return TranscriptAppendResult.Duplicate;
                }
            }

            var isYou = IsPlayer(name);
            var appended = new TranscriptEntry(
                _nextSeq++,
                isYou ? TranscriptEntryKind.You : TranscriptEntryKind.Line,
                new DialogueLine(name, trimmed, conversationId, entryId),
                _beatId,
                capturedAtLocal);
            _entries.Add(appended);

            // A "You" reply closes the current beat; following entries belong to the next one.
            if (isYou)
            {
                _beatId++;
            }

            while (_entries.Count > Capacity)
            {
                _entries.RemoveAt(0);
            }

            entry = appended;
            return TranscriptAppendResult.Appended;
        }

        /// <summary>Forgets everything (new game, scene teardown, tests).</summary>
        public void Reset()
        {
            _entries.Clear();
            _nextSeq = 1;
            _beatId = 1;
            _conversationId = -1;
        }

        public TranscriptEntry[] ToArray() => _entries.ToArray();

        private static bool IsPlayer(string speaker) => string.Equals(speaker, "You", StringComparison.OrdinalIgnoreCase);
    }
}

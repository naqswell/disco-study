using System;
using System.Collections.Generic;

namespace DiscoStudy.Core
{
    /// <summary>One reply option as captured from the game, before its line identity is assigned.</summary>
    public readonly struct CapturedReplyOption
    {
        public CapturedReplyOption(string? text, int conversationId, int entryId)
        {
            Text = text ?? string.Empty;
            ConversationId = conversationId;
            EntryId = entryId;
        }

        public string Text { get; }

        /// <summary>Destination conversation id (the entry the reply leads to), or -1 when unknown.</summary>
        public int ConversationId { get; }

        /// <summary>Destination entry id, or -1 when unknown.</summary>
        public int EntryId { get; }
    }

    /// <summary>
    /// Gives every reply option its own stable line key. In the Dialogue System a reply is
    /// identified by its destination entry, and several replies can lead to the same entry (or
    /// have no destination at all); those would collide in the explanation caches, the "same
    /// card" checks and transcript dedupe. The first option keeps its destination id; a later
    /// duplicate gets a unique negative synthetic id in the same conversation. Blank options are
    /// skipped, matching what the game draws.
    /// </summary>
    public static class ReplyOptionIdentity
    {
        /// <summary>Base of the synthetic negative entry ids (real dialogue entry ids are positive).</summary>
        public const int SyntheticEntryIdBase = -100000;

        public static IReadOnlyList<DialogueLine> AssignLines(IEnumerable<CapturedReplyOption>? options, string speaker = "You")
        {
            var lines = new List<DialogueLine>();
            if (options == null)
            {
                return lines;
            }

            var who = string.IsNullOrWhiteSpace(speaker) ? "You" : speaker;
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var option in options)
            {
                if (string.IsNullOrWhiteSpace(option.Text))
                {
                    continue;
                }

                var conversationId = option.ConversationId;
                var entryId = option.EntryId;
                var key = conversationId + ":" + entryId;
                if (!used.Add(key))
                {
                    var synthetic = SyntheticEntryIdBase - lines.Count;
                    while (!used.Add(conversationId + ":" + synthetic))
                    {
                        synthetic--;
                    }

                    entryId = synthetic;
                }

                lines.Add(new DialogueLine(who, option.Text.Trim(), conversationId, entryId));
            }

            return lines;
        }
    }
}

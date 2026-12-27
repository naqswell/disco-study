using System;
using System.Collections.Generic;
using PixelCrushers.DialogueSystem;

namespace DiscoStudy.Plugin
{
    /// <summary>One dialogue line as the game showed it.</summary>
    internal sealed class CapturedLine
    {
        internal CapturedLine(string speaker, string text, int conversationId, int entryId)
        {
            Speaker = speaker ?? string.Empty;
            Text = text ?? string.Empty;
            ConversationId = conversationId;
            EntryId = entryId;
        }

        internal string Speaker { get; }

        internal string Text { get; }

        internal int ConversationId { get; }

        internal int EntryId { get; }

        /// <summary>Stable identity of the line, used for caching.</summary>
        internal string Key => ConversationId + ":" + EntryId;
    }

    /// <summary>One reply the player can pick (the "You" options under the NPC line).</summary>
    internal sealed class CapturedOption
    {
        internal CapturedOption(string text, int conversationId, int entryId)
        {
            Text = text ?? string.Empty;
            ConversationId = conversationId;
            EntryId = entryId;
        }

        internal string Text { get; }

        internal int ConversationId { get; }

        internal int EntryId { get; }

        /// <summary>
        /// The reply treated as a line: speaker "You", the option text, and the destination
        /// entry (the entry that will be spoken if the player picks it).
        /// </summary>
        internal CapturedLine AsLine() => new CapturedLine("You", Text, ConversationId, EntryId);
    }

    /// <summary>
    /// Holds the latest spoken line and the player's current reply options, so the study panel
    /// can show both on demand.
    /// </summary>
    internal static class DialogueCapture
    {
        private static readonly object Gate = new object();
        private static CapturedLine? _current;
        private static CapturedOption[] _options = Array.Empty<CapturedOption>();

        internal static CapturedLine? Current
        {
            get
            {
                lock (Gate)
                {
                    return _current;
                }
            }
        }

        internal static CapturedOption[] Options
        {
            get
            {
                lock (Gate)
                {
                    return _options;
                }
            }
        }

        internal static void Set(string? speaker, string? text, int conversationId, int entryId)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return; // root entries and other silent callbacks
            }

            lock (Gate)
            {
                _current = new CapturedLine(speaker ?? string.Empty, text!.Trim(), conversationId, entryId);
            }
        }

        /// <summary>
        /// Reads the player's current reply options from the Dialogue System's conversation
        /// state (the same list the game draws on the right). Polled; safe to call often.
        /// </summary>
        internal static void PollOptions()
        {
            try
            {
                var state = DialogueManager.currentConversationState;
                var pc = state != null ? state.pcResponses : null;
                if (pc == null || pc.Length == 0)
                {
                    SetOptions(Array.Empty<CapturedOption>());
                    return;
                }

                var list = new List<CapturedOption>(pc.Length);
                for (var i = 0; i < pc.Length; i++)
                {
                    var response = pc[i];
                    if (response == null)
                    {
                        continue;
                    }

                    var formatted = response.formattedText;
                    var text = formatted != null ? formatted.text : null;
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        continue;
                    }

                    var destination = response.destinationEntry;
                    var conversationId = destination != null ? destination.conversationID : -1;
                    var entryId = destination != null ? destination.id : -1;
                    list.Add(new CapturedOption(text!.Trim(), conversationId, entryId));
                }

                SetOptions(list.ToArray());
            }
            catch (Exception)
            {
                // Capture must never break the game.
            }
        }

        private static void SetOptions(CapturedOption[] next)
        {
            lock (Gate)
            {
                if (_options.Length == next.Length)
                {
                    var same = true;
                    for (var i = 0; i < next.Length; i++)
                    {
                        if (_options[i].Text != next[i].Text || _options[i].EntryId != next[i].EntryId)
                        {
                            same = false;
                            break;
                        }
                    }

                    if (same)
                    {
                        return;
                    }
                }

                _options = next;
            }
        }
    }
}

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

    /// <summary>Holds the latest spoken line so the study panel can show it on demand.</summary>
    internal static class DialogueCapture
    {
        private static readonly object Gate = new object();
        private static CapturedLine? _current;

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
    }
}

using System.Collections.Generic;
using System;
namespace DiscoStudy.Core
{
    /// <summary>Pure state transitions for <see cref="StudyStore"/>.</summary>
    public static class StudyReducer
    {
        public static StudyState Reduce(StudyState state, StudyAction action)
        {
            switch (action)
            {
                case StudyAction.PanelOpened opened:
                    return state.With(
                        isOpen: true,
                        line: opened.Line,
                        options: opened.Options,
                        card: null,
                        lookupId: state.LookupId + 1);

                case StudyAction.PanelClosed _:
                    return state.With(
                        isOpen: false,
                        line: state.Line,
                        options: state.Options,
                        card: state.Card,
                        lookupId: state.LookupId + 1);

                case StudyAction.CaptureChanged changed:
                    if (!state.IsOpen)
                    {
                        return state;
                    }

                    var lineChanged = !SameLine(state.Line, changed.Line);
                    var optionsChanged = !SameOptions(state.Options, changed.Options);
                    if (!lineChanged && !optionsChanged)
                    {
                        return state;
                    }

                    // A new spoken line invalidates the open card (and any LLM request in flight);
                    // only the reply options changing keeps the card you are reading.
                    return state.With(
                        isOpen: true,
                        line: changed.Line,
                        options: changed.Options,
                        card: lineChanged ? null : state.Card,
                        lookupId: lineChanged ? state.LookupId + 1 : state.LookupId);

                case StudyAction.CardShown shown:
                    return shown.LookupId > state.LookupId
                        ? state.With(
                            isOpen: state.IsOpen,
                            line: state.Line,
                            options: state.Options,
                            card: shown.Card,
                            lookupId: shown.LookupId)
                        : state;

                case StudyAction.LlmUpdated updated:
                    return updated.LookupId == state.LookupId && state.Card != null
                        ? state.With(
                            isOpen: state.IsOpen,
                            line: state.Line,
                            options: state.Options,
                            card: state.Card.WithLlm(updated.Llm),
                            lookupId: state.LookupId)
                        : state;

                default:
                    return state;
            }
        }

        /// <summary>Value equality for the captured spoken line (null-safe).</summary>
        public static bool SameLine(DialogueLine? a, DialogueLine? b)
        {
            if (ReferenceEquals(a, b))
            {
                return true;
            }

            if (a == null || b == null)
            {
                return false;
            }

            return a.ConversationId == b.ConversationId &&
                   a.EntryId == b.EntryId &&
                   a.Text == b.Text &&
                   a.Speaker == b.Speaker;
        }

        /// <summary>Value equality for the reply option list.</summary>
        public static bool SameOptions(IReadOnlyList<DialogueLine> a, IReadOnlyList<DialogueLine> b)
        {
            if (ReferenceEquals(a, b))
            {
                return true;
            }

            if (a == null || b == null || a.Count != b.Count)
            {
                return false;
            }

            for (var i = 0; i < a.Count; i++)
            {
                if (!SameLine(a[i], b[i]))
                {
                    return false;
                }
            }

            return true;
        }
    }
}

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
    }
}

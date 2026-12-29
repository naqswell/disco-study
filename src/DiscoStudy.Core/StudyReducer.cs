using System.Collections.Generic;

namespace DiscoStudy.Core
{
    /// <summary>Pure state transitions for <see cref="StudyStore"/>.</summary>
    public static class StudyReducer
    {
        public static StudyState Reduce(StudyState state, StudyMsg msg)
        {
            switch (msg)
            {
                case StudyMsg.PanelOpened opened:
                    return new StudyState(
                        true,
                        opened.Line,
                        opened.Options,
                        null,
                        state.LookupId + 1,
                        opened.Transcript,
                        follow: true,
                        cardHeld: false,
                        unseen: 0,
                        cardAnchorSeq: null,
                        notice: string.Empty,
                        translationStreak: state.TranslationStreak);

                case StudyMsg.PanelClosed _:
                    // Hiding closes the card and invalidates lookups in flight; the transcript stays.
                    // The translations-in-a-row streak survives a close (e.g. opening the pause menu).
                    return state.With(
                        false,
                        state.Line,
                        state.Options,
                        null,
                        state.LookupId + 1,
                        state.Transcript,
                        follow: true,
                        cardHeld: false,
                        unseen: 0,
                        cardAnchorSeq: null,
                        notice: string.Empty,
                        translationStreak: state.TranslationStreak);

                case StudyMsg.CaptureChanged changed:
                    if (!state.IsOpen)
                    {
                        return state;
                    }

                    var lineChanged = !SameLine(state.Line, changed.Line);
                    var optionsChanged = !SameOptions(state.Options, changed.Options);
                    var transcript = changed.Transcript ?? state.Transcript;
                    var transcriptChanged = !ReferenceEquals(transcript, state.Transcript);
                    if (!lineChanged && !optionsChanged && !transcriptChanged)
                    {
                        return state;
                    }

                    // While following, new entries scroll into view and nothing is unseen.
                    // While browsing or holding a card, count the appended spoken entries for the pill.
                    var unseen = state.Follow ? 0 : state.Unseen + (transcriptChanged ? CountAppended(state.Transcript, transcript) : 0);

                    // A new line never clears the card or bumps LookupId: the card belongs to its entry.
                    // Keep the previous Options instance when nothing changed so the view does not
                    // rebuild an identical reply block on every spoken line.
                    return state.With(
                        true,
                        changed.Line,
                        optionsChanged ? changed.Options : state.Options,
                        state.Card,
                        state.LookupId,
                        transcript,
                        state.Follow,
                        state.CardHeld,
                        unseen,
                        state.CardAnchorSeq,
                        notice: lineChanged ? string.Empty : null);

                case StudyMsg.BrowseStarted _:
                    if (!state.IsOpen || (!state.Follow && !state.CardHeld))
                    {
                        return state;
                    }

                    // The reader scrolled by hand: stop following and release a card's hold.
                    return state.With(
                        state.IsOpen,
                        state.Line,
                        state.Options,
                        state.Card,
                        state.LookupId,
                        state.Transcript,
                        follow: false,
                        cardHeld: false,
                        state.Unseen,
                        state.CardAnchorSeq);

                case StudyMsg.FollowLatest _:
                    if (state.Follow && state.Unseen == 0)
                    {
                        return state;
                    }

                    return state.With(
                        state.IsOpen,
                        state.Line,
                        state.Options,
                        state.Card,
                        state.LookupId,
                        state.Transcript,
                        follow: true,
                        cardHeld: false,
                        0,
                        state.CardAnchorSeq);

                case StudyMsg.CardShown shown:
                    if (shown.LookupId <= state.LookupId)
                    {
                        return state;
                    }

                    // A word card replaced before reaching its translation breaks the
                    // "translations in a row" streak; sentence cards reveal everything at once and
                    // neither count toward nor reset the word-card streak.
                    var replacesUntranslatedWord = state.Card != null &&
                                                   state.Card.Scope == StudyCardScope.Word &&
                                                   !state.Card.TranslationRevealed &&
                                                   shown.Card.Scope == StudyCardScope.Word;
                    var shownStreak = replacesUntranslatedWord ? 0 : state.TranslationStreak;
                    return state.With(
                        state.IsOpen,
                        state.Line,
                        state.Options,
                        shown.Card,
                        shown.LookupId,
                        state.Transcript,
                        follow: false,
                        cardHeld: state.Follow || state.CardHeld,
                        state.Unseen,
                        shown.AnchorSeq,
                        notice: string.Empty,
                        translationStreak: shownStreak);

                case StudyMsg.CardRevealed revealed:
                    if (revealed.LookupId != state.LookupId || state.Card == null)
                    {
                        return state;
                    }

                    var revealedStreak = state.TranslationStreak;
                    if (revealed.Card.Scope == StudyCardScope.Word &&
                        !state.Card.TranslationRevealed && revealed.Card.TranslationRevealed)
                    {
                        revealedStreak++;
                    }

                    return state.With(
                        state.IsOpen,
                        state.Line,
                        state.Options,
                        revealed.Card,
                        state.LookupId,
                        state.Transcript,
                        state.Follow,
                        state.CardHeld,
                        state.Unseen,
                        state.CardAnchorSeq,
                        notice: string.Empty,
                        translationStreak: revealedStreak);

                case StudyMsg.NoticeShown notice:
                    return notice.Text.Length == 0
                        ? state
                        : state.With(
                            state.IsOpen,
                            state.Line,
                            state.Options,
                            state.Card,
                            state.LookupId,
                            state.Transcript,
                            state.Follow,
                            state.CardHeld,
                            state.Unseen,
                            state.CardAnchorSeq,
                            notice: notice.Text);

                case StudyMsg.LlmUpdated updated:
                    return updated.LookupId == state.LookupId && state.Card != null && state.Card.Scope == StudyCardScope.Word
                        ? state.With(
                            state.IsOpen,
                            state.Line,
                            state.Options,
                            state.Card.WithLlm(updated.Llm),
                            state.LookupId,
                            state.Transcript,
                            state.Follow,
                            state.CardHeld,
                            state.Unseen,
                            state.CardAnchorSeq)
                        : state;

                case StudyMsg.DictionaryUpdated updated:
                    return updated.LookupId == state.LookupId && state.Card != null && state.Card.Scope == StudyCardScope.Word
                        ? state.With(
                            state.IsOpen,
                            state.Line,
                            state.Options,
                            state.Card.WithDictionary(updated.Status, updated.Senses, updated.Lemma, updated.DictionaryName, updated.NameSkip),
                            state.LookupId,
                            state.Transcript,
                            state.Follow,
                            state.CardHeld,
                            state.Unseen,
                            state.CardAnchorSeq)
                        : state;

                case StudyMsg.SentenceUpdated updated:
                    return updated.LookupId == state.LookupId && state.Card != null && state.Card.Scope == StudyCardScope.Sentence
                        ? state.With(
                            state.IsOpen,
                            state.Line,
                            state.Options,
                            state.Card.WithSentence(updated.Status, updated.Info, updated.Error),
                            state.LookupId,
                            state.Transcript,
                            state.Follow,
                            state.CardHeld,
                            state.Unseen,
                            state.CardAnchorSeq)
                        : state;

                case StudyMsg.ParagraphUpdated updated:
                    return updated.LookupId == state.LookupId && state.Card != null && state.Card.Scope == StudyCardScope.Paragraph
                        ? state.With(
                            state.IsOpen,
                            state.Line,
                            state.Options,
                            state.Card.WithParagraph(updated.Status, updated.Info, updated.Error),
                            state.LookupId,
                            state.Transcript,
                            state.Follow,
                            state.CardHeld,
                            state.Unseen,
                            state.CardAnchorSeq)
                        : state;

                case StudyMsg.RepliesUpdated updated:
                    return updated.LookupId == state.LookupId && state.Card != null && state.Card.Scope == StudyCardScope.RepliesGroup
                        ? state.With(
                            state.IsOpen,
                            state.Line,
                            state.Options,
                            state.Card.WithReplies(updated.Status, updated.Info, updated.Error),
                            state.LookupId,
                            state.Transcript,
                            state.Follow,
                            state.CardHeld,
                            state.Unseen,
                            state.CardAnchorSeq)
                        : state;

                case StudyMsg.TranslationUpdated updated:
                    if (updated.LookupId != state.LookupId || state.Card == null)
                    {
                        return state;
                    }

                    // A successful keyless translation is the translation step of the card, so it
                    // also reveals the final depth and counts toward the translation streak.
                    var translatedCard = state.Card.WithTranslation(updated.Status, updated.Translation, updated.Error);
                    if (updated.Status == LlmStatus.Success)
                    {
                        translatedCard = translatedCard.WithReveal(translatedCard.FinalDepth);
                    }

                    var translationStreak = state.TranslationStreak;
                    if (state.Card.Scope == StudyCardScope.Word &&
                        !state.Card.TranslationRevealed && translatedCard.TranslationRevealed)
                    {
                        translationStreak++;
                    }

                    return state.With(
                        state.IsOpen,
                        state.Line,
                        state.Options,
                        translatedCard,
                        state.LookupId,
                        state.Transcript,
                        state.Follow,
                        state.CardHeld,
                        state.Unseen,
                        state.CardAnchorSeq,
                        translationStreak: translationStreak);

                case StudyMsg.HintShown hint:
                    return hint.LookupId == state.LookupId && state.Card != null
                        ? state.With(
                            state.IsOpen,
                            state.Line,
                            state.Options,
                            state.Card.WithHint(hint.Text),
                            state.LookupId,
                            state.Transcript,
                            state.Follow,
                            state.CardHeld,
                            state.Unseen,
                            state.CardAnchorSeq)
                        : state;

                case StudyMsg.CardSaved saved:
                    return saved.LookupId == state.LookupId && state.Card != null
                        ? state.With(
                            state.IsOpen,
                            state.Line,
                            state.Options,
                            state.Card.WithSave(saved.Saved, saved.Note),
                            state.LookupId,
                            state.Transcript,
                            state.Follow,
                            state.CardHeld,
                            state.Unseen,
                            state.CardAnchorSeq)
                        : state;

                case StudyMsg.CardDismissed _:
                    if (state.Card == null)
                    {
                        return state;
                    }

                    // Dismissing a card that was holding the view resumes following the newest line.
                    // A card dismissed before its translation breaks the translations-in-a-row streak.
                    var resumeFollow = state.CardHeld;
                    var dismissedStreak = state.Card.Scope == StudyCardScope.Word && !state.Card.TranslationRevealed
                        ? 0
                        : state.TranslationStreak;
                    return state.With(
                        state.IsOpen,
                        state.Line,
                        state.Options,
                        null,
                        state.LookupId + 1,
                        state.Transcript,
                        follow: resumeFollow || state.Follow,
                        cardHeld: false,
                        unseen: resumeFollow ? 0 : state.Unseen,
                        cardAnchorSeq: null,
                        notice: string.Empty,
                        translationStreak: dismissedStreak);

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

        /// <summary>Value equality for two transcript snapshots (order, identity and text).</summary>
        public static bool SameTranscript(IReadOnlyList<TranscriptEntry> a, IReadOnlyList<TranscriptEntry> b)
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
                if (a[i].Seq != b[i].Seq ||
                    a[i].ConversationId != b[i].ConversationId ||
                    a[i].EntryId != b[i].EntryId ||
                    a[i].Kind != b[i].Kind ||
                    a[i].Line.Speaker != b[i].Line.Speaker ||
                    a[i].Line.Text != b[i].Line.Text)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Number of entries in <paramref name="next"/> that were appended after
        /// <paramref name="previous"/> (a conversation reset counts everything in the new one).
        /// </summary>
        public static int CountAppended(IReadOnlyList<TranscriptEntry> previous, IReadOnlyList<TranscriptEntry> next)
        {
            if (next == null || next.Count == 0)
            {
                return 0;
            }

            if (previous == null || previous.Count == 0)
            {
                return next.Count;
            }

            var last = previous[previous.Count - 1];
            if (next[0].ConversationId != last.ConversationId)
            {
                return next.Count; // the conversation changed: everything is new
            }

            // If the previous last entry is not in the new snapshot at all, the transcript was
            // reset inside the same conversation (Seq restarts at 1): everything in it is new.
            var overlaps = false;
            for (var i = 0; i < next.Count; i++)
            {
                if (next[i].ConversationId == last.ConversationId && next[i].Seq == last.Seq)
                {
                    overlaps = true;
                    break;
                }
            }

            if (!overlaps)
            {
                return next.Count;
            }

            var appended = 0;
            for (var i = next.Count - 1; i >= 0; i--)
            {
                var entry = next[i];
                if (entry.ConversationId == last.ConversationId && entry.Seq <= last.Seq)
                {
                    break;
                }

                appended++;
            }

            return appended;
        }
    }
}

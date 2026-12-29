using System;
using System.Collections.Generic;

namespace DiscoStudy.Core
{
    /// <summary>One dialogue line (an NPC line or one of the player's reply options).</summary>
    public sealed class DialogueLine
    {
        public DialogueLine(string? speaker, string? text, int conversationId, int entryId)
        {
            Speaker = speaker ?? string.Empty;
            Text = text ?? string.Empty;
            ConversationId = conversationId;
            EntryId = entryId;
        }

        public string Speaker { get; }

        public string Text { get; }

        public int ConversationId { get; }

        public int EntryId { get; }

        /// <summary>Stable identity of the line, used for caching.</summary>
        public string Key => ConversationId + ":" + EntryId;
    }

    public enum WordNetStatus
    {
        /// <summary>The dictionary is loaded and has senses for the word.</summary>
        Found,

        /// <summary>The dictionary is loaded but has no entry for the word.</summary>
        NotFound,

        /// <summary>The dictionary was not loaded.</summary>
        Unavailable,

        /// <summary>The English WordNet dictionary does not apply to the language being learned.</summary>
        NotAvailableForLanguage,

        /// <summary>The keyless online free dictionary lookup is in flight.</summary>
        Loading,

        /// <summary>The keyless online free dictionary request failed (offline / rate-limited / timeout).</summary>
        Failed,
    }

    public enum LlmStatus
    {
        /// <summary>Not asked yet: the card opens before any AI call; the first call happens on reveal.</summary>
        NotFetched,

        Loading,
        Success,
        Cached,
        NotConfigured,
        NotInitialised,
        Error,
    }

    /// <summary>The LLM part of the card: not asked yet, loading, an answer, or why there is none.</summary>
    public sealed class LlmCard
    {
        private LlmCard(LlmStatus status, LlmExplanation? explanation, string errorMessage)
        {
            Status = status;
            Explanation = explanation;
            ErrorMessage = errorMessage;
        }

        public LlmStatus Status { get; }

        /// <summary>The answer for <see cref="LlmStatus.Success"/> and <see cref="LlmStatus.Cached"/>.</summary>
        public LlmExplanation? Explanation { get; }

        public string ErrorMessage { get; }

        public static LlmCard NotFetched() => new LlmCard(LlmStatus.NotFetched, null, string.Empty);

        public static LlmCard Loading() => new LlmCard(LlmStatus.Loading, null, string.Empty);

        public static LlmCard Success(LlmExplanation explanation) =>
            new LlmCard(LlmStatus.Success, explanation ?? throw new ArgumentNullException(nameof(explanation)), string.Empty);

        public static LlmCard Cached(LlmExplanation explanation) =>
            new LlmCard(LlmStatus.Cached, explanation ?? throw new ArgumentNullException(nameof(explanation)), string.Empty);

        public static LlmCard NotConfigured() => new LlmCard(LlmStatus.NotConfigured, null, string.Empty);

        public static LlmCard NotInitialised() => new LlmCard(LlmStatus.NotInitialised, null, string.Empty);

        public static LlmCard Error(string message) => new LlmCard(LlmStatus.Error, null, message ?? string.Empty);

        /// <summary>True when an answer (fresh or cached) is attached to the card, whether or not it is revealed yet.</summary>
        public bool HasAnswer => (Status == LlmStatus.Success || Status == LlmStatus.Cached) && Explanation != null;
    }

    public enum StudyCardScope
    {
        Word,
        Sentence,
        Paragraph,
        RepliesGroup,
    }

    /// <summary>
    /// The lookup card: either a word/phrase lookup (dictionary senses plus the gated AI ladder)
    /// or a sentence card (the teacher-like breakdown of one sentence from the log).
    /// </summary>
    public sealed class StudyCard
    {
        private StudyCard(
            StudyCardScope scope,
            DialogueLine line,
            string word,
            string normalizedWord,
            string lemma,
            WordNetStatus wordNetStatus,
            IReadOnlyList<WordNetSense> senses,
            LlmCard llm,
            string sentence,
            int sentenceIndex,
            int sentenceCount,
            SentenceExplanation? sentenceInfo,
            LlmStatus? sentenceStatus,
            string errorMessage,
            string? translation,
            LlmStatus? translationStatus,
            string translationError,
            string actionHint,
            bool saved,
            string saveNote,
            int revealDepth,
            bool replyOption,
            bool nameSkip,
            string sentenceContext,
            ParagraphExplanation? paragraphInfo,
            LlmStatus? paragraphStatus,
            IReadOnlyList<ParagraphSentence>? paragraphSentences,
            RepliesGroupExplanation? repliesInfo,
            LlmStatus? repliesStatus,
            IReadOnlyList<DialogueLine>? repliesLines,
            string dictionaryName)
        {
            Scope = scope;
            Line = line ?? throw new ArgumentNullException(nameof(line));
            Word = word ?? string.Empty;
            NormalizedWord = normalizedWord ?? string.Empty;
            Lemma = lemma ?? string.Empty;
            WordNetStatus = wordNetStatus;
            Senses = senses ?? Array.Empty<WordNetSense>();
            DictionaryName = dictionaryName ?? string.Empty;
            Llm = llm ?? throw new ArgumentNullException(nameof(llm));
            Sentence = sentence ?? string.Empty;
            SentenceIndex = sentenceIndex;
            SentenceCount = Math.Max(1, sentenceCount);
            SentenceInfo = sentenceInfo;
            SentenceStatus = sentenceStatus;
            ErrorMessage = errorMessage ?? string.Empty;
            Translation = translation ?? string.Empty;
            TranslationStatus = translationStatus;
            TranslationError = translationError ?? string.Empty;
            ActionHint = actionHint ?? string.Empty;
            Saved = saved;
            SaveNote = saveNote ?? string.Empty;
            RevealDepth = revealDepth;
            IsReplyOption = replyOption;
            NameSkip = nameSkip;
            SentenceContext = sentenceContext ?? string.Empty;
            ParagraphInfo = paragraphInfo;
            ParagraphStatus = paragraphStatus;
            ParagraphSentences = paragraphSentences ?? Array.Empty<ParagraphSentence>();
            RepliesInfo = repliesInfo;
            RepliesStatus = repliesStatus;
            RepliesLines = repliesLines ?? Array.Empty<DialogueLine>();
        }

        public StudyCard(
            DialogueLine line,
            string word,
            string normalizedWord,
            string lemma,
            WordNetStatus wordNetStatus,
            IReadOnlyList<WordNetSense> senses,
            LlmCard llm,
            bool saved = false,
            int revealDepth = 1,
            bool replyOption = false,
            bool nameSkip = false,
            string dictionaryName = "")
            : this(StudyCardScope.Word, line, word, normalizedWord, lemma, wordNetStatus, senses, llm, string.Empty, 0, 1, null, null, string.Empty, string.Empty, null, string.Empty, string.Empty, saved, string.Empty, revealDepth, replyOption, nameSkip, string.Empty, null, null, null, null, null, null, dictionaryName)
        {
        }

        public StudyCardScope Scope { get; }

        public DialogueLine Line { get; }

        /// <summary>The raw token that was tapped (word scope).</summary>
        public string Word { get; }

        public string NormalizedWord { get; }

        public string Lemma { get; }

        public WordNetStatus WordNetStatus { get; }

        public IReadOnlyList<WordNetSense> Senses { get; }

        /// <summary>Display name of the dictionary that supplied the senses (e.g. "WordNet", a pack name, "Free web dictionary"); empty when none.</summary>
        public string DictionaryName { get; }

        public LlmCard Llm { get; }

        /// <summary>The sentence shown by a sentence card.</summary>
        public string Sentence { get; }

        /// <summary>Index of the sentence inside its line (for cycling with the S key).</summary>
        public int SentenceIndex { get; }

        public int SentenceCount { get; }

        public SentenceExplanation? SentenceInfo { get; }

        public LlmStatus? SentenceStatus { get; }

        public string ErrorMessage { get; }

        /// <summary>Plain translation of the line (word card) or sentence (sentence card).</summary>
        public string Translation { get; }

        /// <summary>Null until a translation was requested; then Loading / Success / Error.</summary>
        public LlmStatus? TranslationStatus { get; }

        public string TranslationError { get; }

        /// <summary>A short UI hint shown under the action chips (e.g. "needs an API key").</summary>
        public string ActionHint { get; }

        /// <summary>True when this word/phrase in this line is already in the local word list.</summary>
        public bool Saved { get; }

        /// <summary>Short line shown after a save attempt (tray, duplicate, session limit).</summary>
        public string SaveNote { get; }

        /// <summary>
        /// How far the reader has revealed the card. Word cards: 1 = dictionary senses only (after a
        /// tap), 2 = + simpler rephrase, 3 = + meaning in the target language, 4 = + translation.
        /// Sentence cards: 0 = attempt only, 1 = + gist + chunks, 2 = + what to notice, 3 = + translation.
        /// </summary>
        public int RevealDepth { get; }

        /// <summary>True when the line is one of the player's reply options (not yet chosen).</summary>
        public bool IsReplyOption { get; }

        /// <summary>True for a capitalised single word with no dictionary entry (or no free web entry): "Name or made-up word — skip", no AI call.</summary>
        public bool NameSkip { get; }

        /// <summary>The sentence right before this one in the same entry (passed to the LLM as Context, never explained).</summary>
        public string SentenceContext { get; }

        /// <summary>Paragraph card breakdown (gist, situation, chunks, candidates, notice, per-sentence translations).</summary>
        public ParagraphExplanation? ParagraphInfo { get; }

        /// <summary>Null for non-paragraph cards; then Loading / Success / Cached / NotConfigured / NotInitialised / Error.</summary>
        public LlmStatus? ParagraphStatus { get; }

        /// <summary>Numbered sentences of the paragraph card (source for the prompt and candidate drill-down).</summary>
        public IReadOnlyList<ParagraphSentence> ParagraphSentences { get; }

        /// <summary>Replies-group card analysis (each option's plain meaning + tone, difference, notice).</summary>
        public RepliesGroupExplanation? RepliesInfo { get; }

        /// <summary>Null for non-replies-group cards; then Loading / Success / Cached / NotConfigured / NotInitialised / Error.</summary>
        public LlmStatus? RepliesStatus { get; }

        /// <summary>The reply options analysed by a replies-group card (snapshot at request time).</summary>
        public IReadOnlyList<DialogueLine> RepliesLines { get; }

        /// <summary>True once the translation of this card is on screen.</summary>
        public bool TranslationRevealed =>
            Scope == StudyCardScope.Word || Scope == StudyCardScope.Sentence || Scope == StudyCardScope.Paragraph
                ? RevealDepth >= FinalDepth
                : false;

        /// <summary>The depth at which the translation step is revealed for this scope.</summary>
        public int FinalDepth =>
            Scope == StudyCardScope.Word ? 4
            : Scope == StudyCardScope.Sentence ? 3
            : Scope == StudyCardScope.Paragraph ? 2
            : 1;

        /// <summary>Only word/phrase and sentence cards can be saved to the Anki list (paragraphs/replies are lookup-only).</summary>
        public bool CanBeSaved => Scope == StudyCardScope.Word || Scope == StudyCardScope.Sentence;

        public static StudyCard CreateSentence(
            DialogueLine line,
            string sentence,
            int index,
            int count,
            LlmStatus status,
            SentenceExplanation? info = null,
            string errorMessage = "",
            int revealDepth = 0,
            bool replyOption = false,
            string context = "",
            bool saved = false)
        {
            return new StudyCard(
                StudyCardScope.Sentence,
                line,
                string.Empty,
                string.Empty,
                string.Empty,
                WordNetStatus.NotFound,
                Array.Empty<WordNetSense>(),
                LlmCard.NotInitialised(),
                sentence,
                index,
                count,
                info,
                status,
                errorMessage,
                string.Empty,
                null,
                string.Empty,
                string.Empty,
                saved,
                string.Empty,
                revealDepth,
                replyOption,
                false,
                context,
                null,
                null,
                null,
                null,
                null,
                null,
                string.Empty);
        }

        /// <summary>A paragraph card (dialogue beat): opens at depth 1 with its explanation shown; depth 2 reveals the translation.</summary>
        public static StudyCard CreateParagraph(
            DialogueLine line,
            IReadOnlyList<ParagraphSentence> sentences,
            LlmStatus status,
            ParagraphExplanation? info = null,
            string errorMessage = "",
            int revealDepth = 1)
        {
            var list = sentences ?? Array.Empty<ParagraphSentence>();
            return new StudyCard(
                StudyCardScope.Paragraph,
                line,
                string.Empty,
                string.Empty,
                string.Empty,
                WordNetStatus.NotFound,
                Array.Empty<WordNetSense>(),
                LlmCard.NotInitialised(),
                string.Empty,
                0,
                Math.Max(1, list.Count),
                null,
                null,
                errorMessage,
                string.Empty,
                null,
                string.Empty,
                string.Empty,
                false,
                string.Empty,
                revealDepth,
                false,
                false,
                string.Empty,
                info,
                status,
                list,
                null,
                null,
                Array.Empty<DialogueLine>(),
                string.Empty);
        }

        /// <summary>A replies-group card: all reply options analysed at once, never saved, no translation.</summary>
        public static StudyCard CreateRepliesGroup(
            DialogueLine? line,
            IReadOnlyList<DialogueLine> options,
            LlmStatus status,
            RepliesGroupExplanation? info = null,
            string errorMessage = "")
        {
            var list = options ?? Array.Empty<DialogueLine>();
            var cardLine = line ?? (list.Count > 0 ? list[0] : new DialogueLine("You", string.Empty, -1, -1));
            return new StudyCard(
                StudyCardScope.RepliesGroup,
                cardLine,
                string.Empty,
                string.Empty,
                string.Empty,
                WordNetStatus.NotFound,
                Array.Empty<WordNetSense>(),
                LlmCard.NotInitialised(),
                string.Empty,
                0,
                1,
                null,
                null,
                errorMessage,
                string.Empty,
                null,
                string.Empty,
                string.Empty,
                false,
                string.Empty,
                1,
                false,
                false,
                string.Empty,
                null,
                null,
                null,
                info,
                status,
                list,
                string.Empty);
        }

        /// <summary>Updates the dictionary part of a word card after the async free-dictionary lookup; everything else is kept.</summary>
        public StudyCard WithDictionary(WordNetStatus status, IReadOnlyList<WordNetSense> senses, string lemma, string dictionaryName, bool nameSkip = false) =>
            new StudyCard(Scope, Line, Word, NormalizedWord, lemma ?? Lemma, status, senses ?? Array.Empty<WordNetSense>(), Llm, Sentence, SentenceIndex, SentenceCount, SentenceInfo, SentenceStatus, ErrorMessage, Translation, TranslationStatus, TranslationError, ActionHint, Saved, SaveNote, RevealDepth, IsReplyOption, nameSkip, SentenceContext, ParagraphInfo, ParagraphStatus, ParagraphSentences, RepliesInfo, RepliesStatus, RepliesLines, dictionaryName ?? string.Empty);

        public StudyCard WithLlm(LlmCard llm) =>
            new StudyCard(Scope, Line, Word, NormalizedWord, Lemma, WordNetStatus, Senses, llm, Sentence, SentenceIndex, SentenceCount, SentenceInfo, SentenceStatus, ErrorMessage, Translation, TranslationStatus, TranslationError, ActionHint, Saved, SaveNote, RevealDepth, IsReplyOption, NameSkip, SentenceContext, ParagraphInfo, ParagraphStatus, ParagraphSentences, RepliesInfo, RepliesStatus, RepliesLines, DictionaryName);

        public StudyCard WithSentence(LlmStatus status, SentenceExplanation? info, string errorMessage) =>
            new StudyCard(Scope, Line, Word, NormalizedWord, Lemma, WordNetStatus, Senses, Llm, Sentence, SentenceIndex, SentenceCount, info, status, errorMessage, Translation, TranslationStatus, TranslationError, ActionHint, Saved, SaveNote, RevealDepth, IsReplyOption, NameSkip, SentenceContext, ParagraphInfo, ParagraphStatus, ParagraphSentences, RepliesInfo, RepliesStatus, RepliesLines, DictionaryName);

        public StudyCard WithParagraph(LlmStatus status, ParagraphExplanation? info, string errorMessage) =>
            new StudyCard(Scope, Line, Word, NormalizedWord, Lemma, WordNetStatus, Senses, Llm, Sentence, SentenceIndex, SentenceCount, SentenceInfo, SentenceStatus, errorMessage, Translation, TranslationStatus, TranslationError, ActionHint, Saved, SaveNote, RevealDepth, IsReplyOption, NameSkip, SentenceContext, info, status, ParagraphSentences, RepliesInfo, RepliesStatus, RepliesLines, DictionaryName);

        public StudyCard WithReplies(LlmStatus status, RepliesGroupExplanation? info, string errorMessage) =>
            new StudyCard(Scope, Line, Word, NormalizedWord, Lemma, WordNetStatus, Senses, Llm, Sentence, SentenceIndex, SentenceCount, SentenceInfo, SentenceStatus, ErrorMessage, Translation, TranslationStatus, TranslationError, ActionHint, Saved, SaveNote, RevealDepth, IsReplyOption, NameSkip, SentenceContext, ParagraphInfo, ParagraphStatus, ParagraphSentences, info, status, RepliesLines, DictionaryName);

        public StudyCard WithTranslation(LlmStatus status, string? translation, string? errorMessage) =>
            new StudyCard(Scope, Line, Word, NormalizedWord, Lemma, WordNetStatus, Senses, Llm, Sentence, SentenceIndex, SentenceCount, SentenceInfo, SentenceStatus, ErrorMessage, translation ?? string.Empty, status, errorMessage ?? string.Empty, ActionHint, Saved, SaveNote, RevealDepth, IsReplyOption, NameSkip, SentenceContext, ParagraphInfo, ParagraphStatus, ParagraphSentences, RepliesInfo, RepliesStatus, RepliesLines, DictionaryName);

        public StudyCard WithHint(string? hint) =>
            new StudyCard(Scope, Line, Word, NormalizedWord, Lemma, WordNetStatus, Senses, Llm, Sentence, SentenceIndex, SentenceCount, SentenceInfo, SentenceStatus, ErrorMessage, Translation, TranslationStatus, TranslationError, hint ?? string.Empty, Saved, SaveNote, RevealDepth, IsReplyOption, NameSkip, SentenceContext, ParagraphInfo, ParagraphStatus, ParagraphSentences, RepliesInfo, RepliesStatus, RepliesLines, DictionaryName);

        /// <summary>After a save attempt: keeps the saved flag once set and replaces the save note.</summary>
        public StudyCard WithSave(bool saved, string? note) =>
            new StudyCard(Scope, Line, Word, NormalizedWord, Lemma, WordNetStatus, Senses, Llm, Sentence, SentenceIndex, SentenceCount, SentenceInfo, SentenceStatus, ErrorMessage, Translation, TranslationStatus, TranslationError, ActionHint, Saved || saved, note ?? string.Empty, RevealDepth, IsReplyOption, NameSkip, SentenceContext, ParagraphInfo, ParagraphStatus, ParagraphSentences, RepliesInfo, RepliesStatus, RepliesLines, DictionaryName);

        /// <summary>Moves the reveal depth (clamped to 0..<see cref="FinalDepth"/>); everything else is kept.</summary>
        public StudyCard WithReveal(int depth) =>
            new StudyCard(Scope, Line, Word, NormalizedWord, Lemma, WordNetStatus, Senses, Llm, Sentence, SentenceIndex, SentenceCount, SentenceInfo, SentenceStatus, ErrorMessage, Translation, TranslationStatus, TranslationError, ActionHint, Saved, SaveNote, Math.Max(0, Math.Min(FinalDepth, depth)), IsReplyOption, NameSkip, SentenceContext, ParagraphInfo, ParagraphStatus, ParagraphSentences, RepliesInfo, RepliesStatus, RepliesLines, DictionaryName);
    }

    /// <summary>Everything the study panel renders. Immutable: each action produces a new state.</summary>
    public sealed class StudyState
    {
        public StudyState(
            bool isOpen,
            DialogueLine? line,
            IReadOnlyList<DialogueLine> options,
            StudyCard? card,
            int lookupId,
            IReadOnlyList<TranscriptEntry>? transcript = null,
            bool follow = true,
            bool cardHeld = false,
            int unseen = 0,
            int? cardAnchorSeq = null,
            string? notice = null,
            int translationStreak = 0)
        {
            IsOpen = isOpen;
            Line = line;
            Options = options ?? Array.Empty<DialogueLine>();
            Card = card;
            LookupId = lookupId;
            Transcript = transcript ?? Array.Empty<TranscriptEntry>();
            Follow = follow;
            CardHeld = cardHeld;
            Unseen = unseen;
            CardAnchorSeq = cardAnchorSeq;
            Notice = notice ?? string.Empty;
            TranslationStreak = translationStreak;
        }

        public static StudyState Initial { get; } =
            new StudyState(false, null, Array.Empty<DialogueLine>(), null, 0);

        public bool IsOpen { get; }

        /// <summary>The newest spoken line, or null if nothing was captured yet.</summary>
        public DialogueLine? Line { get; }

        /// <summary>The player's current reply options, each treated as a line.</summary>
        public IReadOnlyList<DialogueLine> Options { get; }

        /// <summary>The open word / sentence card, or null when the card is cleared.</summary>
        public StudyCard? Card { get; }

        /// <summary>
        /// Generation of the current lookup. Bumped on open/close and on every word tap or card
        /// dismissal, so late LLM results for an older lookup can be ignored. New spoken lines do
        /// NOT bump it: a card belongs to its entry and survives new lines.
        /// </summary>
        public int LookupId { get; }

        /// <summary>The rolling chat transcript of the current conversation, oldest first.</summary>
        public IReadOnlyList<TranscriptEntry> Transcript { get; }

        /// <summary>
        /// True while the view follows the newest entry. Scrolling up, opening a card or holding
        /// a card pauses following; the jump pill / End / reaching the bottom resumes it.
        /// </summary>
        public bool Follow { get; }

        /// <summary>True while a card opened from the bottom is holding the view (not scrolled by hand).</summary>
        public bool CardHeld { get; }

        /// <summary>Entries appended while the reader was not following (drives the jump pill).</summary>
        public int Unseen { get; }

        /// <summary>Seq of the transcript entry the open card was opened from (when known).</summary>
        public int? CardAnchorSeq { get; }

        /// <summary>Short footer message, e.g. "Too short — tap a word" when a sentence card was refused.</summary>
        public string Notice { get; }

        /// <summary>How many cards in a row reached the translation; 3+ shows one line of advice.</summary>
        public int TranslationStreak { get; }

        /// <summary>True when the third (or later) consecutive translation just got revealed.</summary>
        public bool ShowTranslationAdvice => TranslationStreak >= 3 && Card != null && Card.TranslationRevealed;

        public StudyState With(
            bool isOpen,
            DialogueLine? line,
            IReadOnlyList<DialogueLine> options,
            StudyCard? card,
            int lookupId,
            IReadOnlyList<TranscriptEntry>? transcript = null,
            bool follow = true,
            bool cardHeld = false,
            int unseen = 0,
            int? cardAnchorSeq = null,
            string? notice = null,
            int? translationStreak = null) =>
            new StudyState(isOpen, line, options, card, lookupId, transcript, follow, cardHeld, unseen, cardAnchorSeq, notice ?? Notice, translationStreak ?? TranslationStreak);
    }
}

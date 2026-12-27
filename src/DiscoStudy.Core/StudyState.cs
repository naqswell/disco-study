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
    }

    public enum LlmStatus
    {
        Loading,
        Success,
        Cached,
        NotConfigured,
        NotInitialised,
        Error,
    }

    /// <summary>The LLM part of the card: loading, an answer, or why there is none.</summary>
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

        public static LlmCard Loading() => new LlmCard(LlmStatus.Loading, null, string.Empty);

        public static LlmCard Success(LlmExplanation explanation) =>
            new LlmCard(LlmStatus.Success, explanation ?? throw new ArgumentNullException(nameof(explanation)), string.Empty);

        public static LlmCard Cached(LlmExplanation explanation) =>
            new LlmCard(LlmStatus.Cached, explanation ?? throw new ArgumentNullException(nameof(explanation)), string.Empty);

        public static LlmCard NotConfigured() => new LlmCard(LlmStatus.NotConfigured, null, string.Empty);

        public static LlmCard NotInitialised() => new LlmCard(LlmStatus.NotInitialised, null, string.Empty);

        public static LlmCard Error(string message) => new LlmCard(LlmStatus.Error, null, message ?? string.Empty);
    }

    /// <summary>The lookup card for one tapped word: WordNet senses plus the LLM answer state.</summary>
    public sealed class StudyCard
    {
        public StudyCard(
            DialogueLine line,
            string word,
            string normalizedWord,
            string lemma,
            WordNetStatus wordNetStatus,
            IReadOnlyList<WordNetSense> senses,
            LlmCard llm)
        {
            Line = line ?? throw new ArgumentNullException(nameof(line));
            Word = word ?? string.Empty;
            NormalizedWord = normalizedWord ?? string.Empty;
            Lemma = lemma ?? string.Empty;
            WordNetStatus = wordNetStatus;
            Senses = senses ?? Array.Empty<WordNetSense>();
            Llm = llm ?? throw new ArgumentNullException(nameof(llm));
        }

        public DialogueLine Line { get; }

        /// <summary>The raw token that was tapped.</summary>
        public string Word { get; }

        public string NormalizedWord { get; }

        public string Lemma { get; }

        public WordNetStatus WordNetStatus { get; }

        public IReadOnlyList<WordNetSense> Senses { get; }

        public LlmCard Llm { get; }

        public StudyCard WithLlm(LlmCard llm) =>
            new StudyCard(Line, Word, NormalizedWord, Lemma, WordNetStatus, Senses, llm);
    }

    /// <summary>Everything the study panel renders. Immutable: each action produces a new state.</summary>
    public sealed class StudyState
    {
        public StudyState(bool isOpen, DialogueLine? line, IReadOnlyList<DialogueLine> options, StudyCard? card, int lookupId)
        {
            IsOpen = isOpen;
            Line = line;
            Options = options ?? Array.Empty<DialogueLine>();
            Card = card;
            LookupId = lookupId;
        }

        public static StudyState Initial { get; } =
            new StudyState(false, null, Array.Empty<DialogueLine>(), null, 0);

        public bool IsOpen { get; }

        /// <summary>The current spoken line, or null if nothing was captured yet.</summary>
        public DialogueLine? Line { get; }

        /// <summary>The player's current reply options, each treated as a line.</summary>
        public IReadOnlyList<DialogueLine> Options { get; }

        /// <summary>The open word card, or null when the card is cleared.</summary>
        public StudyCard? Card { get; }

        /// <summary>
        /// Generation of the current lookup. Bumped when the panel opens or closes and on every
        /// word tap, so late LLM results for an older lookup can be ignored.
        /// </summary>
        public int LookupId { get; }

        public StudyState With(bool isOpen, DialogueLine? line, IReadOnlyList<DialogueLine> options, StudyCard? card, int lookupId) =>
            new StudyState(isOpen, line, options, card, lookupId);
    }
}

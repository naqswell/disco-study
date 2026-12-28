using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DiscoStudy.Core.Mvi;

namespace DiscoStudy.Core
{
    /// <summary>Thin seam over the LLM client, so the store can be tested without the network.</summary>
    public interface IExplainer
    {
        Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, CancellationToken cancellationToken = default);

        /// <summary>Teacher-like breakdown of one sentence (sentence card, S key).</summary>
        Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, CancellationToken cancellationToken = default);
    }

    /// <summary>Game-free dependencies of the study store, wired once by the plugin.</summary>
    public sealed class StudyDependencies
    {
        public StudyDependencies(
            LlmSettings settings,
            WordNetDictionary? dictionary = null,
            ExplanationCache? cache = null,
            IExplainer? explainer = null,
            string configFilePath = "",
            SentenceCache? sentenceCache = null,
            ITranslator? translator = null,
            WordStore? savedWords = null,
            bool closeAfterSave = true)
        {
            Settings = settings ?? throw new ArgumentNullException(nameof(settings));
            Dictionary = dictionary;
            Cache = cache;
            Explainer = explainer;
            ConfigFilePath = configFilePath ?? string.Empty;
            SentenceCache = sentenceCache;
            Translator = translator;
            SavedWords = savedWords;
            CloseAfterSave = closeAfterSave;
        }

        public LlmSettings Settings { get; }

        public WordNetDictionary? Dictionary { get; }

        public ExplanationCache? Cache { get; }

        public IExplainer? Explainer { get; }

        public SentenceCache? SentenceCache { get; }

        /// <summary>Keyless plain-text translator (e.g. <see cref="FreeWebTranslator"/>) for the Translate chips.</summary>
        public ITranslator? Translator { get; }

        /// <summary>Local saved-word list (null when it could not be opened: saving is then unavailable).</summary>
        public WordStore? SavedWords { get; }

        /// <summary>Hide the panel right after a word is saved into the deck (tray saves keep it open).</summary>
        public bool CloseAfterSave { get; }

        /// <summary>Shown in the "LLM is not configured" message, e.g. "BepInEx/config/dev.discostudy.plugin.cfg".</summary>
        public string ConfigFilePath { get; }
    }

    public enum BrowseReason
    {
        ScrollUp,
        ScrollbarDrag,
        Anchor,
    }

    /// <summary>Inputs from the view (the study panel).</summary>
    public abstract class StudyIntent
    {
        private StudyIntent()
        {
        }

        /// <summary>Show the panel with a snapshot of the captured dialogue state; clears the card.</summary>
        public sealed class Open : StudyIntent
        {
            public Open(DialogueLine? line, IReadOnlyList<DialogueLine>? options, IReadOnlyList<TranscriptEntry>? transcript = null)
            {
                Line = line;
                Options = options;
                Transcript = transcript;
            }

            public DialogueLine? Line { get; }

            public IReadOnlyList<DialogueLine>? Options { get; }

            public IReadOnlyList<TranscriptEntry>? Transcript { get; }
        }

        /// <summary>
        /// The captured dialogue moved on (new spoken line and/or new reply options) while the
        /// panel stays open. The store updates the panel in place; a new line clears the card.
        /// </summary>
        public sealed class CaptureChanged : StudyIntent
        {
            public CaptureChanged(DialogueLine? line, IReadOnlyList<DialogueLine>? options, IReadOnlyList<TranscriptEntry>? transcript = null)
            {
                Line = line;
                Options = options;
                Transcript = transcript;
            }

            public DialogueLine? Line { get; }

            public IReadOnlyList<DialogueLine>? Options { get; }

            public IReadOnlyList<TranscriptEntry>? Transcript { get; }
        }

        /// <summary>The reader scrolled by hand: stop following the newest entry.</summary>
        public sealed class BrowseStarted : StudyIntent
        {
            public BrowseStarted(BrowseReason reason)
            {
                Reason = reason;
            }

            public BrowseReason Reason { get; }
        }

        /// <summary>Jump to the newest entry (the pill, End, or reaching the bottom) and follow again.</summary>
        public sealed class FollowLatest : StudyIntent
        {
            public static readonly FollowLatest Instance = new FollowLatest();

            private FollowLatest()
            {
            }
        }

        /// <summary>The "Translate to …" chip was tapped: translate the card's line or sentence.</summary>
        public sealed class TranslateTapped : StudyIntent
        {
            public static readonly TranslateTapped Instance = new TranslateTapped();

            private TranslateTapped()
            {
            }
        }

        /// <summary>
        /// The "Explain grammar" chip was tapped: on a word/phrase card open the sentence card for
        /// its line (the LLM breakdown includes grammar); on a sentence card without AI, show a hint.
        /// </summary>
        public sealed class ExplainGrammarTapped : StudyIntent
        {
            public static readonly ExplainGrammarTapped Instance = new ExplainGrammarTapped();

            private ExplainGrammarTapped()
            {
            }
        }

        /// <summary>
        /// The Save chip / Ctrl(Cmd)+S was used on the open word or phrase card: write it to the
        /// local word list (deduped, session-capped). Tapping a word never saves by itself.
        /// </summary>
        public sealed class SaveCard : StudyIntent
        {
            public static readonly SaveCard Instance = new SaveCard();

            private SaveCard()
            {
            }
        }

        /// <summary>Close the open card (same word again, the card's close control, Backspace).</summary>
        public sealed class DismissCard : StudyIntent
        {
            public static readonly DismissCard Instance = new DismissCard();

            private DismissCard()
            {
            }
        }

        /// <summary>Hide the panel and invalidate any lookup in flight.</summary>
        public sealed class Close : StudyIntent
        {
            public static readonly Close Instance = new Close();

            private Close()
            {
            }
        }

        /// <summary>A word chip was tapped: look up WordNet senses and start the LLM card.</summary>
        public sealed class WordTapped : StudyIntent
        {
            public WordTapped(DialogueLine line, string word, int? anchorSeq = null)
            {
                Line = line ?? throw new ArgumentNullException(nameof(line));
                Word = word ?? string.Empty;
                AnchorSeq = anchorSeq;
            }

            public DialogueLine Line { get; }

            public string Word { get; }

            /// <summary>Seq of the transcript entry the word was tapped in (null for a reply option).</summary>
            public int? AnchorSeq { get; }
        }

        /// <summary>
        /// The S key was pressed for a line: open (or advance to the next sentence of) its
        /// sentence card.
        /// </summary>
        public sealed class SentenceRequested : StudyIntent
        {
            public SentenceRequested(DialogueLine line, int? anchorSeq = null)
            {
                Line = line ?? throw new ArgumentNullException(nameof(line));
                AnchorSeq = anchorSeq;
            }

            public DialogueLine Line { get; }

            public int? AnchorSeq { get; }
        }
    }

    /// <summary>Internal events that the reducer turns into a new state.</summary>
    public abstract class StudyAction
    {
        private StudyAction()
        {
        }

        public sealed class PanelOpened : StudyAction
        {
            public PanelOpened(DialogueLine? line, IReadOnlyList<DialogueLine> options, IReadOnlyList<TranscriptEntry>? transcript = null)
            {
                Line = line;
                Options = options ?? Array.Empty<DialogueLine>();
                Transcript = transcript ?? Array.Empty<TranscriptEntry>();
            }

            public DialogueLine? Line { get; }

            public IReadOnlyList<DialogueLine> Options { get; }

            public IReadOnlyList<TranscriptEntry> Transcript { get; }
        }

        public sealed class PanelClosed : StudyAction
        {
            public static readonly PanelClosed Instance = new PanelClosed();

            private PanelClosed()
            {
            }
        }

        public sealed class CaptureChanged : StudyAction
        {
            public CaptureChanged(DialogueLine? line, IReadOnlyList<DialogueLine> options, IReadOnlyList<TranscriptEntry>? transcript = null)
            {
                Line = line;
                Options = options ?? Array.Empty<DialogueLine>();
                Transcript = transcript;
            }

            public DialogueLine? Line { get; }

            public IReadOnlyList<DialogueLine> Options { get; }

            /// <summary>The new transcript snapshot, or null when the capture has no transcript.</summary>
            public IReadOnlyList<TranscriptEntry>? Transcript { get; }
        }

        public sealed class BrowseStarted : StudyAction
        {
            public BrowseStarted(BrowseReason reason)
            {
                Reason = reason;
            }

            public BrowseReason Reason { get; }
        }

        public sealed class FollowLatest : StudyAction
        {
            public static readonly FollowLatest Instance = new FollowLatest();

            private FollowLatest()
            {
            }
        }

        public sealed class TranslationUpdated : StudyAction
        {
            public TranslationUpdated(int lookupId, LlmStatus status, string? translation, string? error)
            {
                LookupId = lookupId;
                Status = status;
                Translation = translation ?? string.Empty;
                Error = error ?? string.Empty;
            }

            public int LookupId { get; }

            public LlmStatus Status { get; }

            public string Translation { get; }

            public string Error { get; }
        }

        public sealed class HintShown : StudyAction
        {
            public HintShown(int lookupId, string text)
            {
                LookupId = lookupId;
                Text = text ?? string.Empty;
            }

            public int LookupId { get; }

            public string Text { get; }
        }

        public sealed class CardDismissed : StudyAction
        {
            public static readonly CardDismissed Instance = new CardDismissed();

            private CardDismissed()
            {
            }
        }

        public sealed class CardShown : StudyAction
        {
            public CardShown(int lookupId, StudyCard card, int? anchorSeq = null)
            {
                LookupId = lookupId;
                Card = card ?? throw new ArgumentNullException(nameof(card));
                AnchorSeq = anchorSeq;
            }

            public int LookupId { get; }

            public StudyCard Card { get; }

            public int? AnchorSeq { get; }
        }

        public sealed class LlmUpdated : StudyAction
        {
            public LlmUpdated(int lookupId, LlmCard llm)
            {
                LookupId = lookupId;
                Llm = llm ?? throw new ArgumentNullException(nameof(llm));
            }

            public int LookupId { get; }

            public LlmCard Llm { get; }
        }

        public sealed class SentenceUpdated : StudyAction
        {
            public SentenceUpdated(int lookupId, LlmStatus status, SentenceExplanation? info, string error = "")
            {
                LookupId = lookupId;
                Status = status;
                Info = info;
                Error = error ?? string.Empty;
            }

            public int LookupId { get; }

            public LlmStatus Status { get; }

            public SentenceExplanation? Info { get; }

            public string Error { get; }
        }

        public sealed class CardSaved : StudyAction
        {
            public CardSaved(int lookupId, bool saved, string note)
            {
                LookupId = lookupId;
                Saved = saved;
                Note = note ?? string.Empty;
            }

            public int LookupId { get; }

            public bool Saved { get; }

            public string Note { get; }
        }
    }

    /// <summary>A one-off effect for the view (currently: a log line). Not part of the state.</summary>
    public sealed class StudyLabel
    {
        public StudyLabel(string message)
        {
            Message = message ?? string.Empty;
        }

        public string Message { get; }
    }

    /// <summary>
    /// The study panel store: open/close, line and reply options, word lookup (WordNet + LLM
    /// with cache) and its labels. All logic lives in Core; the plugin only renders state and
    /// dispatches intents.
    /// </summary>
    public sealed class StudyStore : IStore<StudyState, StudyIntent, StudyLabel>
    {
        private readonly StudyDependencies _dependencies;
        private readonly Store<StudyState, StudyIntent, StudyAction, StudyLabel> _store;

        /// <param name="dependencies">Dictionary, settings, cache and explainer.</param>
        /// <param name="post">
        /// Schedules state and label callbacks. Null runs them immediately (tests); the plugin
        /// passes a main-thread scheduler so callbacks never touch Unity UI from a background thread.
        /// </param>
        public StudyStore(StudyDependencies dependencies, Action<Action>? post = null)
        {
            _dependencies = dependencies ?? throw new ArgumentNullException(nameof(dependencies));
            _store = new Store<StudyState, StudyIntent, StudyAction, StudyLabel>(
                StudyState.Initial,
                StudyReducer.Reduce,
                ExecuteIntent,
                ExecuteAction,
                post);
        }

        public StudyState State => _store.State;

        public void Dispatch(StudyIntent intent) => _store.Dispatch(intent);

        public IDisposable Observe(Action<StudyState> onState) => _store.Observe(onState);

        public IDisposable ObserveLabels(Action<StudyLabel> onLabel) => _store.ObserveLabels(onLabel);

        public void Dispose() => _store.Dispose();

        private void ExecuteIntent(StudyIntent intent, IStoreContext<StudyState, StudyAction, StudyLabel> context)
        {
            switch (intent)
            {
                case StudyIntent.Open open:
                    ExecuteOpen(open, context);
                    break;

                case StudyIntent.Close _:
                    context.Send(StudyAction.PanelClosed.Instance);
                    context.Publish(new StudyLabel("Panel closed"));
                    break;

                case StudyIntent.CaptureChanged changed:
                    ExecuteCaptureChanged(changed, context);
                    break;

                case StudyIntent.BrowseStarted browse:
                    context.Send(new StudyAction.BrowseStarted(browse.Reason));
                    context.Publish(new StudyLabel("Follow paused (reason=" + browse.Reason + ")"));
                    break;

                case StudyIntent.FollowLatest _:
                    context.Send(StudyAction.FollowLatest.Instance);
                    context.Publish(new StudyLabel("Follow resumed"));
                    break;

                case StudyIntent.DismissCard _:
                    if (context.State.Card == null)
                    {
                        break;
                    }

                    context.Send(StudyAction.CardDismissed.Instance);
                    context.Publish(new StudyLabel("Card dismissed"));
                    break;

                case StudyIntent.SaveCard _:
                    ExecuteSaveCard(context);
                    break;

                case StudyIntent.WordTapped tapped:
                    ExecuteWordTapped(tapped, context);
                    break;

                case StudyIntent.SentenceRequested sentence:
                    ExecuteSentenceRequested(sentence, context);
                    break;

                case StudyIntent.TranslateTapped _:
                    ExecuteTranslate(context);
                    break;

                case StudyIntent.ExplainGrammarTapped _:
                    ExecuteExplainGrammar(context);
                    break;
            }
        }

        private void ExecuteAction(StudyAction action, IStoreContext<StudyState, StudyAction, StudyLabel> context)
        {
            // A fresh LLM answer is shown (and logged) only while it is still the current lookup.
            if (action is StudyAction.LlmUpdated updated &&
                updated.LookupId == context.State.LookupId &&
                context.State.IsOpen &&
                updated.Llm.Status == LlmStatus.Success &&
                updated.Llm.Explanation != null)
            {
                context.Publish(new StudyLabel(ShownLog(updated.Llm.Explanation, fromCache: false, _dependencies.Settings.TargetLanguage)));

                // The reader saved this card while the AI reply was still loading: fill the row's
                // AI answers now so the exported note has them.
                var savedCard = context.State.Card;
                var savedWords = _dependencies.SavedWords;
                if (savedCard != null && savedCard.Saved && savedWords != null)
                {
                    try
                    {
                        var explanation = updated.Llm.Explanation;
                        if (savedWords.UpdateAnswers(savedCard.Line.Key, savedCard.Word, explanation.MeaningHere, explanation.Rephrase, explanation.Translation))
                        {
                            context.Publish(new StudyLabel($"Saved word \"{savedCard.Word}\" updated with the AI answer"));
                        }
                    }
                    catch (Exception e)
                    {
                        context.Publish(new StudyLabel("Could not add the AI answer to the saved word: " + e.Message));
                    }
                }
            }
            else if (action is StudyAction.TranslationUpdated translation &&
                     translation.LookupId == context.State.LookupId &&
                     context.State.IsOpen &&
                     translation.Status == LlmStatus.Success)
            {
                context.Publish(new StudyLabel($"Translation shown (language={_dependencies.Settings.TargetLanguage}): \"{StudyFormat.Clip(translation.Translation, 90)}\""));
            }
            else if (action is StudyAction.SentenceUpdated sentence &&
                     sentence.LookupId == context.State.LookupId &&
                     context.State.IsOpen &&
                     sentence.Status == LlmStatus.Success &&
                     sentence.Info != null)
            {
                context.Publish(new StudyLabel(
                    $"Sentence card shown (cache=False, language={_dependencies.Settings.TargetLanguage}): " +
                    $"gist=\"{StudyFormat.Clip(sentence.Info.Gist, 60)}\" translation=\"{StudyFormat.Clip(sentence.Info.Translation, 60)}\""));
            }
        }

        private static void ExecuteOpen(StudyIntent.Open intent, IStoreContext<StudyState, StudyAction, StudyLabel> context)
        {
            var source = intent.Options ?? Array.Empty<DialogueLine>();
            var options = new DialogueLine[source.Count];
            for (var i = 0; i < options.Length; i++)
            {
                options[i] = source[i];
            }

            var transcript = CopyTranscript(intent.Transcript);
            var line = intent.Line;
            context.Send(new StudyAction.PanelOpened(line, options, transcript));
            context.Publish(new StudyLabel(line == null
                ? $"Panel opened (no line captured yet, replies={options.Length}, history={transcript.Length})"
                : $"Panel opened for line {line.Key} (\"{StudyFormat.Clip(line.Text, 80)}\", replies={options.Length}, history={transcript.Length})"));
        }

        private static TranscriptEntry[] CopyTranscript(IReadOnlyList<TranscriptEntry>? source)
        {
            if (source == null || source.Count == 0)
            {
                return Array.Empty<TranscriptEntry>();
            }

            var copy = new TranscriptEntry[source.Count];
            for (var i = 0; i < copy.Length; i++)
            {
                copy[i] = source[i];
            }

            return copy;
        }

        private static void ExecuteCaptureChanged(StudyIntent.CaptureChanged intent, IStoreContext<StudyState, StudyAction, StudyLabel> context)
        {
            if (!context.State.IsOpen)
            {
                return; // hidden panel: the next Open snapshots the current capture
            }

            var source = intent.Options ?? Array.Empty<DialogueLine>();
            var options = new DialogueLine[source.Count];
            for (var i = 0; i < options.Length; i++)
            {
                options[i] = source[i];
            }

            var transcript = intent.Transcript != null ? CopyTranscript(intent.Transcript) : context.State.Transcript;
            var line = intent.Line;
            if (StudyReducer.SameLine(context.State.Line, line) &&
                StudyReducer.SameOptions(context.State.Options, options) &&
                StudyReducer.SameTranscript(context.State.Transcript, transcript))
            {
                return;
            }

            context.Send(new StudyAction.CaptureChanged(line, options, transcript));
            context.Publish(new StudyLabel(line == null
                ? $"Panel updated (no line, replies={options.Length}, history={transcript.Count})"
                : $"Panel updated for line {line.Key} (\"{StudyFormat.Clip(line.Text, 80)}\", replies={options.Length}, history={transcript.Count})"));
        }

        private void ExecuteWordTapped(StudyIntent.WordTapped intent, IStoreContext<StudyState, StudyAction, StudyLabel> context)
        {
            var line = intent.Line;
            var word = intent.Word;
            var anchorSeq = intent.AnchorSeq;
            if (string.IsNullOrEmpty(word))
            {
                return;
            }

            var lookupId = context.State.LookupId + 1;
            context.Publish(new StudyLabel($"Word clicked: \"{word}\" in {line.Key} ({line.Speaker}: \"{StudyFormat.Clip(line.Text, 60)}\")"));

            // 1. Offline WordNet senses.
            var normalized = WordForms.Normalize(word);
            IReadOnlyList<WordNetSense> senses = Array.Empty<WordNetSense>();
            var lemma = normalized;
            var wordNetStatus = WordNetStatus.Unavailable;
            var dictionary = _dependencies.Dictionary;
            if (dictionary != null)
            {
                senses = dictionary.Find(word);
                foreach (var candidate in dictionary.ExpandCandidates(word))
                {
                    if (dictionary.Lookup(candidate).Count > 0)
                    {
                        lemma = candidate;
                        break;
                    }
                }

                wordNetStatus = senses.Count > 0 ? WordNetStatus.Found : WordNetStatus.NotFound;
                context.Publish(new StudyLabel($"WordNet: {senses.Count} sense(s) for \"{normalized}\" -> lemma \"{lemma}\""));
            }

            // 2. LLM card, cached per (language, model, level, prompt version, line, word).
            var settings = _dependencies.Settings;
            var cache = _dependencies.Cache;
            var explainer = _dependencies.Explainer;
            var alreadySaved = _dependencies.SavedWords != null && _dependencies.SavedWords.Contains(line.Key, word);
            var key = ExplanationCache.BuildKey(
                settings.TargetLanguage, settings.Model, line.Key, word,
                StudyPrompts.NormalizeLevel(settings.LearnerLevel), StudyPrompts.Version);
            if (cache != null && cache.TryGet(key, out var cached))
            {
                context.Send(new StudyAction.CardShown(
                    lookupId,
                    new StudyCard(line, word, normalized, lemma, wordNetStatus, senses, LlmCard.Cached(cached), alreadySaved),
                    anchorSeq));
                context.Publish(new StudyLabel(ShownLog(cached, fromCache: true, settings.TargetLanguage)));
                return;
            }

            if (cache == null || explainer == null)
            {
                context.Send(new StudyAction.CardShown(
                    lookupId,
                    new StudyCard(line, word, normalized, lemma, wordNetStatus, senses, LlmCard.NotInitialised(), alreadySaved),
                    anchorSeq));
                return;
            }

            if (!settings.IsConfigured)
            {
                context.Send(new StudyAction.CardShown(
                    lookupId,
                    new StudyCard(line, word, normalized, lemma, wordNetStatus, senses, LlmCard.NotConfigured(), alreadySaved),
                    anchorSeq));
                return;
            }

            context.Send(new StudyAction.CardShown(
                lookupId,
                new StudyCard(line, word, normalized, lemma, wordNetStatus, senses, LlmCard.Loading(), alreadySaved),
                anchorSeq));
            _ = RequestExplanationAsync(explainer, cache, key, line, word, lookupId, context);
        }

        /// <summary>
        /// Explicit Save on the open word/phrase card: snapshots what the card shows right now into
        /// the local word list. Nothing is written by tapping a word or opening a card. A clean save
        /// into the deck closes the panel when CloseAfterSave is on; tray / duplicate / limit
        /// outcomes keep it open and show the note under the card header.
        /// </summary>
        private void ExecuteSaveCard(IStoreContext<StudyState, StudyAction, StudyLabel> context)
        {
            var state = context.State;
            var card = state.Card;
            if (card == null || card.Scope != StudyCardScope.Word)
            {
                return;
            }

            var words = _dependencies.SavedWords;
            if (words == null)
            {
                context.Publish(new StudyLabel("Save unavailable: the word list could not be opened"));
                context.Send(new StudyAction.CardSaved(state.LookupId, card.Saved, "Saving is not available: the word list could not be opened."));
                return;
            }

            SaveResult result;
            try
            {
                result = words.Save(SavedWordRequest.FromCard(card, _dependencies.Settings.TargetLanguage));
            }
            catch (Exception e)
            {
                context.Publish(new StudyLabel("Save failed: " + e.Message));
                context.Send(new StudyAction.CardSaved(state.LookupId, card.Saved, "Save failed — see the log."));
                return;
            }

            var saved = card.Saved || result.Added || result.Outcome == SaveOutcome.Duplicate;
            var waitingForAi = result.Added && card.Llm.Status == LlmStatus.Loading;
            var note = waitingForAi ? result.Note + " The AI answer will be added when it arrives." : result.Note;
            context.Send(new StudyAction.CardSaved(state.LookupId, saved, note));
            switch (result.Outcome)
            {
                case SaveOutcome.Saved:
                    context.Publish(new StudyLabel(
                        $"Saved word \"{card.Word}\" from {card.Line.Key} into the deck ({result.SessionDeckCount}/{WordStore.SoftCap} this session): \"{StudyFormat.Clip(card.Line.Text, 60)}\""));
                    // Keep the panel open while the AI reply is still loading: its arrival fills
                    // the row's answers (see ExecuteAction), so closing now would strand a gloss-only row.
                    if (_dependencies.CloseAfterSave && !waitingForAi)
                    {
                        context.Send(StudyAction.PanelClosed.Instance);
                        context.Publish(new StudyLabel("Panel closed after save"));
                    }

                    break;

                case SaveOutcome.SavedToTray:
                    context.Publish(new StudyLabel(
                        $"Saved word \"{card.Word}\" from {card.Line.Key} to the recap tray ({result.SessionTotalCount}/{WordStore.HardCap} this session)"));
                    break;

                case SaveOutcome.Duplicate:
                    context.Publish(new StudyLabel($"Already saved: \"{card.Word}\" in {card.Line.Key}"));
                    break;

                case SaveOutcome.SessionFull:
                    context.Publish(new StudyLabel($"Session limit reached ({WordStore.HardCap}): \"{card.Word}\" was not saved"));
                    break;
            }
        }

        private void ExecuteSentenceRequested(StudyIntent.SentenceRequested intent, IStoreContext<StudyState, StudyAction, StudyLabel> context)
        {
            var line = intent.Line;
            var sentences = SentenceSplitter.Split(line.Text);
            if (sentences.Count == 0)
            {
                return;
            }

            // First press opens sentence 1; pressing S again on the same line cycles the sentences.
            var index = 0;
            var current = context.State.Card;
            if (current != null &&
                current.Scope == StudyCardScope.Sentence &&
                StudyReducer.SameLine(current.Line, line) &&
                sentences.Count > 1)
            {
                index = (current.SentenceIndex + 1) % sentences.Count;
            }

            var sentence = sentences[index];
            var lookupId = context.State.LookupId + 1;
            context.Publish(new StudyLabel(
                $"Sentence card requested: {line.Key} sentence {index + 1}/{sentences.Count} (\"{StudyFormat.Clip(sentence, 80)}\")"));

            var settings = _dependencies.Settings;
            var cache = _dependencies.SentenceCache;
            var explainer = _dependencies.Explainer;
            var key = SentenceCache.BuildKey(
                settings.TargetLanguage, settings.Model, line.Key, index, sentence,
                StudyPrompts.NormalizeLevel(settings.LearnerLevel), StudyPrompts.Version);
            if (cache != null && cache.TryGet(key, out var cached))
            {
                context.Send(new StudyAction.CardShown(
                    lookupId,
                    StudyCard.CreateSentence(line, sentence, index, sentences.Count, LlmStatus.Cached, cached),
                    intent.AnchorSeq));
                context.Publish(new StudyLabel(
                    $"Sentence card shown (cache=True, language={settings.TargetLanguage}): gist=\"{StudyFormat.Clip(cached.Gist, 60)}\""));
                return;
            }

            if (explainer == null)
            {
                context.Send(new StudyAction.CardShown(
                    lookupId,
                    StudyCard.CreateSentence(line, sentence, index, sentences.Count, LlmStatus.NotInitialised),
                    intent.AnchorSeq));
                return;
            }

            if (!settings.IsConfigured)
            {
                context.Send(new StudyAction.CardShown(
                    lookupId,
                    StudyCard.CreateSentence(line, sentence, index, sentences.Count, LlmStatus.NotConfigured),
                    intent.AnchorSeq));
                return;
            }

            context.Send(new StudyAction.CardShown(
                lookupId,
                StudyCard.CreateSentence(line, sentence, index, sentences.Count, LlmStatus.Loading),
                intent.AnchorSeq));
            _ = RequestSentenceAsync(explainer, cache, key, line, sentence, lookupId, context);
        }

        private void ExecuteTranslate(IStoreContext<StudyState, StudyAction, StudyLabel> context)
        {
            var card = context.State.Card;
            if (card == null || card.TranslationStatus == LlmStatus.Loading)
            {
                return; // one translation request at a time (a second click while loading is ignored)
            }

            var lookupId = context.State.LookupId;
            var text = TrimQuotes(card.Scope == StudyCardScope.Word ? card.Line.Text : card.Sentence);
            var translator = _dependencies.Translator;
            if (translator == null)
            {
                context.Send(new StudyAction.TranslationUpdated(lookupId, LlmStatus.Error, string.Empty, "Translator is not available."));
                return;
            }

            var language = _dependencies.Settings.TargetLanguage;
            context.Publish(new StudyLabel($"Translating {card.Scope.ToString().ToLowerInvariant()} text into {language}…"));
            context.Send(new StudyAction.TranslationUpdated(lookupId, LlmStatus.Loading, string.Empty, string.Empty));
            _ = TranslateAsync(translator, text, language, lookupId, context);
        }

        private static string TrimQuotes(string text)
        {
            var trimmed = (text ?? string.Empty).Trim();
            if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[trimmed.Length - 1] == '"')
            {
                return trimmed.Substring(1, trimmed.Length - 2).Trim();
            }

            return trimmed;
        }

        private static async Task TranslateAsync(
            ITranslator translator,
            string text,
            string targetLanguage,
            int lookupId,
            IStoreContext<StudyState, StudyAction, StudyLabel> context)
        {
            try
            {
                var translated = await translator.TranslateAsync(text, "English", targetLanguage).ConfigureAwait(false);
                context.Send(new StudyAction.TranslationUpdated(lookupId, LlmStatus.Success, translated, string.Empty));
            }
            catch (Exception e)
            {
                context.Publish(new StudyLabel("Translation failed: " + e.Message));
                context.Send(new StudyAction.TranslationUpdated(lookupId, LlmStatus.Error, string.Empty, e.Message));
            }
        }

        private void ExecuteExplainGrammar(IStoreContext<StudyState, StudyAction, StudyLabel> context)
        {
            var card = context.State.Card;
            if (card == null)
            {
                return;
            }

            if (card.Scope == StudyCardScope.Word)
            {
                // The sentence card is the explanation surface (gist, grammar, notice…).
                ExecuteSentenceRequested(new StudyIntent.SentenceRequested(card.Line, context.State.CardAnchorSeq), context);
                return;
            }

            var status = card.SentenceStatus ?? LlmStatus.NotConfigured;
            if (status == LlmStatus.NotConfigured || status == LlmStatus.NotInitialised)
            {
                context.Send(new StudyAction.HintShown(
                    context.State.LookupId,
                    "Grammar explanation needs Llm.ApiKey in " + _dependencies.ConfigFilePath + "."));
            }
        }

        private static async Task RequestSentenceAsync(
            IExplainer explainer,
            SentenceCache? cache,
            string key,
            DialogueLine line,
            string sentence,
            int lookupId,
            IStoreContext<StudyState, StudyAction, StudyLabel> context)
        {
            try
            {
                var answer = await explainer.ExplainSentenceAsync(line.Speaker, sentence).ConfigureAwait(false);
                if (cache != null)
                {
                    cache.Set(key, answer);
                }

                context.Send(new StudyAction.SentenceUpdated(lookupId, LlmStatus.Success, answer));
            }
            catch (Exception e)
            {
                context.Publish(new StudyLabel("Sentence card failed: " + e.Message));
                context.Send(new StudyAction.SentenceUpdated(lookupId, LlmStatus.Error, null, e.Message));
            }
        }

        private static async Task RequestExplanationAsync(
            IExplainer explainer,
            ExplanationCache cache,
            string key,
            DialogueLine line,
            string word,
            int lookupId,
            IStoreContext<StudyState, StudyAction, StudyLabel> context)
        {
            try
            {
                var answer = await explainer.ExplainAsync(line.Speaker, line.Text, word).ConfigureAwait(false);

                // Cache even if the panel moved on, so the next tap on this word is instant.
                cache.Set(key, answer);
                context.Send(new StudyAction.LlmUpdated(lookupId, LlmCard.Success(answer)));
            }
            catch (Exception e)
            {
                context.Send(new StudyAction.LlmUpdated(lookupId, LlmCard.Error(e.Message)));
            }
        }

        private static string ShownLog(LlmExplanation explanation, bool fromCache, string language)
        {
            return $"LLM card shown (cache={fromCache}, language={language}): " +
                   $"meaning=\"{StudyFormat.Clip(explanation.MeaningHere, 60)}\" " +
                   $"rephrase=\"{StudyFormat.Clip(explanation.Rephrase, 60)}\" " +
                   $"translation=\"{StudyFormat.Clip(explanation.Translation, 60)}\"";
        }
    }
}

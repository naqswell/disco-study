using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DiscoStudy.Core.Mvi;

namespace DiscoStudy.Core
{
    /// <summary>Thin seam over the LLM client, so the store can be tested without the network.</summary>
    public interface IExplainer
    {
        /// <summary>Word or phrase explanation; <paramref name="replyOption"/> marks a reply option the player is considering.</summary>
        Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default);

        /// <summary>
        /// Teacher-like breakdown of one sentence (sentence card). <paramref name="context"/> is the
        /// preceding sentence of the same entry (for understanding only); <paramref name="replyOption"/>
        /// marks one of the player's reply options, not yet chosen.
        /// </summary>
        Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default);

        /// <summary>Teacher-like breakdown of a paragraph (dialogue beat) from its numbered sentences.</summary>
        Task<ParagraphExplanation> ExplainParagraphAsync(IReadOnlyList<ParagraphSentence> sentences, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("This explainer does not support paragraph explanations.");

        /// <summary>Plain meaning + tone of each reply option, how they differ, what to notice (no recommendation).</summary>
        Task<RepliesGroupExplanation> ExplainRepliesGroupAsync(IReadOnlyList<string> options, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("This explainer does not support replies-group explanations.");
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
            bool closeAfterSave = true,
            bool translateOnlyReplies = false,
            AnkiConnectClient? ankiConnect = null,
            ParagraphCache? paragraphCache = null,
            RepliesGroupCache? repliesGroupCache = null,
            LanguagePackLibrary? languagePacks = null,
            IDictionaryLookup? freeDictionary = null)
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
            TranslateOnlyReplies = translateOnlyReplies;
            AnkiConnect = ankiConnect;
            ParagraphCache = paragraphCache;
            RepliesGroupCache = repliesGroupCache;
            LanguagePacks = languagePacks;
            FreeDictionary = freeDictionary;
        }

        public LlmSettings Settings { get; }

        public WordNetDictionary? Dictionary { get; }

        /// <summary>Installed offline Wiktionary/Kaikki language packs (null = none; WordNet still works for English).</summary>
        public LanguagePackLibrary? LanguagePacks { get; }

        /// <summary>Keyless online bilingual dictionary fallback (e.g. <see cref="FreeWebTranslator"/>) when local dictionaries miss.</summary>
        public IDictionaryLookup? FreeDictionary { get; }

        public ExplanationCache? Cache { get; }

        public IExplainer? Explainer { get; }

        public SentenceCache? SentenceCache { get; }

        /// <summary>Keyless plain-text translator (e.g. <see cref="FreeWebTranslator"/>) for the Translate chips.</summary>
        public ITranslator? Translator { get; }

        /// <summary>Local saved-word list (null when it could not be opened: saving is then unavailable).</summary>
        public WordStore? SavedWords { get; }

        /// <summary>Hide the panel right after a word is saved to the word list (mutable: the in-game settings apply live).</summary>
        public bool CloseAfterSave { get; set; }

        /// <summary>
        /// When true, sentence cards of NPC/other spoken lines never show or fetch a translation:
        /// only the player's own reply option cards can be translated (word cards are unchanged).
        /// Mutable so the settings UI can toggle it live.
        /// </summary>
        public bool TranslateOnlyReplies { get; set; }

        /// <summary>
        /// Optional AnkiConnect push (only when [Anki] ConnectUrl is set): a successful save also
        /// sends the note to the running Anki app. A failed push never blocks or undoes the save.
        /// Mutable so the settings UI can switch the URL live.
        /// </summary>
        public AnkiConnectClient? AnkiConnect { get; set; }

        /// <summary>Disk cache for paragraph-card explanations (null = caching off).</summary>
        public ParagraphCache? ParagraphCache { get; set; }

        /// <summary>Disk cache for replies-group explanations (null = caching off).</summary>
        public RepliesGroupCache? RepliesGroupCache { get; set; }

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
        /// The Save chip / Ctrl(Cmd)+S was used on the open word or phrase card: add it to the
        /// local saved-word list (deduped; no cap). Tapping a word never saves by itself.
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

        /// <summary>
        /// A word chip was tapped: show dictionary senses only (rung 1, no LLM call; installed pack,
        /// WordNet for English, or the async free web dictionary fallback). The AI ladder is
        /// fetched/revealed later by <see cref="RevealNext"/>.
        /// </summary>
        public sealed class WordTapped : StudyIntent
        {
            public WordTapped(DialogueLine line, string word, int? anchorSeq = null, bool replyOption = false)
            {
                Line = line ?? throw new ArgumentNullException(nameof(line));
                Word = word ?? string.Empty;
                AnchorSeq = anchorSeq;
                ReplyOption = replyOption;
            }

            public DialogueLine Line { get; }

            public string Word { get; }

            /// <summary>Seq of the transcript entry the word was tapped in (null for a reply option).</summary>
            public int? AnchorSeq { get; }

            /// <summary>True when the word was tapped in one of the player's reply options.</summary>
            public bool ReplyOption { get; }
        }

        /// <summary>
        /// The "Explain sentence" control / S key was used for a line: open (or advance to the next
        /// eligible sentence of) its sentence card. Too-short / interjection / short skill lines
        /// are refused with a footer notice and no LLM call.
        /// </summary>
        public sealed class SentenceRequested : StudyIntent
        {
            public SentenceRequested(DialogueLine line, int? anchorSeq = null, bool replyOption = false, int? sentenceIndex = null)
            {
                Line = line ?? throw new ArgumentNullException(nameof(line));
                AnchorSeq = anchorSeq;
                ReplyOption = replyOption;
                SentenceIndex = sentenceIndex;
            }

            public DialogueLine Line { get; }

            public int? AnchorSeq { get; }

            /// <summary>True when the line is one of the player's reply options (not yet chosen).</summary>
            public bool ReplyOption { get; }

            /// <summary>Optional 0-based sentence index inside the line (drill-down from a paragraph's closer look).</summary>
            public int? SentenceIndex { get; }
        }

        /// <summary>
        /// The paragraph trigger (speaker dash) was clicked: open a paragraph card for the dialogue
        /// beat ending at the entry with this transcript Seq (null = newest entry).
        /// </summary>
        public sealed class ParagraphRequested : StudyIntent
        {
            public ParagraphRequested(int? anchorSeq = null)
            {
                AnchorSeq = anchorSeq;
            }

            public int? AnchorSeq { get; }
        }

        /// <summary>The replies-group trigger (reply dash) was clicked: explain all reply options at once.</summary>
        public sealed class RepliesGroupRequested : StudyIntent
        {
            public static readonly RepliesGroupRequested Instance = new RepliesGroupRequested();

            private RepliesGroupRequested()
            {
            }
        }

        /// <summary>
        /// The card's primary reveal chip / E key (or T for the translation step): advance one
        /// rung on a word card (rephrase → meaning in the target language → translation), or retry
        /// a failed sentence-card call (sentence cards otherwise reveal everything at once on open;
        /// the first sentence call starts on open, never on a tap).
        /// </summary>
        public sealed class RevealNext : StudyIntent
        {
            public static readonly RevealNext Instance = new RevealNext();

            private RevealNext()
            {
            }
        }
    }

    /// <summary>Internal events that the reducer turns into a new state.</summary>
    public abstract class StudyMsg
    {
        private StudyMsg()
        {
        }

        public sealed class PanelOpened : StudyMsg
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

        public sealed class PanelClosed : StudyMsg
        {
            public static readonly PanelClosed Instance = new PanelClosed();

            private PanelClosed()
            {
            }
        }

        public sealed class CaptureChanged : StudyMsg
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

        public sealed class BrowseStarted : StudyMsg
        {
            public BrowseStarted(BrowseReason reason)
            {
                Reason = reason;
            }

            public BrowseReason Reason { get; }
        }

        public sealed class FollowLatest : StudyMsg
        {
            public static readonly FollowLatest Instance = new FollowLatest();

            private FollowLatest()
            {
            }
        }

        public sealed class TranslationUpdated : StudyMsg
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

        public sealed class HintShown : StudyMsg
        {
            public HintShown(int lookupId, string text)
            {
                LookupId = lookupId;
                Text = text ?? string.Empty;
            }

            public int LookupId { get; }

            public string Text { get; }
        }

        public sealed class CardDismissed : StudyMsg
        {
            public static readonly CardDismissed Instance = new CardDismissed();

            private CardDismissed()
            {
            }
        }

        public sealed class CardShown : StudyMsg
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

        public sealed class LlmUpdated : StudyMsg
        {
            public LlmUpdated(int lookupId, LlmCard llm)
            {
                LookupId = lookupId;
                Llm = llm ?? throw new ArgumentNullException(nameof(llm));
            }

            public int LookupId { get; }

            public LlmCard Llm { get; }
        }

        /// <summary>The asynchronous free dictionary lookup finished (or failed): update the word card's dictionary part.</summary>
        public sealed class DictionaryUpdated : StudyMsg
        {
            public DictionaryUpdated(int lookupId, WordNetStatus status, IReadOnlyList<WordNetSense>? senses, string lemma, string dictionaryName, bool nameSkip = false)
            {
                LookupId = lookupId;
                Status = status;
                Senses = senses ?? Array.Empty<WordNetSense>();
                Lemma = lemma ?? string.Empty;
                DictionaryName = dictionaryName ?? string.Empty;
                NameSkip = nameSkip;
            }

            public int LookupId { get; }

            public WordNetStatus Status { get; }

            public IReadOnlyList<WordNetSense> Senses { get; }

            public string Lemma { get; }

            public string DictionaryName { get; }

            public bool NameSkip { get; }
        }

        public sealed class SentenceUpdated : StudyMsg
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

        public sealed class ParagraphUpdated : StudyMsg
        {
            public ParagraphUpdated(int lookupId, LlmStatus status, ParagraphExplanation? info, string error = "")
            {
                LookupId = lookupId;
                Status = status;
                Info = info;
                Error = error ?? string.Empty;
            }

            public int LookupId { get; }

            public LlmStatus Status { get; }

            public ParagraphExplanation? Info { get; }

            public string Error { get; }
        }

        public sealed class RepliesUpdated : StudyMsg
        {
            public RepliesUpdated(int lookupId, LlmStatus status, RepliesGroupExplanation? info, string error = "")
            {
                LookupId = lookupId;
                Status = status;
                Info = info;
                Error = error ?? string.Empty;
            }

            public int LookupId { get; }

            public LlmStatus Status { get; }

            public RepliesGroupExplanation? Info { get; }

            public string Error { get; }
        }

        public sealed class CardSaved : StudyMsg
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

        /// <summary>The open card moved one reveal step (computed by the store, with any side effects already applied).</summary>
        public sealed class CardRevealed : StudyMsg
        {
            public CardRevealed(int lookupId, StudyCard card)
            {
                LookupId = lookupId;
                Card = card ?? throw new ArgumentNullException(nameof(card));
            }

            public int LookupId { get; }

            public StudyCard Card { get; }
        }

        /// <summary>A short footer notice (e.g. why a sentence card was refused).</summary>
        public sealed class NoticeShown : StudyMsg
        {
            public NoticeShown(string text)
            {
                Text = text ?? string.Empty;
            }

            public string Text { get; }
        }
    }

    /// <summary>
    /// Executor-bound actions (MVIKotlin <c>Action</c>: Bootstrapper -> Executor, or Executor ->
    /// Forward -> Executor). The generic store supports the channel; the study store has no
    /// actions today, so this type is never instantiated.
    /// </summary>
    public sealed class StudyAction
    {
        private StudyAction()
        {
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
    /// The study panel store: open/close, line and reply options, word lookup (free dictionaries:
    /// language pack / WordNet / keyless web dictionary, plus optional LLM with cache) and its
    /// labels. All logic lives in Core; the plugin only renders state and
    /// dispatches intents.
    /// </summary>
    public sealed class StudyStore : IStore<StudyState, StudyIntent, StudyLabel>
    {
        private readonly StudyDependencies _dependencies;
        private readonly Store<StudyState, StudyIntent, StudyAction, StudyMsg, StudyLabel> _store;

        // One cancellable LLM/translation request at a time (word/sentence/paragraph/replies call
        // or keyless translation). A new card, a retry, a close, a dismissal or Dispose cancels
        // the request in flight so an abandoned lookup stops its HTTP request / helper process and
        // never caches its answer. The free-dictionary lookup has its own slot so clicking the AI
        // ladder or Translate never cancels a dictionary request that is still loading; it is only
        // cancelled when the card is superseded, closed, dismissed or the store is disposed.
        private readonly object _requestGate = new object();
        private CancellationTokenSource? _requestCts;
        private CancellationTokenSource? _dictionaryCts;
        private readonly object _ankiGate = new object();
        private readonly HashSet<string> _ankiSyncing = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _ankiDirty = new HashSet<string>(StringComparer.Ordinal);

        /// <param name="dependencies">Dictionary, settings, cache and explainer.</param>
        /// <param name="post">
        /// Schedules state and label callbacks. Null runs them immediately (tests); the plugin
        /// passes a main-thread scheduler so callbacks never touch Unity UI from a background thread.
        /// </param>
        /// <param name="onObserverError">
        /// Optional observer error handler (the plugin logs view/label failures); when supplied,
        /// observer exceptions do not interrupt the executor.
        /// </param>
        public StudyStore(StudyDependencies dependencies, Action<Action>? post = null, Action<Exception>? onObserverError = null)
        {
            _dependencies = dependencies ?? throw new ArgumentNullException(nameof(dependencies));
            _store = new Store<StudyState, StudyIntent, StudyAction, StudyMsg, StudyLabel>(
                StudyState.Initial,
                StudyReducer.Reduce,
                ExecuteIntent,
                null, // no executor actions in the study store (MVIKotlin Action = Nothing)
                post,
                onObserverError);
        }

        public StudyState State => _store.State;

        public void Dispatch(StudyIntent intent) => _store.Dispatch(intent);

        public IDisposable Observe(Action<StudyState> onState) => _store.Observe(onState);

        public IDisposable ObserveLabels(Action<StudyLabel> onLabel) => _store.ObserveLabels(onLabel);

        public void Dispose()
        {
            CancelActiveRequest();
            _store.Dispose();
        }

        /// <summary>Starts a new cancellable request, cancelling any earlier one first.</summary>
        private CancellationTokenSource BeginRequest()
        {
            lock (_requestGate)
            {
                CancelActiveRequestLocked();
                _requestCts = new CancellationTokenSource();
                return _requestCts;
            }
        }

        /// <summary>Starts a new free-dictionary request, replacing any earlier dictionary lookup without touching the LLM/translation slot.</summary>
        private CancellationTokenSource BeginDictionaryRequest()
        {
            lock (_requestGate)
            {
                CancelDictionaryRequestLocked();
                _dictionaryCts = new CancellationTokenSource();
                return _dictionaryCts;
            }
        }

        /// <summary>Cancels LLM/translation and free-dictionary requests in flight (superseded card / close / dismiss / dispose).</summary>
        private void CancelActiveRequest()
        {
            lock (_requestGate)
            {
                CancelActiveRequestLocked();
                CancelDictionaryRequestLocked();
            }
        }

        private void CancelActiveRequestLocked()
        {
            CancelAndClear(ref _requestCts);
        }

        private void CancelDictionaryRequestLocked()
        {
            CancelAndClear(ref _dictionaryCts);
        }

        private static void CancelAndClear(ref CancellationTokenSource? slot)
        {
            var cts = slot;
            slot = null;
            if (cts == null)
            {
                return;
            }

            try
            {
                // Disposal is left to the owning request task (FinishRequest), which still reads
                // the token while it unwinds; cancelling here is enough to stop it.
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // already finished
            }
        }

        /// <summary>Releases the request slot and disposes the CTS when this request has finished.</summary>
        private void FinishRequest(CancellationTokenSource request)
        {
            lock (_requestGate)
            {
                if (ReferenceEquals(_requestCts, request))
                {
                    _requestCts = null;
                }
            }

            request.Dispose();
        }

        private void FinishDictionaryRequest(CancellationTokenSource request)
        {
            lock (_requestGate)
            {
                if (ReferenceEquals(_dictionaryCts, request))
                {
                    _dictionaryCts = null;
                }
            }

            request.Dispose();
        }

        /// <summary>
        /// Schedules the AnkiConnect sync of one saved row. A row without a note id is added; a
        /// row with a note id (the first push succeeded earlier, possibly in an earlier session)
        /// is updated via updateNoteFields. One worker runs per row: requests that arrive while a
        /// call is in flight are coalesced into one follow-up pass with the latest row data.
        /// </summary>
        private void ScheduleAnkiSync(AnkiConnectClient anki, bool sentence, string entryKey, string unit, IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var key = AnkiRowKey(sentence, entryKey, unit);
            lock (_ankiGate)
            {
                if (_ankiSyncing.Contains(key))
                {
                    _ankiDirty.Add(key);
                    return;
                }

                _ankiSyncing.Add(key);
                _ankiDirty.Remove(key);
            }

            _ = SyncAnkiRowAsync(anki, sentence, key, entryKey ?? string.Empty, unit ?? string.Empty, context);
        }

        private void ScheduleAnkiSyncForCard(StudyCard card, IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var anki = _dependencies.AnkiConnect;
            if (anki == null || _dependencies.SavedWords == null)
            {
                return;
            }

            if (card.Scope == StudyCardScope.Word)
            {
                ScheduleAnkiSync(anki, false, card.Line.Key, card.Word, context);
            }
            else
            {
                ScheduleAnkiSync(anki, true, card.Line.Key, card.Sentence, context);
            }
        }

        private static string AnkiRowKey(bool sentence, string? entryKey, string? unit) =>
            (sentence ? "sentence\n" : "word\n") + (entryKey ?? string.Empty) + "\n" + WordStore.NormalizeWord(unit ?? string.Empty);

        private async Task SyncAnkiRowAsync(
            AnkiConnectClient anki,
            bool sentence,
            string key,
            string entryKey,
            string unit,
            IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var words = _dependencies.SavedWords;
            if (words == null)
            {
                lock (_ankiGate)
                {
                    _ankiDirty.Remove(key);
                    _ankiSyncing.Remove(key);
                }

                return;
            }

            try
            {
                while (true)
                {
                    var wordRow = sentence ? null : words.Find(entryKey, unit);
                    var sentenceRow = sentence ? words.FindSentence(entryKey, unit) : null;
                    if (wordRow == null && sentenceRow == null)
                    {
                        break; // row vanished (should not happen)
                    }

                    var noteId = sentence ? sentenceRow!.AnkiNoteId : wordRow!.AnkiNoteId;
                    if (noteId.HasValue)
                    {
                        try
                        {
                            if (sentence)
                            {
                                await anki.UpdateSentenceAsync(sentenceRow!, noteId.Value).ConfigureAwait(false);
                            }
                            else
                            {
                                await anki.UpdateWordAsync(wordRow!, noteId.Value).ConfigureAwait(false);
                            }
                        }
                        catch (AnkiConnectException e) when (e.Message.IndexOf("not found", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            // The note was deleted in Anki: forget its id so a later save/reveal adds it again.
                            if (sentence)
                            {
                                words.SetSentenceAnkiNoteId(entryKey, unit, null);
                            }
                            else
                            {
                                words.SetAnkiNoteId(entryKey, unit, null);
                            }

                            context.Publish(new StudyLabel(
                                $"AnkiConnect: note {noteId.Value} for {(sentence ? "sentence" : "word")} \"{StudyFormat.Clip(unit, 50)}\" was not found in Anki; it will be added again on the next save or reveal"));
                            break;
                        }

                        context.Publish(new StudyLabel(sentence
                            ? $"AnkiConnect: updated sentence \"{StudyFormat.Clip(unit, 50)}\" ({entryKey}) in Anki"
                            : $"AnkiConnect: updated \"{unit}\" ({entryKey}) in Anki"));
                    }
                    else
                    {
                        var result = sentence
                            ? await anki.AddSentenceAsync(sentenceRow!).ConfigureAwait(false)
                            : await anki.AddWordAsync(wordRow!).ConfigureAwait(false);
                        if (result.Outcome == AnkiConnectOutcome.Added && result.NoteId.HasValue)
                        {
                            try
                            {
                                if (sentence)
                                {
                                    words.SetSentenceAnkiNoteId(entryKey, unit, result.NoteId.Value);
                                }
                                else
                                {
                                    words.SetAnkiNoteId(entryKey, unit, result.NoteId.Value);
                                }
                            }
                            catch (Exception e)
                            {
                                context.Publish(new StudyLabel("AnkiConnect: note added, but its id could not be saved locally: " + e.Message));
                            }

                            context.Publish(new StudyLabel(sentence
                                ? $"AnkiConnect: added sentence \"{StudyFormat.Clip(unit, 50)}\" ({entryKey}) to the Anki deck (#{result.NoteId.Value})"
                                : $"AnkiConnect: added \"{unit}\" ({entryKey}) to the Anki deck (#{result.NoteId.Value})"));
                        }
                        else
                        {
                            context.Publish(new StudyLabel(sentence
                                ? $"AnkiConnect: sentence \"{StudyFormat.Clip(unit, 50)}\" ({entryKey}) is already in Anki"
                                : $"AnkiConnect: \"{unit}\" ({entryKey}) is already in Anki"));
                        }
                    }

                    lock (_ankiGate)
                    {
                        if (_ankiDirty.Remove(key))
                        {
                            continue; // the row changed while this call ran: sync again with the latest row
                        }

                        _ankiSyncing.Remove(key);
                        return;
                    }
                }

                lock (_ankiGate)
                {
                    _ankiDirty.Remove(key);
                    _ankiSyncing.Remove(key);
                }
            }
            catch (Exception e)
            {
                context.Publish(new StudyLabel("AnkiConnect sync failed (the card and its answers are still saved locally): " + e.Message));
                lock (_ankiGate)
                {
                    _ankiDirty.Remove(key);
                    _ankiSyncing.Remove(key);
                }
            }
        }

        private void ExecuteIntent(StudyIntent intent, IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            switch (intent)
            {
                case StudyIntent.Open open:
                    ExecuteOpen(open, context);
                    break;

                case StudyIntent.Close _:
                    CancelActiveRequest();
                    context.Send(StudyMsg.PanelClosed.Instance);
                    context.Publish(new StudyLabel("Panel closed"));
                    break;

                case StudyIntent.CaptureChanged changed:
                    ExecuteCaptureChanged(changed, context);
                    break;

                case StudyIntent.BrowseStarted browse:
                    context.Send(new StudyMsg.BrowseStarted(browse.Reason));
                    context.Publish(new StudyLabel("Follow paused (reason=" + browse.Reason + ")"));
                    break;

                case StudyIntent.FollowLatest _:
                    context.Send(StudyMsg.FollowLatest.Instance);
                    context.Publish(new StudyLabel("Follow resumed"));
                    break;

                case StudyIntent.DismissCard _:
                    if (context.State.Card == null)
                    {
                        break;
                    }

                    CancelActiveRequest();
                    context.Send(StudyMsg.CardDismissed.Instance);
                    context.Publish(new StudyLabel("Card dismissed"));
                    break;

                case StudyIntent.SaveCard _:
                    ExecuteSaveCard(context);
                    break;

                case StudyIntent.RevealNext _:
                    ExecuteReveal(context);
                    break;

                case StudyIntent.WordTapped tapped:
                    ExecuteWordTapped(tapped, context);
                    break;

                case StudyIntent.SentenceRequested sentence:
                    ExecuteSentenceRequested(sentence, context);
                    break;

                case StudyIntent.ParagraphRequested paragraph:
                    ExecuteParagraphRequested(paragraph, context);
                    break;

                case StudyIntent.RepliesGroupRequested _:
                    ExecuteRepliesGroupRequested(context);
                    break;

                case StudyIntent.TranslateTapped _:
                    ExecuteTranslate(context);
                    break;

                case StudyIntent.ExplainGrammarTapped _:
                    ExecuteExplainGrammar(context);
                    break;
            }
        }

        /// <summary>
        /// The current card of an open panel for the given lookup (optionally limited to a card
        /// scope), or null when the lookup is stale/closed. Async continuations check this inside
        /// <see cref="IStoreContext{TState, TMsg, TAction, TLabel}.Synchronized"/> together with
        /// their side effects and Send, so what they log/update matches what the reducer accepts.
        /// </summary>
        private static StudyCard? CurrentOpenCard(StudyState state, int lookupId, StudyCardScope? scope = null)
        {
            if (state.LookupId != lookupId || !state.IsOpen)
            {
                return null;
            }

            var card = state.Card;
            if (card == null || (scope.HasValue && card.Scope != scope.Value))
            {
                return null;
            }

            return card;
        }

        /// <summary>
        /// Executor -> Message: sends a CardRevealed message. Before that, a saved row keeps in
        /// step with what the reader reveals while its card is current (side effect lives in the
        /// executor, not in the reducer).
        /// </summary>
        private void SendRevealed(IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context, int lookupId, StudyCard card)
        {
            var state = context.State;
            if (state.LookupId == lookupId && state.Card != null && state.Card.Saved)
            {
                UpdateSavedCard(card, context);
            }

            context.Send(new StudyMsg.CardRevealed(lookupId, card));
        }

        private void UpdateSavedCard(StudyCard card, IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            if (card.Scope == StudyCardScope.Word)
            {
                UpdateSavedRow(card, context);
            }
            else
            {
                UpdateSavedSentence(card, context);
            }

            // Keep the optional AnkiConnect note in step with the row (add first time, update later).
            if (card.Saved)
            {
                ScheduleAnkiSyncForCard(card, context);
            }
        }

        /// <summary>
        /// Writes the revealed answers of a saved card into its row (only fields currently revealed
        /// by <see cref="SavedWordRequest.FromCard"/>; hidden cached/AI fields are left out).
        /// </summary>
        private void UpdateSavedRow(StudyCard card, IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var savedWords = _dependencies.SavedWords;
            if (savedWords == null || card.Scope != StudyCardScope.Word)
            {
                return;
            }

            try
            {
                var request = SavedWordRequest.FromCard(card, _dependencies.Settings.TargetLanguage);
                if (savedWords.UpdateAnswers(card.Line.Key, card.Word, request.Meaning, request.Rephrase, request.Translation, request.Gloss))
                {
                    context.Publish(new StudyLabel($"Saved word \"{card.Word}\" updated with the revealed answers"));
                }
            }
            catch (Exception e)
            {
                context.Publish(new StudyLabel("Could not update the saved word: " + e.Message));
            }
        }

        /// <summary>
        /// Writes the revealed answers of a saved sentence card into its row (only revealed fields:
        /// step 1 gist/chunks/key chunk, step 2 notice/grammar/tone, step 3 translation).
        /// </summary>
        private void UpdateSavedSentence(StudyCard card, IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var savedWords = _dependencies.SavedWords;
            if (savedWords == null || card.Scope != StudyCardScope.Sentence)
            {
                return;
            }

            try
            {
                var request = SavedSentenceRequest.FromCard(card, _dependencies.Settings.TargetLanguage);
                if (savedWords.UpdateSentenceAnswers(request))
                {
                    context.Publish(new StudyLabel($"Saved sentence \"{StudyFormat.Clip(card.Sentence, 60)}\" updated with the revealed answers"));
                }
            }
            catch (Exception e)
            {
                context.Publish(new StudyLabel("Could not update the saved sentence: " + e.Message));
            }
        }

        private void ExecuteOpen(StudyIntent.Open intent, IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            CancelActiveRequest();
            var source = intent.Options ?? Array.Empty<DialogueLine>();
            var options = new DialogueLine[source.Count];
            for (var i = 0; i < options.Length; i++)
            {
                options[i] = source[i];
            }

            var transcript = CopyTranscript(intent.Transcript);
            var line = intent.Line;
            context.Send(new StudyMsg.PanelOpened(line, options, transcript));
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

        private static void ExecuteCaptureChanged(StudyIntent.CaptureChanged intent, IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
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

            context.Send(new StudyMsg.CaptureChanged(line, options, transcript));
            context.Publish(new StudyLabel(line == null
                ? $"Panel updated (no line, replies={options.Length}, history={transcript.Count})"
                : $"Panel updated for line {line.Key} (\"{StudyFormat.Clip(line.Text, 80)}\", replies={options.Length}, history={transcript.Count})"));
        }

        private void ExecuteWordTapped(StudyIntent.WordTapped intent, IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var line = intent.Line;
            var word = intent.Word;
            var anchorSeq = intent.AnchorSeq;
            if (string.IsNullOrEmpty(word))
            {
                return;
            }

            CancelActiveRequest(); // the previous lookup is superseded
            var lookupId = context.State.LookupId + 1;
            context.Publish(new StudyLabel($"Word clicked: \"{word}\" in {line.Key} ({line.Speaker}: \"{StudyFormat.Clip(line.Text, 60)}\")"));

            // 1. Offline dictionaries on tap (no LLM call): an installed Wiktionary/Kaikki
            //    language pack for this (learned, target) pair first, then WordNet for English.
            //    Packs work offline for any language pair; WordNet is the English fallback.
            var settings = _dependencies.Settings;
            var normalized = WordForms.Normalize(word);
            IReadOnlyList<WordNetSense> senses = Array.Empty<WordNetSense>();
            var lemma = normalized;
            var wordNetStatus = WordNetStatus.Unavailable;
            var dictionaryName = string.Empty;
            var packs = _dependencies.LanguagePacks;
            var pairPacks = packs != null ? packs.PacksFor(settings.LearnLanguage, settings.TargetLanguage) : Array.Empty<LanguagePack>();
            var packMatch = packs?.Find(settings.LearnLanguage, settings.TargetLanguage, word);
            if (packMatch != null)
            {
                senses = packMatch.Senses;
                lemma = packMatch.Lemma;
                wordNetStatus = WordNetStatus.Found;
                dictionaryName = packMatch.Source;
                context.Publish(new StudyLabel($"Language pack \"{dictionaryName}\": {senses.Count} sense(s) for \"{normalized}\" -> lemma \"{lemma}\""));
            }
            else if (settings.LearnsEnglish)
            {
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
                    dictionaryName = "WordNet";
                    context.Publish(new StudyLabel($"WordNet: {senses.Count} sense(s) for \"{normalized}\" -> lemma \"{lemma}\""));
                }
                else if (pairPacks.Count > 0)
                {
                    wordNetStatus = WordNetStatus.NotFound;
                    dictionaryName = packs!.DescribePair(settings.LearnLanguage, settings.TargetLanguage);
                    context.Publish(new StudyLabel($"Language pack miss: \"{normalized}\" not in {dictionaryName}"));
                }
                else
                {
                    wordNetStatus = WordNetStatus.Unavailable;
                }
            }
            else if (pairPacks.Count > 0)
            {
                // A pack is installed for this pair, just not this word.
                wordNetStatus = WordNetStatus.NotFound;
                dictionaryName = packs!.DescribePair(settings.LearnLanguage, settings.TargetLanguage);
                context.Publish(new StudyLabel($"Language pack miss: \"{normalized}\" not in {dictionaryName}"));
            }
            else
            {
                wordNetStatus = WordNetStatus.NotAvailableForLanguage;
            }

            // 2. No LLM call on tap. A cached answer (target/learned language, model, level, prompt
            //    version, line, word) is attached but hidden: the card opens at rung 1 like any
            //    other, and the first "Show me more" reveals it without a call.
            var cache = _dependencies.Cache;
            var explainer = _dependencies.Explainer;
            var alreadySaved = _dependencies.SavedWords != null && _dependencies.SavedWords.Contains(line.Key, word);
            LlmCard llm;
            if (cache != null && cache.TryGet(WordExplanationKey(settings, line, word), out var cached))
            {
                llm = LlmCard.Cached(cached);
            }
            else if (explainer == null)
            {
                llm = LlmCard.NotInitialised();
            }
            else if (!settings.IsConfigured)
            {
                llm = LlmCard.NotConfigured();
            }
            else
            {
                llm = LlmCard.NotFetched();
            }

            // 3. Free keyless online dictionary fallback: when no local dictionary has the word,
            //    ask the free web dictionary asynchronously; the card opens immediately with
            //    "Looking up the free dictionary…" and updates in place. Phrases are skipped (the
            //    dictionary box is hidden for them unless a pack has the phrase), and a capitalised
            //    English miss is only treated as a name if the free dictionary also has no entry.
            var freeDictionary = _dependencies.FreeDictionary;
            var canFreeLookup = senses.Count == 0 &&
                                !IsPhrase(word) &&
                                freeDictionary != null &&
                                !LanguageCodes.Same(settings.LearnLanguage, settings.TargetLanguage);
            var nameCandidate = canFreeLookup &&
                                settings.LearnsEnglish &&
                                StartsWithUppercase(word);
            var nameSkip = !canFreeLookup &&
                           settings.LearnsEnglish &&
                           wordNetStatus == WordNetStatus.NotFound &&
                           senses.Count == 0 &&
                           !IsPhrase(word) &&
                           StartsWithUppercase(word);
            if (canFreeLookup)
            {
                wordNetStatus = WordNetStatus.Loading;
                dictionaryName = "Free web dictionary";
            }

            context.Send(new StudyMsg.CardShown(
                lookupId,
                new StudyCard(line, word, normalized, lemma, wordNetStatus, senses, llm, alreadySaved, revealDepth: 1, replyOption: intent.ReplyOption, nameSkip: nameSkip, dictionaryName: dictionaryName),
                anchorSeq));
            if (nameSkip)
            {
                context.Publish(new StudyLabel($"Name or made-up word skipped: \"{word}\" in {line.Key} (no AI call)"));
            }

            if (canFreeLookup)
            {
                var request = BeginDictionaryRequest();
                context.Publish(new StudyLabel($"Free dictionary: looking up \"{normalized}\" ({settings.LearnLanguage} → {settings.TargetLanguage})"));
                _ = RequestDictionaryAsync(freeDictionary!, word, normalized, settings.LearnLanguage, settings.TargetLanguage, nameCandidate, lookupId, request, context);
            }
        }

        /// <summary>Advances the open card one reveal step (the primary chip / E key / T for the translation step).</summary>
        private void ExecuteReveal(IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var state = context.State;
            var card = state.Card;
            if (card == null)
            {
                return;
            }

            switch (card.Scope)
            {
                case StudyCardScope.Word:
                    RevealWord(card, state, context);
                    break;
                case StudyCardScope.Sentence:
                    RevealSentence(card, state, context);
                    break;
                case StudyCardScope.Paragraph:
                    RevealParagraph(card, state, context);
                    break;
                case StudyCardScope.RepliesGroup:
                    RevealRepliesGroup(card, state, context);
                    break;
            }
        }

        /// <summary>
        /// Word ladder: 1 → 2 (plain-English rephrase; the first LLM call happens here) → 3 (meaning
        /// in the target language) → 4 (translation of the line). Rungs 3 and 4 come from the same
        /// answer, so revealing them costs no further call. With no AI answer the last rung falls
        /// back to the keyless translator.
        /// </summary>
        private void RevealWord(StudyCard card, StudyState state, IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var depth = card.RevealDepth;
            if (depth >= card.FinalDepth)
            {
                return;
            }

            var lookupId = state.LookupId;
            var settings = _dependencies.Settings;

            if (depth == 1)
            {
                if (card.NameSkip)
                {
                    return; // the card already shows "Name or made-up word — skip"; never a call
                }

                if (card.Llm.HasAnswer)
                {
                    SendRevealed(context, lookupId, card.WithReveal(2));
                    context.Publish(new StudyLabel($"Reveal rung 2 from cache: \"{card.Word}\" in {card.Line.Key}"));
                    return;
                }

                var cache = _dependencies.Cache;
                var explainer = _dependencies.Explainer;
                if (explainer == null)
                {
                    context.Send(new StudyMsg.HintShown(lookupId, "AI client is not initialised."));
                    return;
                }

                if (!settings.IsConfigured || card.Llm.Status == LlmStatus.NotConfigured || card.Llm.Status == LlmStatus.NotInitialised)
                {
                    context.Send(new StudyMsg.HintShown(lookupId, "AI explanation needs Llm.ApiKey in " + _dependencies.ConfigFilePath + "."));
                    return;
                }

                if (card.Llm.Status == LlmStatus.Loading)
                {
                    return;
                }

                var key = WordExplanationKey(settings, card.Line, card.Word);
                var request = BeginRequest();
                SendRevealed(context, lookupId, card.WithReveal(2).WithLlm(LlmCard.Loading()));
                context.Publish(new StudyLabel($"Rung 2: asking the LLM for \"{card.Word}\" in {card.Line.Key}"));
                _ = RequestExplanationAsync(explainer, cache, key, card.Line, card.Word, card.IsReplyOption, lookupId, request, context);
                return;
            }

            if (depth == 2)
            {
                if (card.Llm.Status == LlmStatus.Loading)
                {
                    return;
                }

                if (card.Llm.Status == LlmStatus.Error)
                {
                    // Retry the first call (e.g. after a timeout or a bad key was fixed).
                    var retryExplainer = _dependencies.Explainer;
                    if (retryExplainer == null || !settings.IsConfigured)
                    {
                        return;
                    }

                    var retryKey = WordExplanationKey(settings, card.Line, card.Word);
                    var retryRequest = BeginRequest();
                    SendRevealed(context, lookupId, card.WithLlm(LlmCard.Loading()));
                    context.Publish(new StudyLabel($"Rung 2: retrying the LLM for \"{card.Word}\" in {card.Line.Key}"));
                    _ = RequestExplanationAsync(retryExplainer, _dependencies.Cache, retryKey, card.Line, card.Word, card.IsReplyOption, lookupId, retryRequest, context);
                    return;
                }

                if (!card.Llm.HasAnswer || (card.Llm.Explanation != null && card.Llm.Explanation.IsName))
                {
                    return; // a name flagged by the model stays on the skip note
                }

                SendRevealed(context, lookupId, card.WithReveal(3));
                context.Publish(new StudyLabel($"Reveal rung 3 (meaning in {settings.TargetLanguage}): \"{card.Word}\""));
                return;
            }

            // depth == 3: the translation step.
            var explanation = card.Llm.Explanation;
            if (card.Llm.HasAnswer && explanation != null && explanation.Translation.Length > 0)
            {
                SendRevealed(context, lookupId, card.WithReveal(4));
                context.Publish(new StudyLabel($"Translation shown (language={settings.TargetLanguage}): \"{StudyFormat.Clip(explanation.Translation, 90)}\""));
                return;
            }

            ExecuteTranslate(context);
        }

        /// <summary>
        /// Sentence cards reveal their simple-English explanation at once; the only reveal action is
        /// translating (the Translate button / E): reveal the AI translation when there is one, else
        /// fall back to the keyless translator. On a failed first call the same intent retries it.
        /// </summary>
        private void RevealSentence(StudyCard card, StudyState state, IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var status = card.SentenceStatus ?? LlmStatus.NotConfigured;
            var settings = _dependencies.Settings;
            if (status == LlmStatus.Error)
            {
                var explainer = _dependencies.Explainer;
                if (explainer == null || !settings.IsConfigured)
                {
                    return;
                }

                var lookupId = state.LookupId;
                var key = SentenceKey(settings, card.Line, card.SentenceIndex, card.Sentence);
                var retryRequest = BeginRequest();
                context.Send(new StudyMsg.SentenceUpdated(lookupId, LlmStatus.Loading, null, string.Empty));
                context.Publish(new StudyLabel($"Sentence card: retrying the LLM for \"{StudyFormat.Clip(card.Sentence, 70)}\""));
                _ = RequestSentenceAsync(
                    explainer,
                    _dependencies.SentenceCache,
                    key,
                    card.Line,
                    card.Sentence,
                    card.SentenceContext,
                    card.IsReplyOption,
                    lookupId,
                    retryRequest,
                    context);
                return;
            }

            if (!CanTranslateSentence(card))
            {
                return; // TranslateOnlyReplies: NPC sentence cards stay in the language being learned
            }

            if (card.RevealDepth >= card.FinalDepth)
            {
                return;
            }

            var info = card.SentenceInfo;
            if ((status == LlmStatus.Success || status == LlmStatus.Cached) && info != null && info.Translation.Length > 0)
            {
                SendRevealed(context, state.LookupId, card.WithReveal(card.FinalDepth));
                context.Publish(new StudyLabel($"Translation shown (language={settings.TargetLanguage}): \"{StudyFormat.Clip(info.Translation, 90)}\""));
                return;
            }

            ExecuteTranslate(context);
        }

        /// <summary>
        /// Paragraph cards reveal their explanation at once (depth 1); the translation step (depth 2)
        /// reveals the already-fetched per-sentence translations, falls back to the keyless translator,
        /// and a failed first call is retried by the same intent.
        /// </summary>
        private void RevealParagraph(StudyCard card, StudyState state, IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var status = card.ParagraphStatus ?? LlmStatus.NotConfigured;
            var settings = _dependencies.Settings;
            if (status == LlmStatus.Error)
            {
                var explainer = _dependencies.Explainer;
                if (explainer == null || !settings.IsConfigured)
                {
                    return;
                }

                var retryLookup = state.LookupId;
                var retryKey = ParagraphKey(settings, card.ParagraphSentences);
                var retryRequest = BeginRequest();
                context.Send(new StudyMsg.ParagraphUpdated(retryLookup, LlmStatus.Loading, null, string.Empty));
                context.Publish(new StudyLabel($"Paragraph card: retrying the LLM for {card.Line.Key}"));
                _ = RequestParagraphAsync(explainer, _dependencies.ParagraphCache, retryKey, card.ParagraphSentences, retryLookup, retryRequest, context);
                return;
            }

            if (!CanTranslateSentence(card) || card.RevealDepth >= card.FinalDepth)
            {
                return;
            }

            var info = card.ParagraphInfo;
            if ((status == LlmStatus.Success || status == LlmStatus.Cached) && info != null && info.HasTranslation)
            {
                SendRevealed(context, state.LookupId, card.WithReveal(card.FinalDepth));
                context.Publish(new StudyLabel($"Translation shown (language={settings.TargetLanguage})"));
                return;
            }

            ExecuteTranslate(context);
        }

        /// <summary>Replies-group cards have no ladder; the same intent retries a failed call.</summary>
        private void RevealRepliesGroup(StudyCard card, StudyState state, IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var status = card.RepliesStatus ?? LlmStatus.NotConfigured;
            if (status != LlmStatus.Error)
            {
                return;
            }

            var explainer = _dependencies.Explainer;
            if (explainer == null || !_dependencies.Settings.IsConfigured)
            {
                return;
            }

            var optionTexts = ReplyOptionTexts(card.RepliesLines);
            var lookupId = state.LookupId;
            var key = RepliesGroupKey(_dependencies.Settings, card.RepliesLines);
            var request = BeginRequest();
            context.Send(new StudyMsg.RepliesUpdated(lookupId, LlmStatus.Loading, null, string.Empty));
            context.Publish(new StudyLabel($"Replies card: retrying the LLM for {card.Line.Key}"));
            _ = RequestRepliesGroupAsync(explainer, _dependencies.RepliesGroupCache, key, optionTexts, lookupId, request, context);
        }

        private void ExecuteParagraphRequested(StudyIntent.ParagraphRequested intent, IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var state = context.State;
            var snapshot = ParagraphBuilder.Build(state.Transcript, intent.AnchorSeq);
            var reason = ParagraphBuilder.Reason(snapshot);
            if (snapshot == null || reason.Length > 0)
            {
                context.Send(new StudyMsg.NoticeShown(reason));
                context.Publish(new StudyLabel($"Paragraph card skipped: {reason}"));
                return;
            }

            var current = state.Card;
            if (current != null && current.Scope == StudyCardScope.Paragraph && SameParagraph(current.ParagraphSentences, snapshot.Sentences))
            {
                return; // same paragraph already open: keep the reveal progress
            }

            var line = snapshot.Entries[snapshot.Entries.Count - 1].Line;
            var lookupId = state.LookupId + 1;
            context.Publish(new StudyLabel(
                $"Paragraph card requested: {snapshot.ParagraphId} ({snapshot.Entries.Count} entries, {snapshot.WordCount} words, {snapshot.Sentences.Count} sentences)"));

            var settings = _dependencies.Settings;
            var cache = _dependencies.ParagraphCache;
            var explainer = _dependencies.Explainer;
            ParagraphExplanation? cachedInfo = null;
            LlmStatus status;
            var key = ParagraphKey(settings, snapshot.Sentences);
            var startRequest = false;
            if (cache != null && cache.TryGet(key, out var cached))
            {
                cachedInfo = cached;
                status = LlmStatus.Cached;
            }
            else if (explainer == null)
            {
                status = LlmStatus.NotInitialised;
            }
            else if (!settings.IsConfigured)
            {
                status = LlmStatus.NotConfigured;
            }
            else
            {
                status = LlmStatus.Loading;
                startRequest = true;
            }

            CancelActiveRequest();
            var request = startRequest ? BeginRequest() : null;
            context.Send(new StudyMsg.CardShown(
                lookupId,
                StudyCard.CreateParagraph(line, snapshot.Sentences, status, cachedInfo, string.Empty, revealDepth: 1),
                snapshot.TargetSeq));

            if (startRequest)
            {
                context.Publish(new StudyLabel($"Paragraph card: asking the LLM for {snapshot.ParagraphId}"));
                _ = RequestParagraphAsync(explainer!, cache, key, snapshot.Sentences, lookupId, request!, context);
            }
        }

        private void ExecuteRepliesGroupRequested(IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var state = context.State;
            var options = state.Options;
            if (options == null || options.Count == 0)
            {
                const string reason = "No reply choices on screen";
                context.Send(new StudyMsg.NoticeShown(reason));
                context.Publish(new StudyLabel("Replies card skipped: no reply options on screen"));
                return;
            }

            var lines = new DialogueLine[options.Count];
            for (var i = 0; i < lines.Length; i++)
            {
                lines[i] = options[i];
            }

            var texts = ReplyOptionTexts(lines);
            var lookupId = state.LookupId + 1;
            context.Publish(new StudyLabel($"Replies card requested: {lines.Length} options ({state.Line?.Key ?? "?"})"));

            var settings = _dependencies.Settings;
            var cache = _dependencies.RepliesGroupCache;
            var explainer = _dependencies.Explainer;
            RepliesGroupExplanation? cachedInfo = null;
            LlmStatus status;
            var key = RepliesGroupKey(settings, lines);
            var startRequest = false;
            if (cache != null && cache.TryGet(key, out var cached))
            {
                cachedInfo = cached;
                status = LlmStatus.Cached;
            }
            else if (explainer == null)
            {
                status = LlmStatus.NotInitialised;
            }
            else if (!settings.IsConfigured)
            {
                status = LlmStatus.NotConfigured;
            }
            else
            {
                status = LlmStatus.Loading;
                startRequest = true;
            }

            CancelActiveRequest();
            var request = startRequest ? BeginRequest() : null;
            context.Send(new StudyMsg.CardShown(
                lookupId,
                StudyCard.CreateRepliesGroup(state.Line, lines, status, cachedInfo, string.Empty),
                null));

            if (startRequest)
            {
                context.Publish(new StudyLabel("Replies card: asking the LLM"));
                _ = RequestRepliesGroupAsync(explainer!, cache, key, texts, lookupId, request!, context);
            }
        }

        private static IReadOnlyList<string> ReplyOptionTexts(IReadOnlyList<DialogueLine> options)
        {
            var texts = new List<string>(options.Count);
            foreach (var option in options)
            {
                texts.Add(option.Text);
            }

            return texts;
        }

        private static string ParagraphIdOf(IReadOnlyList<ParagraphSentence> sentences)
        {
            var builder = new System.Text.StringBuilder();
            var lastSeq = int.MinValue;
            foreach (var sentence in sentences)
            {
                if (sentence.EntrySeq == lastSeq)
                {
                    continue;
                }

                lastSeq = sentence.EntrySeq;
                if (builder.Length > 0)
                {
                    builder.Append('-');
                }

                builder.Append(sentence.EntryLine.Key);
            }

            return builder.ToString();
        }

        private static string ParagraphKey(LlmSettings settings, IReadOnlyList<ParagraphSentence> sentences)
        {
            return ParagraphCache.BuildKey(
                settings.TargetLanguage,
                settings.ActiveModel,
                ParagraphIdOf(sentences),
                StudyPrompts.NormalizeLevel(settings.LearnerLevel),
                StudyPrompts.Version,
                settings.LearnLanguage);
        }

        private static string RepliesGroupKey(LlmSettings settings, IReadOnlyList<DialogueLine> options)
        {
            var builder = new System.Text.StringBuilder();
            foreach (var option in options)
            {
                if (builder.Length > 0)
                {
                    builder.Append('-');
                }

                builder.Append(option.Key);
            }

            return RepliesGroupCache.BuildKey(
                settings.TargetLanguage,
                settings.ActiveModel,
                builder.ToString(),
                StudyPrompts.NormalizeLevel(settings.LearnerLevel),
                StudyPrompts.Version,
                settings.LearnLanguage);
        }

        private static bool SameParagraph(IReadOnlyList<ParagraphSentence> a, IReadOnlyList<ParagraphSentence> b)
        {
            if (a.Count != b.Count)
            {
                return false;
            }

            for (var i = 0; i < a.Count; i++)
            {
                if (a[i].EntrySeq != b[i].EntrySeq ||
                    a[i].SentenceIndexInEntry != b[i].SentenceIndexInEntry ||
                    a[i].Text != b[i].Text)
                {
                    return false;
                }
            }

            return true;
        }

        private static string ParagraphTextOf(StudyCard card)
        {
            var builder = new System.Text.StringBuilder();
            foreach (var sentence in card.ParagraphSentences)
            {
                if (sentence.Text.Length == 0)
                {
                    continue;
                }

                if (builder.Length > 0)
                {
                    builder.Append(' ');
                }

                builder.Append(sentence.Text);
            }

            return builder.ToString();
        }

        /// <summary>
        /// Explicit Save on the open word/phrase card: snapshots what the card shows right now into
        /// the local saved-word list. Nothing is written by tapping a word or opening a card. A new
        /// save closes the panel when CloseAfterSave is on; an already-saved word keeps it open and
        /// shows the note under the card header.
        /// </summary>
        private void ExecuteSaveCard(IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var state = context.State;
            var card = state.Card;
            if (card == null || !card.CanBeSaved)
            {
                return; // paragraphs and replies-group cards are lookup-only
            }

            if (card.Scope == StudyCardScope.Sentence)
            {
                ExecuteSaveSentenceCard(state, card, context);
                return;
            }

            var words = _dependencies.SavedWords;
            if (words == null)
            {
                context.Publish(new StudyLabel("Save unavailable: the word list could not be opened"));
                context.Send(new StudyMsg.CardSaved(state.LookupId, card.Saved, "Saving is not available: the word list could not be opened."));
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
                context.Send(new StudyMsg.CardSaved(state.LookupId, card.Saved, "Save failed — see the log."));
                return;
            }

            var saved = card.Saved || result.Added || result.Outcome == SaveOutcome.Duplicate;
            var waitingForDictionary = card.WordNetStatus == WordNetStatus.Loading;
            var waitingForAi = result.Added && card.Llm.Status == LlmStatus.Loading;
            var waitingForAnswer = waitingForDictionary || waitingForAi;
            var waitingNote = waitingForDictionary
                ? " The free dictionary answer will be added when it arrives."
                : " The AI answer will be added when it arrives.";
            var note = waitingForAnswer ? result.Note + waitingNote : result.Note;
            context.Send(new StudyMsg.CardSaved(state.LookupId, saved, note));
            if (_dependencies.AnkiConnect != null && result.Word != null && !waitingForAnswer)
            {
                // Fire-and-forget: a slow or closed Anki app never blocks saving the row locally.
                // A save made while the AI or free-dictionary answer is still loading is synced
                // once the answer lands and fills the row (so the note is never left without a back).
                ScheduleAnkiSyncForCard(card, context);
            }

            switch (result.Outcome)
            {
                case SaveOutcome.Saved:
                    context.Publish(new StudyLabel(
                        $"Saved word \"{card.Word}\" from {card.Line.Key} to the word list (#{result.TotalCount}): \"{StudyFormat.Clip(card.Line.Text, 60)}\""));
                    // Keep the panel open while the AI or free-dictionary answer is still loading:
                    // its arrival fills the row's answers/gloss so closing now would strand a partial row.
                    if (_dependencies.CloseAfterSave && !waitingForAnswer)
                    {
                        context.Send(StudyMsg.PanelClosed.Instance);
                        context.Publish(new StudyLabel("Panel closed after save"));
                    }

                    break;

                case SaveOutcome.Duplicate:
                    context.Publish(new StudyLabel($"Already saved: \"{card.Word}\" in {card.Line.Key}"));
                    break;
            }
        }

        /// <summary>
        /// Explicit Save on the open sentence card: snapshots the revealed sentence answers into the
        /// saved sentence list. Keeps the panel open while the AI answer is still loading so the
        /// row can be filled when it arrives; otherwise CloseAfterSave closes it like a word save.
        /// </summary>
        private void ExecuteSaveSentenceCard(StudyState state, StudyCard card, IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var words = _dependencies.SavedWords;
            if (words == null)
            {
                context.Publish(new StudyLabel("Save unavailable: the word list could not be opened"));
                context.Send(new StudyMsg.CardSaved(state.LookupId, card.Saved, "Saving is not available: the word list could not be opened."));
                return;
            }

            SentenceSaveResult result;
            try
            {
                result = words.SaveSentence(SavedSentenceRequest.FromCard(card, _dependencies.Settings.TargetLanguage));
            }
            catch (Exception e)
            {
                context.Publish(new StudyLabel("Save failed: " + e.Message));
                context.Send(new StudyMsg.CardSaved(state.LookupId, card.Saved, "Save failed — see the log."));
                return;
            }

            var saved = card.Saved || result.Added || result.Outcome == SaveOutcome.Duplicate;
            var waitingForAi = result.Added && card.SentenceStatus == LlmStatus.Loading;
            var note = waitingForAi ? result.Note + " The AI answer will be added when it arrives." : result.Note;
            context.Send(new StudyMsg.CardSaved(state.LookupId, saved, note));
            if (_dependencies.AnkiConnect != null && result.Sentence != null && !waitingForAi)
            {
                ScheduleAnkiSyncForCard(card, context);
            }

            switch (result.Outcome)
            {
                case SaveOutcome.Saved:
                    context.Publish(new StudyLabel(
                        $"Saved sentence \"{StudyFormat.Clip(card.Sentence, 60)}\" from {card.Line.Key} to the sentence list (#{result.TotalCount})"));
                    if (_dependencies.CloseAfterSave && !waitingForAi)
                    {
                        context.Send(StudyMsg.PanelClosed.Instance);
                        context.Publish(new StudyLabel("Panel closed after save"));
                    }

                    break;

                case SaveOutcome.Duplicate:
                    context.Publish(new StudyLabel($"Already saved: \"{StudyFormat.Clip(card.Sentence, 60)}\" in {card.Line.Key}"));
                    break;
            }
        }

        private void ExecuteSentenceRequested(StudyIntent.SentenceRequested intent, IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context, string? focusWord = null)
        {
            var line = intent.Line;
            var sentences = SentenceSplitter.Split(line.Text);
            var eligible = new List<KeyValuePair<int, string>>(); // original sentence index -> text
            string? firstReason = null;
            for (var i = 0; i < sentences.Count; i++)
            {
                var candidate = sentences[i];
                var reason = SentenceEligibility.Reason(candidate, line.Speaker);
                if (reason.Length == 0)
                {
                    eligible.Add(new KeyValuePair<int, string>(i, candidate));
                }
                else if (firstReason == null)
                {
                    firstReason = reason;
                }
            }

            if (eligible.Count == 0)
            {
                // Inert: "Yes?", interjections, onomatopoeia, short skill-voice lines. No card, no call.
                var notice = firstReason ?? SentenceEligibility.TooShortReason;
                context.Send(new StudyMsg.NoticeShown(notice));
                context.Publish(new StudyLabel($"Sentence card skipped for {line.Key}: {notice} (\"{StudyFormat.Clip(line.Text, 60)}\")"));
                return;
            }

            // First press opens the first eligible sentence (or, when coming from a word card,
            // the sentence that contains that word); pressing again on the same line cycles the
            // eligible sentences. Re-requesting the only eligible sentence of the open card is a
            // no-op, so its reveal progress is not thrown away.
            var index = 0;
            var current = context.State.Card;
            if (intent.SentenceIndex.HasValue)
            {
                // Drill-down from a paragraph card: open the requested sentence of this line.
                var wanted = intent.SentenceIndex.Value;
                for (var i = 0; i < eligible.Count; i++)
                {
                    if (eligible[i].Key == wanted)
                    {
                        index = i;
                        break;
                    }
                }
            }
            else if (current != null &&
                     current.Scope == StudyCardScope.Sentence &&
                     StudyReducer.SameLine(current.Line, line))
            {
                if (eligible.Count == 1)
                {
                    return;
                }

                index = (current.SentenceIndex + 1) % eligible.Count;
            }
            else if (!string.IsNullOrEmpty(focusWord))
            {
                var match = FindEligibleSentenceWithWord(eligible, focusWord!);
                if (match >= 0)
                {
                    index = match;
                }
            }

            var sentence = eligible[index].Value;
            var previousSentence = eligible[index].Key > 0 ? sentences[eligible[index].Key - 1] : string.Empty;
            var lookupId = context.State.LookupId + 1;
            context.Publish(new StudyLabel(
                $"Sentence card requested: {line.Key} sentence {index + 1}/{eligible.Count} (\"{StudyFormat.Clip(sentence, 80)}\")"));

            // One click opens the sentence card with the simple-English explanation at once (cached
            // instantly, otherwise the single LLM call starts right away). Translation stays hidden
            // until the reader presses the Translate button (RevealDepth 2 -> FinalDepth 3).
            var settings = _dependencies.Settings;
            var cache = _dependencies.SentenceCache;
            var explainer = _dependencies.Explainer;
            SentenceExplanation? cachedInfo = null;
            LlmStatus status;
            var key = SentenceKey(settings, line, index, sentence);
            var startRequest = false;
            if (cache != null && cache.TryGet(key, out var cached))
            {
                cachedInfo = cached;
                status = LlmStatus.Cached;
            }
            else if (explainer == null)
            {
                status = LlmStatus.NotInitialised;
            }
            else if (!settings.IsConfigured)
            {
                status = LlmStatus.NotConfigured;
            }
            else
            {
                status = LlmStatus.Loading;
                startRequest = true;
            }

            // Cycling the open card's line keeps its anchor; a fresh request uses the intent's anchor
            // (null for reply options and for the newest line, which places the card after the log).
            var anchorSeq = intent.AnchorSeq ??
                (current != null && current.Scope == StudyCardScope.Sentence && StudyReducer.SameLine(current.Line, line)
                    ? context.State.CardAnchorSeq
                    : null);
            var alreadySaved = _dependencies.SavedWords != null && _dependencies.SavedWords.ContainsSentence(line.Key, sentence);
            CancelActiveRequest(); // a new card supersedes the previous lookup in flight
            var request = startRequest ? BeginRequest() : null;
            context.Send(new StudyMsg.CardShown(
                lookupId,
                StudyCard.CreateSentence(line, sentence, index, eligible.Count, status, cachedInfo, string.Empty, revealDepth: 2, replyOption: intent.ReplyOption, context: previousSentence, saved: alreadySaved),
                anchorSeq));

            if (startRequest)
            {
                context.Publish(new StudyLabel($"Sentence card: asking the LLM for \"{StudyFormat.Clip(sentence, 70)}\""));
                _ = RequestSentenceAsync(
                    explainer!,
                    cache,
                    key,
                    line,
                    sentence,
                    previousSentence,
                    intent.ReplyOption,
                    lookupId,
                    request!,
                    context);
            }
        }

        /// <summary>True when the card may be translated: always for word cards; sentence/paragraph cards only your own replies when TranslateOnlyReplies is on; never replies-group cards.</summary>
        private bool CanTranslateSentence(StudyCard card)
        {
            if (card.Scope == StudyCardScope.RepliesGroup)
            {
                return false;
            }

            if (card.Scope == StudyCardScope.Word)
            {
                return true;
            }

            return !_dependencies.TranslateOnlyReplies || card.IsReplyOption;
        }

        private void ExecuteTranslate(IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var card = context.State.Card;
            if (card == null || card.TranslationStatus == LlmStatus.Loading)
            {
                return; // one translation request at a time (a second click while loading is ignored)
            }

            if (!CanTranslateSentence(card))
            {
                return; // TranslateOnlyReplies: the Translate button of NPC sentence cards is hidden
            }

            var lookupId = context.State.LookupId;
            var text = TrimQuotes(card.Scope == StudyCardScope.Word
                ? card.Line.Text
                : card.Scope == StudyCardScope.Paragraph
                    ? ParagraphTextOf(card)
                    : card.Sentence);
            var translator = _dependencies.Translator;
            if (translator == null)
            {
                context.Send(new StudyMsg.TranslationUpdated(lookupId, LlmStatus.Error, string.Empty, "Translator is not available."));
                return;
            }

            var language = _dependencies.Settings.TargetLanguage;
            var sourceLanguage = _dependencies.Settings.LearnLanguage;
            var request = BeginRequest();
            context.Publish(new StudyLabel($"Translating {card.Scope.ToString().ToLowerInvariant()} text into {language}…"));
            context.Send(new StudyMsg.TranslationUpdated(lookupId, LlmStatus.Loading, string.Empty, string.Empty));
            _ = TranslateAsync(translator, text, sourceLanguage, language, lookupId, request, context);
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

        private async Task TranslateAsync(
            ITranslator translator,
            string text,
            string sourceLanguage,
            string targetLanguage,
            int lookupId,
            CancellationTokenSource request,
            IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var cancellationToken = request.Token;
            string translated;
            try
            {
                translated = await translator.TranslateAsync(text, sourceLanguage, targetLanguage, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                FinishRequest(request);
                context.Publish(new StudyLabel("Translation cancelled (card closed, replaced or superseded)"));
                // If the card is still open (e.g. an AI retry superseded this translation), clear
                // the Loading state so the card does not stay stuck on "Translating…".
                context.Synchronized(state =>
                {
                    if (CurrentOpenCard(state, lookupId) != null)
                    {
                        context.Send(new StudyMsg.TranslationUpdated(lookupId, LlmStatus.Error, string.Empty, "Cancelled."));
                    }

                    return true;
                });
                return;
            }
            catch (Exception e)
            {
                FinishRequest(request);
                context.Publish(new StudyLabel("Translation failed: " + e.Message));
                context.Send(new StudyMsg.TranslationUpdated(lookupId, LlmStatus.Error, string.Empty, e.Message));
                return;
            }

            FinishRequest(request);

            // Guard + side effects + Send are one atomic step under the store lock: a close/new
            // tap can never slip between "still current" and the label / saved-row update.
            context.Synchronized(state =>
            {
                var card = CurrentOpenCard(state, lookupId);
                if (card != null)
                {
                    context.Publish(new StudyLabel($"Translation shown (language={targetLanguage}): \"{StudyFormat.Clip(translated, 90)}\""));
                    if (card.Saved)
                    {
                        var withTranslation = card.WithTranslation(LlmStatus.Success, translated, string.Empty);
                        UpdateSavedCard(withTranslation.WithReveal(withTranslation.FinalDepth), context);
                    }
                }

                context.Send(new StudyMsg.TranslationUpdated(lookupId, LlmStatus.Success, translated, string.Empty));
                return true;
            });
        }

        private void ExecuteExplainGrammar(IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var card = context.State.Card;
            if (card == null)
            {
                return;
            }

            if (card.Scope == StudyCardScope.Word)
            {
                // The sentence card is the explanation surface (gist, grammar, notice…). In a
                // multi-sentence line open the sentence that contains the looked-up word/phrase,
                // not always the first sentence.
                ExecuteSentenceRequested(
                    new StudyIntent.SentenceRequested(card.Line, context.State.CardAnchorSeq, card.IsReplyOption),
                    context,
                    card.Word);
                return;
            }

            if (card.Scope != StudyCardScope.Sentence)
            {
                return;
            }

            var status = card.SentenceStatus ?? LlmStatus.NotConfigured;
            if (status == LlmStatus.NotConfigured || status == LlmStatus.NotInitialised)
            {
                context.Send(new StudyMsg.HintShown(
                    context.State.LookupId,
                    "Grammar explanation needs Llm.ApiKey in " + _dependencies.ConfigFilePath + "."));
            }
        }

        private async Task RequestSentenceAsync(
            IExplainer explainer,
            SentenceCache? cache,
            string key,
            DialogueLine line,
            string sentence,
            string contextText,
            bool replyOption,
            int lookupId,
            CancellationTokenSource request,
            IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var cancellationToken = request.Token;
            SentenceExplanation answer;
            try
            {
                answer = await explainer.ExplainSentenceAsync(line.Speaker, sentence, contextText, replyOption, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested(); // a cancel race must not cache the answer
                if (cache != null)
                {
                    cache.Set(key, answer);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                FinishRequest(request);
                context.Publish(new StudyLabel($"Sentence request cancelled: \"{StudyFormat.Clip(sentence, 60)}\""));
                return;
            }
            catch (Exception e)
            {
                FinishRequest(request);
                context.Publish(new StudyLabel("Sentence card failed: " + e.Message));
                // A sentence saved while loading is pushed to AnkiConnect now, with what was saved
                // (there is no AI explanation to wait for after an error).
                context.Synchronized(state =>
                {
                    var card = CurrentOpenCard(state, lookupId, StudyCardScope.Sentence);
                    if (card != null && card.Saved)
                    {
                        ScheduleAnkiSyncForCard(card, context);
                    }

                    return true;
                });
                context.Send(new StudyMsg.SentenceUpdated(lookupId, LlmStatus.Error, null, e.Message));
                return;
            }

            FinishRequest(request);

            context.Synchronized(state =>
            {
                var card = CurrentOpenCard(state, lookupId, StudyCardScope.Sentence);
                if (card != null)
                {
                    context.Publish(new StudyLabel(
                        $"Sentence card shown (cache=False, language={_dependencies.Settings.TargetLanguage}): " +
                        $"gist=\"{StudyFormat.Clip(answer.Gist, 60)}\" translation=\"{StudyFormat.Clip(answer.Translation, 60)}\""));
                    if (card.Saved)
                    {
                        UpdateSavedCard(card.WithSentence(LlmStatus.Success, answer, string.Empty), context);
                    }
                }

                context.Send(new StudyMsg.SentenceUpdated(lookupId, LlmStatus.Success, answer));
                return true;
            });
        }

        private async Task RequestParagraphAsync(
            IExplainer explainer,
            ParagraphCache? cache,
            string key,
            IReadOnlyList<ParagraphSentence> sentences,
            int lookupId,
            CancellationTokenSource request,
            IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var cancellationToken = request.Token;
            ParagraphExplanation answer;
            try
            {
                answer = await explainer.ExplainParagraphAsync(sentences, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                cache?.Set(key, answer);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                FinishRequest(request);
                context.Publish(new StudyLabel($"Paragraph request cancelled ({ParagraphIdOf(sentences)})"));
                return;
            }
            catch (Exception e)
            {
                FinishRequest(request);
                context.Publish(new StudyLabel("Paragraph card failed: " + e.Message));
                context.Send(new StudyMsg.ParagraphUpdated(lookupId, LlmStatus.Error, null, e.Message));
                return;
            }

            FinishRequest(request);
            context.Synchronized(state =>
            {
                var card = CurrentOpenCard(state, lookupId, StudyCardScope.Paragraph);
                if (card != null)
                {
                    context.Publish(new StudyLabel(
                        $"Paragraph card shown (cache=False, language={_dependencies.Settings.LearnLanguage}): gist=\"{StudyFormat.Clip(answer.Gist, 60)}\""));
                }

                context.Send(new StudyMsg.ParagraphUpdated(lookupId, LlmStatus.Success, answer));
                return true;
            });
        }

        private async Task RequestRepliesGroupAsync(
            IExplainer explainer,
            RepliesGroupCache? cache,
            string key,
            IReadOnlyList<string> options,
            int lookupId,
            CancellationTokenSource request,
            IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var cancellationToken = request.Token;
            RepliesGroupExplanation answer;
            try
            {
                answer = await explainer.ExplainRepliesGroupAsync(options, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                cache?.Set(key, answer);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                FinishRequest(request);
                context.Publish(new StudyLabel("Replies request cancelled"));
                return;
            }
            catch (Exception e)
            {
                FinishRequest(request);
                context.Publish(new StudyLabel("Replies card failed: " + e.Message));
                context.Send(new StudyMsg.RepliesUpdated(lookupId, LlmStatus.Error, null, e.Message));
                return;
            }

            FinishRequest(request);
            context.Synchronized(state =>
            {
                var card = CurrentOpenCard(state, lookupId, StudyCardScope.RepliesGroup);
                if (card != null)
                {
                    context.Publish(new StudyLabel(
                        $"Replies card shown (cache=False, language={_dependencies.Settings.LearnLanguage}): difference=\"{StudyFormat.Clip(answer.Difference, 60)}\""));
                }

                context.Send(new StudyMsg.RepliesUpdated(lookupId, LlmStatus.Success, answer));
                return true;
            });
        }

        private async Task RequestExplanationAsync(
            IExplainer explainer,
            ExplanationCache? cache,
            string key,
            DialogueLine line,
            string word,
            bool replyOption,
            int lookupId,
            CancellationTokenSource request,
            IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var cancellationToken = request.Token;
            LlmExplanation answer;
            try
            {
                answer = await explainer.ExplainAsync(line.Speaker, line.Text, word, replyOption, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested(); // a cancel race must not cache the answer

                // Cache even if the panel moved on, so the next tap on this word is instant.
                // (A cancelled request never gets here, so an abandoned call is not cached.)
                cache?.Set(key, answer);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                FinishRequest(request);
                context.Publish(new StudyLabel($"LLM request cancelled: \"{word}\" in {line.Key}"));
                return;
            }
            catch (Exception e)
            {
                FinishRequest(request);
                context.Synchronized(state =>
                {
                    var card = CurrentOpenCard(state, lookupId, StudyCardScope.Word);
                    if (card != null && card.Saved)
                    {
                        ScheduleAnkiSyncForCard(card, context);
                    }

                    return true;
                });
                context.Send(new StudyMsg.LlmUpdated(lookupId, LlmCard.Error(e.Message)));
                return;
            }

            FinishRequest(request);

            var updatedLlm = LlmCard.Success(answer);
            context.Synchronized(state =>
            {
                // Guard + side effects + Send are atomic: a fresh answer is logged and completes a
                // saved row only while it is still the current word card of an open panel.
                var card = CurrentOpenCard(state, lookupId, StudyCardScope.Word);
                if (card != null)
                {
                    context.Publish(new StudyLabel(ShownLog(answer, fromCache: false, _dependencies.Settings.TargetLanguage)));
                    if (card.Saved)
                    {
                        UpdateSavedCard(card.WithLlm(updatedLlm), context);
                    }
                }

                context.Send(new StudyMsg.LlmUpdated(lookupId, updatedLlm));
                return true;
            });
        }

        private async Task RequestDictionaryAsync(
            IDictionaryLookup lookup,
            string word,
            string normalized,
            string sourceLanguage,
            string targetLanguage,
            bool nameCandidate,
            int lookupId,
            CancellationTokenSource request,
            IStoreContext<StudyState, StudyMsg, StudyAction, StudyLabel> context)
        {
            var cancellationToken = request.Token;
            IReadOnlyList<WordNetSense> senses;
            try
            {
                senses = await lookup.LookupAsync(word, sourceLanguage, targetLanguage, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                FinishDictionaryRequest(request);
                context.Publish(new StudyLabel($"Free dictionary request cancelled: \"{word}\""));
                return;
            }
            catch (Exception e)
            {
                FinishDictionaryRequest(request);
                context.Publish(new StudyLabel("Free dictionary failed: " + e.Message));
                context.Synchronized(state =>
                {
                    var card = CurrentOpenCard(state, lookupId, StudyCardScope.Word);
                    if (card != null && card.Saved)
                    {
                        // The card asked to wait for the dictionary before syncing; release that
                        // wait now so the saved row (without a gloss) still reaches Anki.
                        UpdateSavedCard(card, context);
                    }

                    context.Send(new StudyMsg.DictionaryUpdated(lookupId, WordNetStatus.Failed, Array.Empty<WordNetSense>(), normalized, "Free web dictionary"));
                    return true;
                });
                return;
            }

            FinishDictionaryRequest(request);
            var status = senses.Count > 0 ? WordNetStatus.Found : WordNetStatus.NotFound;
            var sourceName = senses.Count > 0 ? "Free web dictionary" : string.Empty;
            var nameSkipAfter = senses.Count == 0 && nameCandidate;
            context.Synchronized(state =>
            {
                var card = CurrentOpenCard(state, lookupId, StudyCardScope.Word);
                if (card != null)
                {
                    var updated = card.WithDictionary(status, senses, normalized, sourceName, nameSkipAfter);
                    context.Publish(new StudyLabel(senses.Count > 0
                        ? $"Free dictionary: {senses.Count} sense(s) for \"{normalized}\" ({targetLanguage})"
                        : $"Free dictionary: no entry for \"{normalized}\" ({sourceLanguage} → {targetLanguage})"));
                    if (card.Saved)
                    {
                        UpdateSavedCard(updated, context);
                    }
                }

                context.Send(new StudyMsg.DictionaryUpdated(lookupId, status, senses, normalized, sourceName, nameSkipAfter));
                return true;
            });
        }

        private static string WordExplanationKey(LlmSettings settings, DialogueLine line, string word)
        {
            return ExplanationCache.BuildKey(
                settings.TargetLanguage,
                settings.ActiveModel,
                line.Key,
                word,
                StudyPrompts.NormalizeLevel(settings.LearnerLevel),
                StudyPrompts.Version,
                settings.LearnLanguage);
        }

        private static string SentenceKey(LlmSettings settings, DialogueLine line, int index, string sentence)
        {
            return SentenceCache.BuildKey(
                settings.TargetLanguage,
                settings.ActiveModel,
                line.Key,
                index,
                sentence,
                StudyPrompts.NormalizeLevel(settings.LearnerLevel),
                StudyPrompts.Version,
                settings.LearnLanguage);
        }

        /// <summary>
        /// Index (into the eligible-sentence list) of the first sentence that contains
        /// <paramref name="word"/> as a whole-word sequence (case-insensitive, a phrase matches
        /// its words in order), or -1 when no eligible sentence contains it.
        /// </summary>
        private static int FindEligibleSentenceWithWord(IReadOnlyList<KeyValuePair<int, string>> eligible, string word)
        {
            var phrase = new List<string>(DialogueTokenizer.Words(word));
            if (phrase.Count == 0)
            {
                return -1;
            }

            for (var i = 0; i < eligible.Count; i++)
            {
                var words = new List<string>(DialogueTokenizer.Words(eligible[i].Value));
                for (var start = 0; start + phrase.Count <= words.Count; start++)
                {
                    var matches = true;
                    for (var j = 0; j < phrase.Count; j++)
                    {
                        if (!string.Equals(words[start + j], phrase[j], StringComparison.OrdinalIgnoreCase))
                        {
                            matches = false;
                            break;
                        }
                    }

                    if (matches)
                    {
                        return i;
                    }
                }
            }

            return -1;
        }

        private static bool IsPhrase(string word)
        {
            var count = 0;
            foreach (var _ in DialogueTokenizer.Words(word))
            {
                if (++count > 1)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool StartsWithUppercase(string word)
        {
            foreach (var c in word)
            {
                if (char.IsLetter(c))
                {
                    return char.IsUpper(c);
                }
            }

            return false;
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

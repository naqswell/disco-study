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
    }

    /// <summary>Game-free dependencies of the study store, wired once by the plugin.</summary>
    public sealed class StudyDependencies
    {
        public StudyDependencies(
            LlmSettings settings,
            WordNetDictionary? dictionary = null,
            ExplanationCache? cache = null,
            IExplainer? explainer = null,
            string configFilePath = "")
        {
            Settings = settings ?? throw new ArgumentNullException(nameof(settings));
            Dictionary = dictionary;
            Cache = cache;
            Explainer = explainer;
            ConfigFilePath = configFilePath ?? string.Empty;
        }

        public LlmSettings Settings { get; }

        public WordNetDictionary? Dictionary { get; }

        public ExplanationCache? Cache { get; }

        public IExplainer? Explainer { get; }

        /// <summary>Shown in the "LLM is not configured" message, e.g. "BepInEx/config/dev.discostudy.plugin.cfg".</summary>
        public string ConfigFilePath { get; }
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
            public Open(DialogueLine? line, IReadOnlyList<DialogueLine>? options)
            {
                Line = line;
                Options = options;
            }

            public DialogueLine? Line { get; }

            public IReadOnlyList<DialogueLine>? Options { get; }
        }

        /// <summary>
        /// The captured dialogue moved on (new spoken line and/or new reply options) while the
        /// panel stays open. The store updates the panel in place; a new line clears the card.
        /// </summary>
        public sealed class CaptureChanged : StudyIntent
        {
            public CaptureChanged(DialogueLine? line, IReadOnlyList<DialogueLine>? options)
            {
                Line = line;
                Options = options;
            }

            public DialogueLine? Line { get; }

            public IReadOnlyList<DialogueLine>? Options { get; }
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
            public WordTapped(DialogueLine line, string word)
            {
                Line = line ?? throw new ArgumentNullException(nameof(line));
                Word = word ?? string.Empty;
            }

            public DialogueLine Line { get; }

            public string Word { get; }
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
            public PanelOpened(DialogueLine? line, IReadOnlyList<DialogueLine> options)
            {
                Line = line;
                Options = options ?? Array.Empty<DialogueLine>();
            }

            public DialogueLine? Line { get; }

            public IReadOnlyList<DialogueLine> Options { get; }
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
            public CaptureChanged(DialogueLine? line, IReadOnlyList<DialogueLine> options)
            {
                Line = line;
                Options = options ?? Array.Empty<DialogueLine>();
            }

            public DialogueLine? Line { get; }

            public IReadOnlyList<DialogueLine> Options { get; }
        }

        public sealed class CardShown : StudyAction
        {
            public CardShown(int lookupId, StudyCard card)
            {
                LookupId = lookupId;
                Card = card ?? throw new ArgumentNullException(nameof(card));
            }

            public int LookupId { get; }

            public StudyCard Card { get; }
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

                case StudyIntent.WordTapped tapped:
                    ExecuteWordTapped(tapped, context);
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

            var line = intent.Line;
            context.Send(new StudyAction.PanelOpened(line, options));
            context.Publish(new StudyLabel(line == null
                ? $"Panel opened (no line captured yet, replies={options.Length})"
                : $"Panel opened for line {line.Key} (\"{StudyFormat.Clip(line.Text, 80)}\", replies={options.Length})"));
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

            var line = intent.Line;
            if (StudyReducer.SameLine(context.State.Line, line) && StudyReducer.SameOptions(context.State.Options, options))
            {
                return;
            }

            context.Send(new StudyAction.CaptureChanged(line, options));
            context.Publish(new StudyLabel(line == null
                ? $"Panel updated (no line, replies={options.Length})"
                : $"Panel updated for line {line.Key} (\"{StudyFormat.Clip(line.Text, 80)}\", replies={options.Length})"));
        }

        private void ExecuteWordTapped(StudyIntent.WordTapped intent, IStoreContext<StudyState, StudyAction, StudyLabel> context)
        {
            var line = intent.Line;
            var word = intent.Word;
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

            // 2. LLM card, cached per (language, model, line, word).
            var settings = _dependencies.Settings;
            var cache = _dependencies.Cache;
            var explainer = _dependencies.Explainer;
            if (cache == null || explainer == null)
            {
                context.Send(new StudyAction.CardShown(
                    lookupId,
                    new StudyCard(line, word, normalized, lemma, wordNetStatus, senses, LlmCard.NotInitialised())));
                return;
            }

            var key = ExplanationCache.BuildKey(settings.TargetLanguage, settings.Model, line.Key, word);
            if (cache.TryGet(key, out var cached))
            {
                context.Send(new StudyAction.CardShown(
                    lookupId,
                    new StudyCard(line, word, normalized, lemma, wordNetStatus, senses, LlmCard.Cached(cached))));
                context.Publish(new StudyLabel(ShownLog(cached, fromCache: true, settings.TargetLanguage)));
                return;
            }

            if (!settings.IsConfigured)
            {
                context.Send(new StudyAction.CardShown(
                    lookupId,
                    new StudyCard(line, word, normalized, lemma, wordNetStatus, senses, LlmCard.NotConfigured())));
                return;
            }

            context.Send(new StudyAction.CardShown(
                lookupId,
                new StudyCard(line, word, normalized, lemma, wordNetStatus, senses, LlmCard.Loading())));
            _ = RequestExplanationAsync(explainer, cache, key, line, word, lookupId, context);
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

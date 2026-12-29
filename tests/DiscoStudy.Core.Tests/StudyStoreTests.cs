using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DiscoStudy.Core;
using Xunit;

namespace DiscoStudy.Core.Tests
{
    public class StudyStoreTests
    {
        private const string SampleTsv =
            "yes\tn\tan affirmative; \"I was hoping for a yes\"\t\n" +
            "case\tn\ta legal proceeding\tlawsuit, suit, cause\n" +
            "case\tn\ta portable container\t\n" +
            "child\tn\ta young person\tkid, minor\n" +
            "children\tx\tchild\t\n" +
            "go\tv\tmove from one place to another\t\n" +
            "went\tx\tgo\t\n" +
            "hope\tv\tto want something to happen\t\n" +
            "stop\tv\tto come to an end\t\n" +
            "stopped\tx\tstop\t\n" +
            "run\tv\tmove fast on foot\t\n" +
            "run\tv\toperate a machine\tmanage, direct\n" +
            "run\tn\ta score in baseball\t\n";

        private const string ConfigPath = "BepInEx/config/dev.discostudy.plugin.cfg";

        private static readonly DialogueLine Line = new DialogueLine("Kim Kitsuragi", "\"Yes?\"", 29, 121);
        private static readonly DialogueLine Option = new DialogueLine("You", "Ask about the case.", 29, 582);

        private static WordNetDictionary Dictionary() => WordNetDictionary.Load(new StringReader(SampleTsv));

        private static async Task WaitUntilAsync(Func<bool> condition)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!condition())
            {
                if (DateTime.UtcNow >= deadline)
                {
                    throw new TimeoutException("Condition was not met in time.");
                }

                await Task.Delay(5);
            }
        }

        private static LlmSettings ConfiguredSettings() => new LlmSettings
        {
            BaseUrl = "https://llm.example/v1",
            ApiKey = "test-key",
            Model = "test-model",
            TargetLanguage = "Russian",
            LearnerLevel = "B1",
        };

        private sealed class FakeExplainer : IExplainer
        {
            public int Calls { get; private set; }

            public string? LastSpeaker { get; private set; }

            public string? LastLine { get; private set; }

            public string? LastWord { get; private set; }

            public bool LastReplyOption { get; private set; }

            public TaskCompletionSource<LlmExplanation>? Pending { get; set; }

            public Exception? Error { get; set; }

            public LlmExplanation Answer { get; set; } = new LlmExplanation("значение", "What do you want?", "Да?");

            public int SentenceCalls { get; private set; }

            public string? LastSentence { get; private set; }

            public string? LastContext { get; private set; }

            public bool LastSentenceReplyOption { get; private set; }

            public SentenceExplanation SentenceAnswer { get; set; } =
                new SentenceExplanation("Is that so?", new[] { new SentenceChunk("Yes?", "a short question") }, "neutral", "short question", "rising intonation", "Да?");

            public Exception? SentenceError { get; set; }

            public Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default)
            {
                SentenceCalls++;
                LastSentence = sentence;
                LastContext = context;
                LastSentenceReplyOption = replyOption;
                if (SentenceError != null)
                {
                    return Task.FromException<SentenceExplanation>(SentenceError);
                }

                return Task.FromResult(SentenceAnswer);
            }

            public Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default)
            {
                Calls++;
                LastSpeaker = speaker;
                LastLine = line;
                LastWord = word;
                LastReplyOption = replyOption;
                if (Pending != null)
                {
                    return Pending.Task;
                }

                return Error != null
                    ? Task.FromException<LlmExplanation>(Error)
                    : Task.FromResult(Answer);
            }
        }

        private sealed class TempCache : IDisposable
        {
            public TempCache()
            {
                DirectoryPath = Path.Combine(Path.GetTempPath(), "discostudy-study-store-" + Guid.NewGuid().ToString("N"));
                Cache = new ExplanationCache(DirectoryPath);
            }

            public string DirectoryPath { get; }

            public ExplanationCache Cache { get; }

            public void Dispose()
            {
                try
                {
                    if (Directory.Exists(DirectoryPath))
                    {
                        Directory.Delete(DirectoryPath, true);
                    }
                }
                catch (IOException)
                {
                }
            }
        }

        private sealed class Harness : IDisposable
        {
            public Harness(StudyDependencies dependencies)
            {
                Store = new StudyStore(dependencies);
                Store.Observe(States.Add);
                Store.ObserveLabels(label => Labels.Add(label.Message));
            }

            public StudyStore Store { get; }

            public List<StudyState> States { get; } = new List<StudyState>();

            public List<string> Labels { get; } = new List<string>();

            public StudyState State => Store.State;

            public async Task<StudyState> WaitForAsync(Func<StudyState, bool> predicate)
            {
                var reached = new TaskCompletionSource<StudyState>(TaskCreationOptions.RunContinuationsAsynchronously);
                using var subscription = Store.Observe(state =>
                {
                    if (predicate(state))
                    {
                        reached.TrySetResult(state);
                    }
                });
                return await reached.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }

            public void Dispose() => Store.Dispose();
        }

        [Fact]
        public void Initial_state_is_closed_with_an_empty_panel()
        {
            using var h = new Harness(new StudyDependencies(ConfiguredSettings()));

            Assert.Single(h.States);
            Assert.False(h.State.IsOpen);
            Assert.Null(h.State.Line);
            Assert.Empty(h.State.Options);
            Assert.Null(h.State.Card);
            Assert.Equal("Disco Study", StudyFormat.Title(h.State));
        }

        [Fact]
        public void Open_shows_line_and_options_copies_them_and_clears_the_card()
        {
            var settings = ConfiguredSettings();
            settings.ApiKey = string.Empty;
            using var h = new Harness(new StudyDependencies(settings, Dictionary(), null, null, ConfigPath));
            var options = new[] { Option };

            h.Store.Dispatch(new StudyIntent.Open(Line, options));
            h.Store.Dispatch(new StudyIntent.WordTapped(Line, "Yes"));
            Assert.NotNull(h.State.Card);

            options[0] = new DialogueLine("You", "Changed", 29, 999);
            Assert.Same(Option, h.State.Options[0]);

            h.Store.Dispatch(StudyIntent.Close.Instance);
            Assert.False(h.State.IsOpen);

            h.Store.Dispatch(new StudyIntent.Open(Line, new[] { Option }));

            Assert.True(h.State.IsOpen);
            Assert.Same(Line, h.State.Line);
            Assert.Single(h.State.Options);
            Assert.Same(Option, h.State.Options[0]);
            Assert.Null(h.State.Card);
            Assert.Equal("Disco Study · Kim Kitsuragi", StudyFormat.Title(h.State));
            Assert.Contains(h.Labels, l => l.StartsWith("Panel opened for line 29:121", StringComparison.Ordinal));
            Assert.Contains("Panel closed", h.Labels);
        }

        [Fact]
        public void Open_without_a_line_still_opens_with_placeholders()
        {
            using var h = new Harness(new StudyDependencies(ConfiguredSettings()));

            h.Store.Dispatch(new StudyIntent.Open(null, Array.Empty<DialogueLine>()));

            Assert.True(h.State.IsOpen);
            Assert.Null(h.State.Line);
            Assert.Empty(h.State.Options);
            Assert.Equal("Disco Study", StudyFormat.Title(h.State));
            Assert.Contains("Panel opened (no line captured yet, replies=0, history=0)", h.Labels);
        }

        [Fact]
        public void Observer_exception_is_reported_and_does_not_interrupt_the_executor()
        {
            var errors = new List<Exception>();
            var labels = new List<string>();
            var settings = ConfiguredSettings();
            settings.ApiKey = string.Empty;
            using var store = new StudyStore(
                new StudyDependencies(settings, Dictionary(), null, null, ConfigPath),
                onObserverError: errors.Add);
            store.Observe(state =>
            {
                if (state.IsOpen)
                {
                    throw new InvalidOperationException("render boom");
                }
            });
            store.ObserveLabels(label => labels.Add(label.Message));

            store.Dispatch(new StudyIntent.Open(Line, new[] { Option }));

            Assert.Single(errors);
            Assert.Equal("render boom", errors[0].Message);
            Assert.True(store.State.IsOpen);
            Assert.Contains(labels, l => l.StartsWith("Panel opened for line 29:121", StringComparison.Ordinal));
        }

        [Fact]
        public async Task Word_tap_shows_wordnet_only_and_the_first_reveal_requests_the_llm()
        {
            var explainer = new FakeExplainer { Pending = new TaskCompletionSource<LlmExplanation>() };
            var settings = ConfiguredSettings();
            using var cache = new TempCache();
            using var h = new Harness(new StudyDependencies(settings, Dictionary(), cache.Cache, explainer, ConfigPath));

            h.Store.Dispatch(new StudyIntent.Open(Line, new[] { Option }));
            h.Store.Dispatch(new StudyIntent.WordTapped(Line, "children"));

            var tapped = h.State.Card;
            Assert.NotNull(tapped);
            Assert.Same(Line, tapped!.Line);
            Assert.Equal("children", tapped.Word);
            Assert.Equal("children", tapped.NormalizedWord);
            Assert.Equal("child", tapped.Lemma);
            Assert.Equal(WordNetStatus.Found, tapped.WordNetStatus);
            Assert.Single(tapped.Senses);
            Assert.Equal(1, tapped.RevealDepth);
            Assert.Equal(LlmStatus.NotFetched, tapped.Llm.Status);
            Assert.Equal(0, explainer.Calls); // tapping a word never calls the LLM
            Assert.Equal("children  →  child", StudyFormat.CardWord(tapped));
            Assert.Equal("1. (noun) a young person  [syn: kid, minor]", StudyFormat.WordNet(tapped));
            Assert.Equal("Asking the LLM…", StudyFormat.Llm(LlmCard.Loading(), "Russian", ConfigPath));
            Assert.Equal("LLM request…", StudyFormat.Status(LlmCard.Loading()));

            // Rung 2: the first reveal makes the first LLM call.
            h.Store.Dispatch(StudyIntent.RevealNext.Instance);
            var loading = h.State.Card!;
            Assert.Equal(2, loading.RevealDepth);
            Assert.Equal(LlmStatus.Loading, loading.Llm.Status);
            Assert.Equal(1, explainer.Calls);
            Assert.Equal("Kim Kitsuragi", explainer.LastSpeaker);
            Assert.Equal("\"Yes?\"", explainer.LastLine);
            Assert.Equal("children", explainer.LastWord);

            var answer = new LlmExplanation("ребёнок", "Are there children?", "Дети?");
            explainer.Pending!.SetResult(answer);
            var done = (await h.WaitForAsync(state => state.Card?.Llm.Status == LlmStatus.Success)).Card!;

            Assert.Equal(2, done.RevealDepth);
            Assert.Equal(LlmStatus.Success, done.Llm.Status);
            Assert.Same(answer, done.Llm.Explanation);
            Assert.Equal("LLM answer", StudyFormat.Status(done.Llm));
            Assert.Contains("MEANING IN RUSSIAN:\nребёнок", StudyFormat.Llm(done.Llm, "Russian", ConfigPath));

            var key = ExplanationCache.BuildKey(settings.TargetLanguage, settings.Model, Line.Key, "children", settings.LearnerLevel, StudyPrompts.Version, settings.LearnLanguage);
            Assert.True(cache.Cache.TryGet(key, out var stored));
            Assert.Equal("ребёнок", stored.MeaningHere);

            // Rungs 3 and 4 come from the same answer: no further calls.
            h.Store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(3, h.State.Card!.RevealDepth);
            h.Store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(4, h.State.Card!.RevealDepth);
            Assert.Equal(1, explainer.Calls);

            Assert.Contains(h.Labels, l => l.StartsWith("Word clicked: \"children\" in 29:121 (Kim Kitsuragi:", StringComparison.Ordinal));
            Assert.Contains("WordNet: 1 sense(s) for \"children\" -> lemma \"child\"", h.Labels);
            Assert.Contains(h.Labels, l => l.StartsWith("LLM card shown (cache=False, language=Russian): meaning=\"ребёнок\"", StringComparison.Ordinal));
        }

        [Fact]
        public void Word_tap_with_wordnet_miss_shows_the_no_entry_message()
        {
            var settings = ConfiguredSettings();
            settings.ApiKey = string.Empty;
            using var cache = new TempCache();
            using var h = new Harness(new StudyDependencies(settings, Dictionary(), cache.Cache, new FakeExplainer(), ConfigPath));

            h.Store.Dispatch(new StudyIntent.WordTapped(Line, "zzzzqx"));

            var card = h.State.Card!;
            Assert.Equal(WordNetStatus.NotFound, card.WordNetStatus);
            Assert.Empty(card.Senses);
            Assert.Equal("zzzzqx", card.NormalizedWord);
            Assert.Equal("zzzzqx", card.Lemma);
            Assert.Equal("zzzzqx", StudyFormat.CardWord(card));
            Assert.Equal("WordNet: no entry for \"zzzzqx\".", StudyFormat.WordNet(card));
            Assert.Contains("WordNet: 0 sense(s) for \"zzzzqx\" -> lemma \"zzzzqx\"", h.Labels);
        }

        [Fact]
        public void Word_tap_without_dictionary_reports_wordnet_unavailable()
        {
            using var h = new Harness(new StudyDependencies(ConfiguredSettings(), null, null, null, ConfigPath));

            h.Store.Dispatch(new StudyIntent.WordTapped(Line, "Yes?"));

            var card = h.State.Card!;
            Assert.Equal(WordNetStatus.Unavailable, card.WordNetStatus);
            Assert.Empty(card.Senses);
            Assert.Equal("Yes?", card.Word);
            Assert.Equal("yes", card.NormalizedWord);
            Assert.Equal("yes", card.Lemma);
            Assert.Equal(StudyFormat.WordNetUnavailableMessage, StudyFormat.WordNet(card));
            Assert.DoesNotContain(h.Labels, l => l.StartsWith("WordNet:", StringComparison.Ordinal));
            Assert.Equal(LlmStatus.NotInitialised, card.Llm.Status);
            Assert.Equal("LLM client is not initialised.", StudyFormat.Llm(card.Llm, "Russian", ConfigPath));
            Assert.Equal(string.Empty, StudyFormat.Status(card.Llm));
        }

        [Fact]
        public void Word_tap_without_explainer_reports_llm_not_initialised_and_without_cache_still_asks_the_explainer()
        {
            var explainer = new FakeExplainer();
            using (var h = new Harness(new StudyDependencies(ConfiguredSettings(), Dictionary(), null, explainer, ConfigPath)))
            {
                h.Store.Dispatch(new StudyIntent.WordTapped(Line, "Yes"));

                Assert.Equal(LlmStatus.NotFetched, h.State.Card!.Llm.Status); // no cache is fine: the answer is just not stored
                Assert.Equal(0, explainer.Calls);
                h.Store.Dispatch(StudyIntent.RevealNext.Instance);
                Assert.Equal(1, explainer.Calls);
                Assert.Equal(LlmStatus.Success, h.State.Card!.Llm.Status);
            }

            using (var cache = new TempCache())
            using (var h = new Harness(new StudyDependencies(ConfiguredSettings(), Dictionary(), cache.Cache, null, ConfigPath)))
            {
                h.Store.Dispatch(new StudyIntent.WordTapped(Line, "Yes"));

                Assert.Equal(LlmStatus.NotInitialised, h.State.Card!.Llm.Status);
                Assert.Equal("LLM client is not initialised.", StudyFormat.Llm(h.State.Card!.Llm, "Russian", ConfigPath));
            }
        }

        [Fact]
        public void Word_tap_with_unconfigured_llm_stays_offline()
        {
            var settings = ConfiguredSettings();
            settings.ApiKey = string.Empty;
            var explainer = new FakeExplainer();
            using var cache = new TempCache();
            using var h = new Harness(new StudyDependencies(settings, Dictionary(), cache.Cache, explainer, ConfigPath));

            h.Store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            h.Store.Dispatch(new StudyIntent.WordTapped(Line, "Yes"));

            var card = h.State.Card!;
            Assert.Equal(WordNetStatus.Found, card.WordNetStatus);
            Assert.Equal("yes", card.Lemma);
            Assert.Equal(LlmStatus.NotConfigured, card.Llm.Status);
            Assert.Equal(0, explainer.Calls);

            var text = StudyFormat.Llm(card.Llm, "Russian", ConfigPath);
            Assert.Contains("LLM is not configured", text);
            Assert.Contains("Llm.ApiKey", text);
            Assert.Contains(ConfigPath, text);
            Assert.Contains("Russian", text);
            Assert.Equal("Offline: WordNet only", StudyFormat.Status(card.Llm));
            Assert.DoesNotContain(h.Labels, l => l.StartsWith("LLM card shown", StringComparison.Ordinal));
        }

        [Fact]
        public void Word_tap_with_cache_hit_opens_at_rung_1_and_the_reveal_uses_the_cache_without_a_call()
        {
            var settings = ConfiguredSettings();
            settings.ApiKey = string.Empty;
            var explainer = new FakeExplainer();
            using var cache = new TempCache();
            var key = ExplanationCache.BuildKey(settings.TargetLanguage, settings.Model, Line.Key, "Yes", settings.LearnerLevel, StudyPrompts.Version, settings.LearnLanguage);
            cache.Cache.Set(key, new LlmExplanation("ответ да", "Is that right?", "Да?"));
            using var h = new Harness(new StudyDependencies(settings, Dictionary(), cache.Cache, explainer, ConfigPath));

            h.Store.Dispatch(new StudyIntent.WordTapped(Line, "Yes"));

            var card = h.State.Card!;
            Assert.Equal(LlmStatus.Cached, card.Llm.Status);
            Assert.Equal(1, card.RevealDepth); // cached cards still open at rung 1: hidden until revealed
            Assert.Equal("ответ да", card.Llm.Explanation!.MeaningHere);
            Assert.Equal(0, explainer.Calls);
            Assert.Equal("LLM answer (cache)", StudyFormat.Status(card.Llm));

            h.Store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(2, h.State.Card!.RevealDepth);
            Assert.Equal(0, explainer.Calls);
            Assert.Contains(h.Labels, l => l.StartsWith("Reveal rung 2 from cache", StringComparison.Ordinal));

            h.Store.Dispatch(StudyIntent.RevealNext.Instance);
            h.Store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(4, h.State.Card!.RevealDepth);
            Assert.Equal(0, explainer.Calls);
        }

        [Fact]
        public void Word_tap_with_llm_error_shows_the_error_on_the_first_reveal_and_does_not_cache_it()
        {
            var explainer = new FakeExplainer { Error = new LlmException("LLM returned HTTP 401: bad key") };
            using var cache = new TempCache();
            using var h = new Harness(new StudyDependencies(ConfiguredSettings(), Dictionary(), cache.Cache, explainer, ConfigPath));

            h.Store.Dispatch(new StudyIntent.WordTapped(Line, "Yes"));
            Assert.Equal(0, explainer.Calls);
            Assert.Equal(LlmStatus.NotFetched, h.State.Card!.Llm.Status);

            h.Store.Dispatch(StudyIntent.RevealNext.Instance);

            var card = h.State.Card!;
            Assert.Equal(1, explainer.Calls);
            Assert.Equal(2, card.RevealDepth);
            Assert.Equal(LlmStatus.Error, card.Llm.Status);
            Assert.Equal("LLM returned HTTP 401: bad key", card.Llm.ErrorMessage);
            Assert.Equal("LLM error: LLM returned HTTP 401: bad key", StudyFormat.Llm(card.Llm, "Russian", ConfigPath));
            Assert.Equal("LLM error", StudyFormat.Status(card.Llm));
            Assert.DoesNotContain(h.Labels, l => l.StartsWith("LLM card shown", StringComparison.Ordinal));

            var key = ExplanationCache.BuildKey("Russian", "test-model", Line.Key, "Yes", "B1", StudyPrompts.Version, "English");
            Assert.False(cache.Cache.TryGet(key, out _));
        }

        [Fact]
        public async Task Stale_llm_result_after_a_newer_tap_is_cancelled_ignored_and_not_cached()
        {
            var explainer = new FakeExplainer { Pending = new TaskCompletionSource<LlmExplanation>() };
            using var cache = new TempCache();
            using var h = new Harness(new StudyDependencies(ConfiguredSettings(), Dictionary(), cache.Cache, explainer, ConfigPath));
            h.Store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));

            h.Store.Dispatch(new StudyIntent.WordTapped(Line, "Yes"));
            h.Store.Dispatch(StudyIntent.RevealNext.Instance);
            var first = explainer.Pending!;

            explainer.Pending = new TaskCompletionSource<LlmExplanation>();
            h.Store.Dispatch(new StudyIntent.WordTapped(Line, "case"));
            Assert.Equal(1, explainer.Calls);
            Assert.Equal("case", h.State.Card!.Word);
            Assert.Equal(LlmStatus.NotFetched, h.State.Card!.Llm.Status);
            h.Store.Dispatch(StudyIntent.RevealNext.Instance);
            var second = explainer.Pending!;
            Assert.Equal(2, explainer.Calls);
            Assert.Equal(LlmStatus.Loading, h.State.Card!.Llm.Status);

            // The first request was cancelled by the newer tap: even a late answer that ignores
            // the token is rejected (not shown and not cached).
            first.SetResult(new LlmExplanation("старое", "old", "old"));
            await WaitUntilAsync(() => h.Labels.Any(l => l.StartsWith("LLM request cancelled", StringComparison.Ordinal)));
            var staleKey = ExplanationCache.BuildKey("Russian", "test-model", Line.Key, "Yes", "B1", StudyPrompts.Version, "English");
            Assert.False(cache.Cache.TryGet(staleKey, out _));
            Assert.Equal("case", h.State.Card!.Word);
            Assert.Equal(LlmStatus.Loading, h.State.Card!.Llm.Status);
            Assert.DoesNotContain(h.Labels, l => l.Contains("старое"));

            second.SetResult(new LlmExplanation("дело", "a case", "Дело"));
            var done = await h.WaitForAsync(state => state.Card?.Llm.Status == LlmStatus.Success);
            Assert.Equal("case", done.Card!.Word);
            Assert.Equal("дело", done.Card!.Llm.Explanation!.MeaningHere);
            Assert.Single(h.Labels, l => l.StartsWith("LLM card shown", StringComparison.Ordinal));
        }

        [Fact]
        public async Task Close_invalidates_a_pending_lookup_and_reopen_clears_the_card()
        {
            var explainer = new FakeExplainer { Pending = new TaskCompletionSource<LlmExplanation>() };
            using var cache = new TempCache();
            using var h = new Harness(new StudyDependencies(ConfiguredSettings(), Dictionary(), cache.Cache, explainer, ConfigPath));

            h.Store.Dispatch(new StudyIntent.Open(Line, new[] { Option }));
            h.Store.Dispatch(new StudyIntent.WordTapped(Option, "case"));
            h.Store.Dispatch(StudyIntent.RevealNext.Instance);
            Assert.Equal(LlmStatus.Loading, h.State.Card!.Llm.Status);

            h.Store.Dispatch(StudyIntent.Close.Instance);
            explainer.Pending!.SetResult(new LlmExplanation("дело", "a case", "Дело"));
            await Task.Delay(30);

            // Hiding closes the card and invalidates the lookup in flight.
            Assert.False(h.State.IsOpen);
            Assert.Null(h.State.Card);
            Assert.DoesNotContain(h.Labels, l => l.StartsWith("LLM card shown", StringComparison.Ordinal));

            h.Store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            Assert.Null(h.State.Card);
        }

        [Fact]
        public void Empty_word_tap_is_ignored()
        {
            var explainer = new FakeExplainer();
            using var h = new Harness(new StudyDependencies(ConfiguredSettings(), Dictionary(), null, explainer, ConfigPath));

            h.Store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            h.Store.Dispatch(new StudyIntent.WordTapped(Line, string.Empty));

            Assert.Null(h.State.Card);
            Assert.Equal(0, explainer.Calls);
            Assert.Equal(1, h.State.LookupId);
            Assert.DoesNotContain(h.Labels, l => l.StartsWith("Word clicked", StringComparison.Ordinal));
        }

        [Fact]
        public void Reply_option_tap_uses_the_option_line_as_context_and_marks_reply_option()
        {
            var explainer = new FakeExplainer();
            using var cache = new TempCache();
            using var h = new Harness(new StudyDependencies(ConfiguredSettings(), Dictionary(), cache.Cache, explainer, ConfigPath));

            h.Store.Dispatch(new StudyIntent.Open(Line, new[] { Option }));
            h.Store.Dispatch(new StudyIntent.WordTapped(Option, "case", replyOption: true));
            Assert.Equal(0, explainer.Calls);
            h.Store.Dispatch(StudyIntent.RevealNext.Instance);

            Assert.Equal("You", explainer.LastSpeaker);
            Assert.Equal("Ask about the case.", explainer.LastLine);
            Assert.Equal("case", explainer.LastWord);
            Assert.True(explainer.LastReplyOption);

            var card = h.State.Card!;
            Assert.Same(Option, card.Line);
            Assert.True(card.IsReplyOption);
            Assert.Equal(2, card.Senses.Count);
            Assert.Equal(
                "1. (noun) a legal proceeding  [syn: lawsuit, suit, cause]\n2. (noun) a portable container",
                StudyFormat.WordNet(card));
            Assert.Contains(h.Labels, l => l.StartsWith("Word clicked: \"case\" in 29:582 (You:", StringComparison.Ordinal));

            var key = ExplanationCache.BuildKey("Russian", "test-model", Option.Key, "case", "B1", StudyPrompts.Version, "English");
            Assert.True(cache.Cache.TryGet(key, out _));
        }

        [Fact]
        public void Fresh_answer_is_stored_under_the_line_and_word_cache_key()
        {
            var settings = ConfiguredSettings();
            settings.TargetLanguage = "Turkish";
            var explainer = new FakeExplainer { Answer = new LlmExplanation("anlam", "What do you want?", "Evet?") };
            using var cache = new TempCache();
            using var h = new Harness(new StudyDependencies(settings, Dictionary(), cache.Cache, explainer, ConfigPath));

            h.Store.Dispatch(new StudyIntent.WordTapped(Line, "Yes"));
            h.Store.Dispatch(StudyIntent.RevealNext.Instance);

            var key = ExplanationCache.BuildKey("Turkish", "test-model", "29:121", "Yes", "B1", StudyPrompts.Version, "English");
            Assert.True(cache.Cache.TryGet(key, out var stored));
            Assert.Equal("anlam", stored.MeaningHere);
            Assert.Contains("MEANING IN TURKISH:\nanlam", StudyFormat.Llm(h.State.Card!.Llm, "Turkish", ConfigPath));
            Assert.Equal("LLM answer", StudyFormat.Status(h.State.Card!.Llm));
        }
    }

    public class StudyReducerTests
    {
        private static readonly DialogueLine Line = new DialogueLine("Kim Kitsuragi", "\"Yes?\"", 29, 121);

        private static StudyCard Card(LlmCard llm)
        {
            return new StudyCard(Line, "Yes", "yes", "yes", WordNetStatus.Found, Array.Empty<WordNetSense>(), llm);
        }

        [Fact]
        public void Panel_actions_open_and_close_and_bump_the_lookup_generation()
        {
            var opened = StudyReducer.Reduce(
                StudyState.Initial,
                new StudyMsg.PanelOpened(Line, new[] { Line }));

            Assert.True(opened.IsOpen);
            Assert.Same(Line, opened.Line);
            Assert.Single(opened.Options);
            Assert.Null(opened.Card);
            Assert.Equal(1, opened.LookupId);

            var closed = StudyReducer.Reduce(opened, StudyMsg.PanelClosed.Instance);

            Assert.False(closed.IsOpen);
            Assert.Same(Line, closed.Line);
            Assert.Equal(2, closed.LookupId);
        }

        [Fact]
        public void Card_shown_replaces_the_card_only_for_a_newer_lookup()
        {
            var state = new StudyState(true, Line, Array.Empty<DialogueLine>(), null, 2);
            var card = Card(LlmCard.Loading());

            Assert.Same(state, StudyReducer.Reduce(state, new StudyMsg.CardShown(2, card)));

            var shown = StudyReducer.Reduce(state, new StudyMsg.CardShown(3, card));

            Assert.Equal(3, shown.LookupId);
            Assert.Same(card, shown.Card);
        }

        [Fact]
        public void Llm_update_changes_the_card_only_for_the_current_lookup()
        {
            var card = Card(LlmCard.Loading());
            var state = new StudyState(true, Line, Array.Empty<DialogueLine>(), card, 3);

            Assert.Same(state, StudyReducer.Reduce(state, new StudyMsg.LlmUpdated(2, LlmCard.Error("late"))));

            var noCard = new StudyState(true, Line, Array.Empty<DialogueLine>(), null, 3);
            Assert.Same(noCard, StudyReducer.Reduce(noCard, new StudyMsg.LlmUpdated(3, LlmCard.Error("late"))));

            var updated = StudyReducer.Reduce(state, new StudyMsg.LlmUpdated(3, LlmCard.Error("boom")));

            Assert.Equal(LlmStatus.Error, updated.Card!.Llm.Status);
            Assert.Equal("boom", updated.Card!.Llm.ErrorMessage);
            Assert.Same(card.Senses, updated.Card!.Senses);
            Assert.Equal(LlmStatus.Loading, state.Card!.Llm.Status);
            Assert.Null(state.Card!.Llm.Explanation);
        }
    }

    public class StudyFormatTests
    {
        private static readonly DialogueLine Line = new DialogueLine("Kim Kitsuragi", "\"Yes?\"", 29, 121);

        private static StudyCard Card(WordNetStatus status, IReadOnlyList<WordNetSense> senses, LlmCard? llm = null)
        {
            return new StudyCard(Line, "Yes?", "yes", "yes", status, senses, llm ?? LlmCard.Loading());
        }

        [Fact]
        public void WordNet_text_shows_at_most_three_senses_with_synonyms()
        {
            var senses = new[]
            {
                new WordNetSense("verb", "move fast on foot", Array.Empty<string>()),
                new WordNetSense("verb", "operate a machine", new[] { "manage", "direct" }),
                new WordNetSense("noun", "a score in baseball", Array.Empty<string>()),
                new WordNetSense("noun", "a fourth sense that is not shown", Array.Empty<string>()),
            };

            var text = StudyFormat.WordNet(Card(WordNetStatus.Found, senses));

            Assert.Equal(
                "1. (verb) move fast on foot\n2. (verb) operate a machine  [syn: manage, direct]\n3. (noun) a score in baseball",
                text);
            Assert.Equal(3, StudyFormat.MaxSensesShown);
        }

        [Fact]
        public void Gloss_clipping_stops_at_a_word_boundary_and_ellipsizes()
        {
            var longGloss = "a comprehensive term for any proceeding in a court of law whereby an individual seeks a legal remedy and more words";
            var clipped = StudyFormat.ClipWords(longGloss, 60);

            Assert.EndsWith("…", clipped);
            Assert.True(clipped.Length <= 61);
            Assert.DoesNotContain("remed", clipped); // no half words like "remed…"
            Assert.Equal("short gloss", StudyFormat.ClipWords("short gloss", 60));
            Assert.Equal("short gloss", StudyFormat.ClipWords("short gloss", 11)); // exactly the limit: untouched
            Assert.Equal("antidisestab…", StudyFormat.ClipWords("antidisestablishmentarianism", 12)); // one long word still clips
            Assert.Equal("short heading…", StudyFormat.ClipWords("short heading " + new string('x', 50), 60)); // breaks before the half-way point
            Assert.Equal("one two three…", StudyFormat.ClipWords("one two three. four five", 17)); // sentence period not doubled
            Assert.Equal("a word", StudyFormat.ClipWords("a word", 20));
            Assert.Equal(string.Empty, StudyFormat.ClipWords(null, 10));
            Assert.Equal(string.Empty, StudyFormat.ClipWords(string.Empty, 10));
        }

        [Fact]
        public void Saved_gloss_keeps_three_senses_one_per_line()
        {
            var senses = new[]
            {
                new WordNetSense("verb", "move fast on foot", Array.Empty<string>()),
                new WordNetSense("verb", "operate a machine", Array.Empty<string>()),
                new WordNetSense("noun", "a score in baseball", Array.Empty<string>()),
                new WordNetSense("noun", "a fourth sense that is not saved", Array.Empty<string>()),
            };

            var gloss = StudyFormat.SavedGloss(Card(WordNetStatus.Found, senses));

            Assert.Equal("(verb) move fast on foot\n(verb) operate a machine\n(noun) a score in baseball", gloss);
            Assert.Equal(string.Empty, StudyFormat.SavedGloss(Card(WordNetStatus.Found, Array.Empty<WordNetSense>())));
        }

        [Fact]
        public void Card_word_shows_the_lemma_only_when_it_differs()
        {
            var unchanged = new StudyCard(Line, "Yes?", "yes", "yes", WordNetStatus.Found, Array.Empty<WordNetSense>(), LlmCard.Loading());
            var changed = new StudyCard(Line, "children", "children", "child", WordNetStatus.Found, Array.Empty<WordNetSense>(), LlmCard.Loading());

            Assert.Equal("Yes?", StudyFormat.CardWord(unchanged));
            Assert.Equal("children  →  child", StudyFormat.CardWord(changed));
        }

        [Fact]
        public void Title_includes_the_speaker_only_when_there_is_one()
        {
            var withSpeaker = new StudyState(true, Line, Array.Empty<DialogueLine>(), null, 1);
            var noSpeaker = new StudyState(true, new DialogueLine(string.Empty, "Hello.", 1, 2), Array.Empty<DialogueLine>(), null, 1);

            Assert.Equal("Disco Study · Kim Kitsuragi", StudyFormat.Title(withSpeaker));
            Assert.Equal("Disco Study", StudyFormat.Title(noSpeaker));
        }

        [Fact]
        public void Llm_text_and_status_cover_every_state()
        {
            var explanation = new LlmExplanation("значение", "What is it?", "Что это?");

            Assert.Equal("Asking the LLM…", StudyFormat.Llm(LlmCard.Loading(), "Russian", "cfg"));
            Assert.Equal("LLM request…", StudyFormat.Status(LlmCard.Loading()));

            var success = LlmCard.Success(explanation);
            Assert.Equal(
                "MEANING IN RUSSIAN:\nзначение\n\nSIMPLER VERSION:\nWhat is it?\n\nTRANSLATION (RUSSIAN):\nЧто это?",
                StudyFormat.Llm(success, "Russian", "cfg"));
            Assert.Equal("LLM answer", StudyFormat.Status(success));

            var cached = LlmCard.Cached(explanation);
            Assert.Equal(StudyFormat.Llm(success, "Russian", "cfg"), StudyFormat.Llm(cached, "Russian", "cfg"));
            Assert.Equal("LLM answer (cache)", StudyFormat.Status(cached));

            var notConfigured = LlmCard.NotConfigured();
            Assert.Equal(
                "LLM is not configured. Set Llm.ApiKey (and BaseUrl / Model if needed) in cfg to get the meaning in this line, " +
                "a simpler rephrase and a translation into Russian.",
                StudyFormat.Llm(notConfigured, "Russian", "cfg"));
            Assert.Equal("Offline: WordNet only", StudyFormat.Status(notConfigured));

            var notInitialised = LlmCard.NotInitialised();
            Assert.Equal("LLM client is not initialised.", StudyFormat.Llm(notInitialised, "Russian", "cfg"));
            Assert.Equal(string.Empty, StudyFormat.Status(notInitialised));

            var error = LlmCard.Error("boom");
            Assert.Equal("LLM error: boom", StudyFormat.Llm(error, "Russian", "cfg"));
            Assert.Equal("LLM error", StudyFormat.Status(error));
        }

        [Fact]
        public void Clip_shortens_long_text_with_an_ellipsis()
        {
            Assert.Equal(string.Empty, StudyFormat.Clip(null, 5));
            Assert.Equal("abc", StudyFormat.Clip("abc", 5));
            Assert.Equal("abcde…", StudyFormat.Clip("abcdefgh", 5));
        }
    }
}

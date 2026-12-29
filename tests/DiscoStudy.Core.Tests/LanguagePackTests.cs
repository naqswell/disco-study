using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DiscoStudy.Core;
using Xunit;

namespace DiscoStudy.Core.Tests
{
    public class LanguagePackTests
    {
        private const string Header = "#discostudy-language-pack\t1\tlearn=en\tlearnName=English\ttarget=ru\ttargetName=Russian\tname=Wiktionary English → Russian\tsource=Kaikki/Wiktextract\tlicense=CC BY-SA 4.0\tattribution=Wiktionary contributors";

        private static string PackText(string header, params string[] rows) => header + "\n" + string.Join("\n", rows) + "\n";

        [Fact]
        public void Parses_header_senses_translations_and_synonyms()
        {
            var pack = LanguagePack.Load(new StringReader(PackText(
                Header,
                "child\tnoun\ta young person\tребёнок|дитя\tkid|youngster",
                "know\tv\tto have knowledge\tзнать\t")));

            Assert.Equal("English", pack.Info.LearnLanguage);
            Assert.Equal("Russian", pack.Info.TargetLanguage);
            Assert.Equal("Wiktionary English → Russian", pack.Info.Name);
            Assert.Equal(2, pack.LemmaCount);
            var senses = pack.Find("child");
            Assert.Single(senses);
            Assert.Equal("noun", senses[0].PartOfSpeech);
            Assert.Equal("a young person", senses[0].Gloss);
            Assert.Equal(new[] { "ребёнок", "дитя" }, senses[0].Translations);
            Assert.Equal(new[] { "kid", "youngster" }, senses[0].Synonyms);
            Assert.Equal("verb", pack.Find("know")[0].PartOfSpeech);
        }

        [Fact]
        public void English_learning_uses_morphology_candidates_and_pack_exceptions()
        {
            var pack = LanguagePack.Load(new StringReader(PackText(
                Header,
                "child\tnoun\ta young person\tребёнок\t",
                "children\tx\tchild\t\t")));

            var senses = pack.Find("children");

            Assert.Single(senses);
            Assert.Contains("child", pack.ExpandCandidates("children"));
            Assert.Equal("ребёнок", senses[0].Translations[0]);
        }

        [Fact]
        public void Other_learned_languages_use_exact_normalised_lookup()
        {
            var header = "#discostudy-language-pack\t1\tlearn=de\tlearnName=German\ttarget=ru\ttargetName=Russian\tname=Wiktionary German → Russian";
            var pack = LanguagePack.Load(new StringReader(PackText(header, "hund\tnoun\tein Haustier\tсобака|пёс\t")));

            Assert.Single(pack.Find("Hund"));
            Assert.Single(pack.Find("HUND"));
            Assert.Empty(pack.Find("Hunde"));
            Assert.True(pack.Matches("German", "Russian"));
            Assert.True(pack.Matches("de", "ru"));
        }

        [Fact]
        public void Missing_header_or_a_future_version_is_rejected()
        {
            Assert.Throws<FormatException>(() => LanguagePack.Load(new StringReader("child\tnoun\ta young person\tребёнок\t\n")));
            Assert.Throws<FormatException>(() => LanguagePack.Load(new StringReader("#discostudy-language-pack\t99\tlearn=en\tlearnName=English\ttarget=ru\ttargetName=Russian\n")));
            Assert.Throws<FormatException>(() => LanguagePack.Load(new StringReader("#discostudy-language-pack\t1\tlearn=en\n")));
        }

        [Fact]
        public void Loads_gzipped_packs_from_a_directory_and_reports_bad_files()
        {
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-packs-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var good = Path.Combine(dir, "en-ru.TSV.GZ");
                using (var file = File.Create(good))
                using (var gzip = new GZipStream(file, CompressionLevel.Optimal))
                using (var writer = new StreamWriter(gzip, new UTF8Encoding(false)))
                {
                    writer.Write(PackText(Header, "child\tnoun\ta young person\tребёнок\t", "children\tx\tchild\t\t"));
                }

                File.WriteAllText(Path.Combine(dir, "broken.tsv"), "not a pack\n");

                var library = LanguagePackLibrary.LoadDirectory(dir);

                Assert.Equal(1, library.PackCount);
                Assert.Single(library.Errors);
                Assert.Contains("broken.tsv", library.Errors[0]);
                var match = library.Find("English", "Russian", "children");
                Assert.NotNull(match);
                Assert.Equal("child", match!.Lemma);
                Assert.Equal("Wiktionary English → Russian", match.Source);
                Assert.Equal("ребёнок", match.Senses[0].Translations[0]);
                Assert.Contains("Wiktionary", library.DescribePair("en", "ru"));
                Assert.Null(library.Find("German", "Russian", "children"));
            }
            finally
            {
                try
                {
                    Directory.Delete(dir, true);
                }
                catch (IOException)
                {
                }
            }
        }

        [Fact]
        public void Saved_gloss_includes_translations()
        {
            var senses = new[]
            {
                new WordNetSense("noun", "a young person", new[] { "kid" }, new[] { "ребёнок", "дитя" }),
                new WordNetSense("noun", "", Array.Empty<string>(), new[] { "малыш" }),
            };
            var card = new StudyCard(new DialogueLine("Kim", "A child.", 1, 1), "child", "child", "child", WordNetStatus.Found, senses, LlmCard.NotConfigured());
            var gloss = StudyFormat.SavedGloss(card);

            Assert.Equal("(noun) a young person — ребёнок, дитя\n(noun) малыш", gloss);
        }

        [Fact]
        public void Duplicate_sense_rows_merge_synonyms_instead_of_dropping_them()
        {
            var pack = LanguagePack.Load(new StringReader(PackText(
                Header,
                "child\tnoun\ta young person\tребёнок\tkid",
                "child\tnoun\ta young person\tребёнок\tyoungster")));

            var sense = Assert.Single(pack.Find("child"));
            Assert.Equal(new[] { "kid", "youngster" }, sense.Synonyms);
        }

        [Fact]
        public void Rejects_version_zero_and_lookalike_header_prefix()
        {
            Assert.Throws<FormatException>(() => LanguagePack.Load(new StringReader("#discostudy-language-pack\t0\tlearn=en\tlearnName=English\ttarget=ru\ttargetName=Russian\nchild\tnoun\tx\tребёнок\t\n")));
            Assert.Throws<FormatException>(() => LanguagePack.Load(new StringReader("#discostudy-language-pack-extra\t1\tlearn=en\ttarget=ru\nchild\tnoun\tx\tребёнок\t\n")));
        }

        [Fact]
        public void Loads_the_committed_python_builder_fixture()
        {
            var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "sample-en-ru.tsv");
            Assert.True(File.Exists(path), "fixture missing at " + path);
            var pack = LanguagePack.LoadFile(path);

            Assert.Equal("Fixture English → Russian", pack.Info.Name);
            Assert.Equal("English", pack.Info.LearnLanguage);
            Assert.Equal("Russian", pack.Info.TargetLanguage);
            var child = pack.Find("children");
            Assert.Single(child);
            Assert.Equal(new[] { "ребёнок" }, child[0].Translations);
            Assert.Equal(new[] { "kid", "youngster" }, child[0].Synonyms);
            var know = pack.Find("know");
            Assert.Single(know);
            Assert.Equal(string.Empty, know[0].Gloss);
            Assert.Equal(new[] { "знать" }, know[0].Translations);
            Assert.Equal(new[] { "be aware" }, know[0].Synonyms);
        }

        [Fact]
        public void Normalizes_exception_bases_and_folds_case_like_the_builder()
        {
            var header = "#discostudy-language-pack\t1\tlearn=tr\tlearnName=Turkish\ttarget=ru\ttargetName=Russian\tname=Test";
            var pack = LanguagePack.Load(new StringReader(PackText(
                header,
                "etc\tnoun\tabbreviation\tи т.д.\t",
                "etc.'s\tx\tetc.\t\t")));
            Assert.Single(pack.Find("etc.'s"));

            // The builder folds Turkish İ -> i and Greek final sigma -> σ; C# folds the same way.
            var english = LanguagePack.Load(new StringReader(PackText(
                Header,
                "istanbul\tnoun\tcity\tСтамбул\t",
                "λόγοσ\tnoun\tword\tслово\t")));
            Assert.Single(english.Find("İstanbul"));
            Assert.Single(english.Find("ΛΌΓΟΣ"));
            Assert.Single(english.Find("λόγος"));
        }
    }

    public class LanguageCodesTests
    {
        [Fact]
        public void Maps_supported_languages_and_never_collides_or_defaults_empty_to_english()
        {
            Assert.Equal("ru", LanguageCodes.Code("Russian"));
            Assert.Equal("en", LanguageCodes.Code("English"));
            Assert.Equal("pt", LanguageCodes.Code("pt-BR"));
            Assert.Equal("zh-CN", LanguageCodes.Code("Chinese"));
            Assert.Equal("sk", LanguageCodes.Code("Slovak"));
            Assert.Equal("sl", LanguageCodes.Code("Slovenian"));
            Assert.NotEqual(LanguageCodes.Code("Slovak"), LanguageCodes.Code("Slovenian"));
            Assert.Equal(string.Empty, LanguageCodes.Code(""));
            Assert.Equal("klingon", LanguageCodes.Code("Klingon"));
            Assert.True(LanguageCodes.Same("en", "English"));
            Assert.False(LanguageCodes.Same("Slovak", "Slovenian"));
        }

        [Fact]
        public void LlmSettings_recognizes_en_as_learning_english()
        {
            Assert.True(new LlmSettings { LearnLanguage = "en" }.LearnsEnglish);
            Assert.True(new LlmSettings { LearnLanguage = "English" }.LearnsEnglish);
            Assert.False(new LlmSettings { LearnLanguage = "German" }.LearnsEnglish);
        }
    }

    public class FreeWebDictionaryTests
    {
        private sealed class StubHandler : HttpMessageHandler
        {
            private readonly string _response;
            private readonly HttpStatusCode _status;

            public StubHandler(string response, HttpStatusCode status = HttpStatusCode.OK)
            {
                _response = response;
                _status = status;
            }

            public Uri? LastUri { get; private set; }

            public int Calls { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Calls++;
                LastUri = request.RequestUri;
                return Task.FromResult(new HttpResponseMessage(_status)
                {
                    Content = new StringContent(_response, Encoding.UTF8, "application/json"),
                });
            }
        }

        private const string AppleResponse = "[[[\"яблоко\",\"apple\",null,null,10]],[[\"noun\",[\"яблоко\",\"яблоня\",\"чепуха\"],[[\"яблоко\",[\"apple\"]],[\"яблоня\",[\"apple\",\"apple-tree\"]]],\"apple\",1],[\"adjective\",[\"яблочный\"],[[\"яблочный\",[\"apple\"]]],\"apple\",3]],\"en\",null,null,null,null,[]]";

        [Fact]
        public void Parses_part_of_speech_groups_and_translations()
        {
            var senses = FreeWebTranslator.ParseDictionary(AppleResponse);

            Assert.Equal(2, senses.Count);
            Assert.Equal("noun", senses[0].PartOfSpeech);
            Assert.Equal(string.Empty, senses[0].Gloss);
            Assert.Equal(new[] { "яблоко", "яблоня", "чепуха" }, senses[0].Translations);
            Assert.Equal("adjective", senses[1].PartOfSpeech);
            Assert.Equal(new[] { "яблочный" }, senses[1].Translations);
        }

        [Fact]
        public void Empty_or_invalid_dictionary_payloads_give_no_senses()
        {
            Assert.Empty(FreeWebTranslator.ParseDictionary("[[[\"четыре\",\"four\",null,null,3]],null,\"en\"]"));
            Assert.Empty(FreeWebTranslator.ParseDictionary("not json"));
            Assert.Empty(FreeWebTranslator.ParseDictionary(""));
            Assert.Empty(FreeWebTranslator.ParseDictionary("[]"));
        }

        [Fact]
        public async Task Lookup_calls_the_keyless_endpoint_with_dictionary_flag()
        {
            var handler = new StubHandler(AppleResponse);
            using var translator = new FreeWebTranslator(new HttpClient(handler));

            var senses = await translator.LookupAsync("Apple", "English", "Russian");

            Assert.Equal(2, senses.Count);
            Assert.Contains("dt=bd", handler.LastUri!.Query);
            Assert.Contains("client=dict-chrome-ex", handler.LastUri.Query);
            Assert.Contains("sl=en", handler.LastUri.Query);
            Assert.Contains("tl=ru", handler.LastUri.Query);
            Assert.Contains("q=Apple", handler.LastUri.Query);

            // The raw spelling/case is kept for the query; a repeat lookup is served from the
            // in-memory cache without hitting the rate-limited endpoint again.
            var again = await translator.LookupAsync("Apple", "English", "Russian");
            Assert.Equal(2, again.Count);
            Assert.Equal(1, handler.Calls);
        }

        [Fact]
        public async Task Lookup_caches_negative_results_too()
        {
            var handler = new StubHandler("[[[\"x\",\"x\",null,null,3]],null,\"en\"]");
            using var translator = new FreeWebTranslator(new HttpClient(handler));

            Assert.Empty(await translator.LookupAsync("unknownword", "English", "Russian"));
            Assert.Empty(await translator.LookupAsync("unknownword", "English", "Russian"));
            Assert.Equal(1, handler.Calls);
        }

        [Fact]
        public async Task Lookup_returns_empty_for_the_same_language()
        {
            var handler = new StubHandler(AppleResponse);
            using var translator = new FreeWebTranslator(new HttpClient(handler));

            Assert.Empty(await translator.LookupAsync("apple", "English", "English"));
            Assert.Null(handler.LastUri);
        }

        [Fact]
        public async Task Lookup_reports_http_errors_as_LlmException()
        {
            using var translator = new FreeWebTranslator(new HttpClient(new StubHandler("nope", HttpStatusCode.TooManyRequests)));

            await Assert.ThrowsAsync<LlmException>(() => translator.LookupAsync("apple", "English", "Russian"));
        }
    }

    public class LanguagePackStoreTests
    {
        private static readonly DialogueLine Line = new DialogueLine("Kim Kitsuragi", "The child knows the answer.", 29, 900);

        private sealed class FakeFreeDictionary : IDictionaryLookup
        {
            public int Calls { get; private set; }

            public string? LastWord { get; private set; }

            public string? LastSource { get; private set; }

            public string? LastTarget { get; private set; }

            public TaskCompletionSource<IReadOnlyList<WordNetSense>> Pending { get; } = new TaskCompletionSource<IReadOnlyList<WordNetSense>>(TaskCreationOptions.RunContinuationsAsynchronously);

            public IReadOnlyList<WordNetSense> Immediate { get; set; } = Array.Empty<WordNetSense>();

            public bool UsePending { get; set; }

            public Exception? Error { get; set; }

            public Task<IReadOnlyList<WordNetSense>> LookupAsync(string word, string sourceLanguage, string targetLanguage, CancellationToken cancellationToken = default)
            {
                Calls++;
                LastWord = word;
                LastSource = sourceLanguage;
                LastTarget = targetLanguage;
                if (Error != null)
                {
                    return Task.FromException<IReadOnlyList<WordNetSense>>(Error);
                }

                return UsePending ? Pending.Task : Task.FromResult(Immediate);
            }
        }

        private sealed class FakeTranslator : ITranslator
        {
            public int Calls { get; private set; }

            public Task<string> TranslateAsync(string text, string sourceLanguage, string targetLanguage, CancellationToken cancellationToken = default)
            {
                Calls++;
                return Task.FromResult("перевод");
            }
        }

        private sealed class CountingExplainer : IExplainer
        {
            public int Calls { get; private set; }

            public Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default)
            {
                Calls++;
                return Task.FromResult(new LlmExplanation("m", "r", "t"));
            }

            public Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default)
            {
                Calls++;
                return Task.FromResult(new SentenceExplanation("g", new[] { new SentenceChunk("c", "p") }, "t", "g", "n", "tr"));
            }
        }

        private const string EnglishRussianHeader = "#discostudy-language-pack\t1\tlearn=en\tlearnName=English\ttarget=ru\ttargetName=Russian\tname=Wiktionary English → Russian";
        private const string GermanRussianHeader = "#discostudy-language-pack\t1\tlearn=de\tlearnName=German\ttarget=ru\ttargetName=Russian\tname=Wiktionary German → Russian";

        private static LanguagePack Pack(string header, params string[] rows)
        {
            return LanguagePack.Load(new StringReader(header + "\n" + string.Join("\n", rows) + "\n"));
        }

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

        [Fact]
        public void Installed_pack_answers_word_taps_without_any_llm_call()
        {
            var settings = new LlmSettings { LearnLanguage = "English", TargetLanguage = "Russian", Model = "m", BaseUrl = "https://llm.example/v1", ApiKey = "key" };
            var dictionary = WordNetDictionary.Load(new StringReader("know\tv\tbe aware\t\n"));
            var pack = Pack(EnglishRussianHeader, "child\tnoun\ta young person\tребёнок|дитя\tkid");
            var explainer = new CountingExplainer();
            var labels = new List<string>();
            var store = new StudyStore(new StudyDependencies(
                settings,
                dictionary: dictionary,
                explainer: explainer,
                configFilePath: "cfg",
                languagePacks: new LanguagePackLibrary(new[] { pack })));
            store.ObserveLabels(l => labels.Add(l.Message));
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));

            store.Dispatch(new StudyIntent.WordTapped(Line, "child"));

            var card = store.State.Card!;
            Assert.Equal(StudyCardScope.Word, card.Scope);
            Assert.Equal(WordNetStatus.Found, card.WordNetStatus);
            Assert.Equal("Wiktionary English → Russian", card.DictionaryName);
            Assert.Equal("noun", card.Senses[0].PartOfSpeech);
            Assert.Equal(new[] { "ребёнок", "дитя" }, card.Senses[0].Translations);
            Assert.Equal(new[] { "kid" }, card.Senses[0].Synonyms);
            Assert.Equal(0, explainer.Calls);
            Assert.Contains(labels, l => l.StartsWith("Language pack \"Wiktionary English → Russian\""));
            Assert.DoesNotContain(labels, l => l.StartsWith("WordNet:", StringComparison.Ordinal));
            Assert.Contains("ребёнок", StudyFormat.SavedGloss(card));
        }

        [Fact]
        public void English_pack_miss_falls_back_to_WordNet()
        {
            var settings = new LlmSettings { LearnLanguage = "English", TargetLanguage = "Russian" };
            var dictionary = WordNetDictionary.Load(new StringReader("know\tv\tbe aware\t\n"));
            var pack = Pack(EnglishRussianHeader, "child\tnoun\ta young person\tребёнок\t");
            var labels = new List<string>();
            var store = new StudyStore(new StudyDependencies(
                settings,
                dictionary: dictionary,
                configFilePath: "cfg",
                languagePacks: new LanguagePackLibrary(new[] { pack })));
            store.ObserveLabels(l => labels.Add(l.Message));
            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));

            store.Dispatch(new StudyIntent.WordTapped(Line, "knows"));

            var card = store.State.Card!;
            Assert.Equal(WordNetStatus.Found, card.WordNetStatus);
            Assert.Equal("WordNet", card.DictionaryName);
            Assert.Equal("know", card.Lemma);
            Assert.Equal("be aware", card.Senses[0].Gloss);
            Assert.Contains(labels, l => l.StartsWith("WordNet: 1 sense(s)"));
        }

        [Fact]
        public void Non_english_pack_lookup_works_and_pack_miss_is_NotFound()
        {
            var settings = new LlmSettings { LearnLanguage = "German", TargetLanguage = "Russian" };
            var pack = Pack(GermanRussianHeader, "hund\tnoun\tein Haustier\tсобака|пёс\t");
            var labels = new List<string>();
            var store = new StudyStore(new StudyDependencies(
                settings,
                configFilePath: "cfg",
                languagePacks: new LanguagePackLibrary(new[] { pack })));
            store.ObserveLabels(l => labels.Add(l.Message));
            var line = new DialogueLine("Kim", "Der Hund bellt.", 5, 7);
            store.Dispatch(new StudyIntent.Open(line, Array.Empty<DialogueLine>()));

            store.Dispatch(new StudyIntent.WordTapped(line, "Hund"));
            var found = store.State.Card!;
            Assert.Equal(WordNetStatus.Found, found.WordNetStatus);
            Assert.Equal("Wiktionary German → Russian", found.DictionaryName);
            Assert.Equal(new[] { "собака", "пёс" }, found.Senses[0].Translations);
            Assert.DoesNotContain(labels, l => l.StartsWith("WordNet:", StringComparison.Ordinal));

            store.Dispatch(new StudyIntent.WordTapped(line, "bellt"));
            var miss = store.State.Card!;
            Assert.Equal(WordNetStatus.NotFound, miss.WordNetStatus);
            Assert.Equal("Wiktionary German → Russian", miss.DictionaryName);
            Assert.Empty(miss.Senses);
        }

        [Fact]
        public void Non_english_without_a_pack_reports_not_available_for_language()
        {
            var settings = new LlmSettings { LearnLanguage = "German", TargetLanguage = "Russian" };
            var store = new StudyStore(new StudyDependencies(
                settings,
                dictionary: WordNetDictionary.Load(new StringReader("know\tv\tbe aware\t\n")),
                configFilePath: "cfg",
                languagePacks: LanguagePackLibrary.Empty));
            var line = new DialogueLine("Kim", "Der Hund bellt.", 5, 7);
            store.Dispatch(new StudyIntent.Open(line, Array.Empty<DialogueLine>()));

            store.Dispatch(new StudyIntent.WordTapped(line, "Hund"));

            Assert.Equal(WordNetStatus.NotAvailableForLanguage, store.State.Card!.WordNetStatus);
        }

        [Fact]
        public async Task Free_web_dictionary_updates_a_missing_local_word_asynchronously()
        {
            var settings = new LlmSettings { LearnLanguage = "English", TargetLanguage = "Russian" };
            var dictionary = WordNetDictionary.Load(new StringReader("know\tv\tbe aware\t\n"));
            var free = new FakeFreeDictionary { UsePending = true };
            var explainer = new CountingExplainer();
            var labels = new List<string>();
            var store = new StudyStore(new StudyDependencies(
                settings,
                dictionary: dictionary,
                explainer: explainer,
                configFilePath: "cfg",
                freeDictionary: free));
            store.ObserveLabels(l => labels.Add(l.Message));
            var line = new DialogueLine("Kim", "A smartphone appeared.", 9, 11);
            store.Dispatch(new StudyIntent.Open(line, Array.Empty<DialogueLine>()));

            store.Dispatch(new StudyIntent.WordTapped(line, "smartphone"));

            var loading = store.State.Card!;
            Assert.Equal(WordNetStatus.Loading, loading.WordNetStatus);
            Assert.Equal("Free web dictionary", loading.DictionaryName);
            Assert.Empty(loading.Senses);
            Assert.Equal(1, free.Calls);
            Assert.Equal("smartphone", free.LastWord);
            Assert.Equal("English", free.LastSource);
            Assert.Equal("Russian", free.LastTarget);
            Assert.Contains(labels, l => l.StartsWith("Free dictionary: looking up"));
            Assert.Equal(0, explainer.Calls);

            free.Pending.SetResult(new[] { new WordNetSense("noun", "", Array.Empty<string>(), new[] { "смартфон" }) });
            await WaitUntilAsync(() => store.State.Card!.WordNetStatus == WordNetStatus.Found);

            var card = store.State.Card!;
            Assert.Equal("Free web dictionary", card.DictionaryName);
            Assert.Equal("smartphone", card.Lemma);
            Assert.Equal("noun", card.Senses[0].PartOfSpeech);
            Assert.Equal(new[] { "смартфон" }, card.Senses[0].Translations);
            Assert.Contains(labels, l => l.StartsWith("Free dictionary: 1 sense(s)"));
            Assert.Equal(0, explainer.Calls);
        }

        [Fact]
        public async Task Free_web_dictionary_empty_result_becomes_NotFound()
        {
            var settings = new LlmSettings { LearnLanguage = "English", TargetLanguage = "Russian" };
            var free = new FakeFreeDictionary { Immediate = Array.Empty<WordNetSense>() };
            var store = new StudyStore(new StudyDependencies(
                settings,
                dictionary: WordNetDictionary.Load(new StringReader("know\tv\tbe aware\t\n")),
                configFilePath: "cfg",
                freeDictionary: free));
            var line = new DialogueLine("Kim", "A smartphone appeared.", 9, 11);
            store.Dispatch(new StudyIntent.Open(line, Array.Empty<DialogueLine>()));

            store.Dispatch(new StudyIntent.WordTapped(line, "smartphone"));
            await WaitUntilAsync(() => store.State.Card!.WordNetStatus == WordNetStatus.NotFound);

            Assert.Empty(store.State.Card!.Senses);
            Assert.Equal(string.Empty, store.State.Card!.DictionaryName);
        }

        [Fact]
        public void Capitalised_missing_word_is_skipped_when_no_free_dictionary_is_available()
        {
            var settings = new LlmSettings { LearnLanguage = "English", TargetLanguage = "Russian" };
            var dictionary = WordNetDictionary.Load(new StringReader("know\tv\tbe aware\t\n"));
            var store = new StudyStore(new StudyDependencies(
                settings,
                dictionary: dictionary,
                configFilePath: "cfg"));
            var line = new DialogueLine("Kim", "Revachol is far away.", 9, 11);
            store.Dispatch(new StudyIntent.Open(line, Array.Empty<DialogueLine>()));

            store.Dispatch(new StudyIntent.WordTapped(line, "Revachol"));

            Assert.True(store.State.Card!.NameSkip);
            Assert.Equal(WordNetStatus.NotFound, store.State.Card!.WordNetStatus);
        }

        [Fact]
        public async Task Capitalised_missing_word_tries_the_free_dictionary_then_falls_back_to_name_skip()
        {
            var settings = new LlmSettings { LearnLanguage = "English", TargetLanguage = "Russian" };
            var dictionary = WordNetDictionary.Load(new StringReader("know\tv\tbe aware\t\n"));
            var free = new FakeFreeDictionary { UsePending = true };
            var store = new StudyStore(new StudyDependencies(
                settings,
                dictionary: dictionary,
                configFilePath: "cfg",
                freeDictionary: free));
            var line = new DialogueLine("Kim", "Revachol is far away.", 9, 11);
            store.Dispatch(new StudyIntent.Open(line, Array.Empty<DialogueLine>()));

            store.Dispatch(new StudyIntent.WordTapped(line, "Revachol"));

            Assert.Equal(WordNetStatus.Loading, store.State.Card!.WordNetStatus);
            Assert.False(store.State.Card!.NameSkip);
            Assert.Equal(1, free.Calls);
            Assert.Equal("Revachol", free.LastWord);

            free.Pending.SetResult(Array.Empty<WordNetSense>());
            await WaitUntilAsync(() => store.State.Card!.WordNetStatus == WordNetStatus.NotFound);

            Assert.True(store.State.Card!.NameSkip);
            Assert.Equal(string.Empty, store.State.Card!.DictionaryName);
        }

        [Fact]
        public async Task Free_dictionary_survives_reveal_and_translate_while_loading()
        {
            var settings = new LlmSettings { LearnLanguage = "English", TargetLanguage = "Russian", Model = "m", BaseUrl = "https://llm.example/v1", ApiKey = "key" };
            var dictionary = WordNetDictionary.Load(new StringReader("know\tv\tbe aware\t\n"));
            var free = new FakeFreeDictionary { UsePending = true };
            var explainer = new CountingExplainer();
            var translator = new FakeTranslator();
            var store = new StudyStore(new StudyDependencies(
                settings,
                dictionary: dictionary,
                explainer: explainer,
                configFilePath: "cfg",
                translator: translator,
                freeDictionary: free));
            var line = new DialogueLine("Kim", "A smartphone appeared.", 9, 11);
            store.Dispatch(new StudyIntent.Open(line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(line, "smartphone"));
            Assert.Equal(WordNetStatus.Loading, store.State.Card!.WordNetStatus);

            // Clicking the AI ladder and the free Translate chip must not cancel the pending
            // free-dictionary request (separate request slots).
            store.Dispatch(StudyIntent.RevealNext.Instance);
            await WaitUntilAsync(() => explainer.Calls == 1 && store.State.Card!.Llm.HasAnswer);
            store.Dispatch(StudyIntent.TranslateTapped.Instance);
            await WaitUntilAsync(() => translator.Calls == 1 && store.State.Card!.TranslationStatus == LlmStatus.Success);
            Assert.Equal(WordNetStatus.Loading, store.State.Card!.WordNetStatus);

            free.Pending.SetResult(new[] { new WordNetSense("noun", "", Array.Empty<string>(), new[] { "смартфон" }) });
            await WaitUntilAsync(() => store.State.Card!.WordNetStatus == WordNetStatus.Found);

            Assert.Equal("Free web dictionary", store.State.Card!.DictionaryName);
            Assert.Equal(new[] { "смартфон" }, store.State.Card!.Senses[0].Translations);
            Assert.True(store.State.Card!.Llm.HasAnswer);
            Assert.Equal(LlmStatus.Success, store.State.Card!.TranslationStatus);
        }

        [Fact]
        public async Task Saving_while_the_free_dictionary_loads_keeps_the_panel_open_and_updates_the_saved_gloss()
        {
            var settings = new LlmSettings { LearnLanguage = "English", TargetLanguage = "Russian" };
            var dir = Path.Combine(Path.GetTempPath(), "discostudy-save-dict-" + Guid.NewGuid().ToString("N"));
            var words = new WordStore(Path.Combine(dir, "words.json"));
            var free = new FakeFreeDictionary { UsePending = true };
            var store = new StudyStore(new StudyDependencies(
                settings,
                dictionary: WordNetDictionary.Load(new StringReader("know\tv\tbe aware\t\n")),
                configFilePath: "cfg",
                savedWords: words,
                closeAfterSave: true,
                freeDictionary: free));
            var line = new DialogueLine("Kim", "A smartphone appeared.", 9, 11);
            store.Dispatch(new StudyIntent.Open(line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(line, "smartphone"));
            store.Dispatch(StudyIntent.SaveCard.Instance);

            Assert.True(store.State.IsOpen); // waiting for the free dictionary, not closed yet
            Assert.True(store.State.Card!.Saved);
            Assert.Equal(string.Empty, words.Words[0].Gloss);

            free.Pending.SetResult(new[] { new WordNetSense("noun", "", Array.Empty<string>(), new[] { "смартфон" }) });
            await WaitUntilAsync(() => store.State.Card!.WordNetStatus == WordNetStatus.Found);

            Assert.Equal("(noun) смартфон", words.Words[0].Gloss);
            Assert.Equal(WordNetStatus.Found, store.State.Card!.WordNetStatus);
        }

        [Fact]
        public async Task Free_dictionary_failure_is_shown_as_Failed_not_as_no_entry()
        {
            var settings = new LlmSettings { LearnLanguage = "English", TargetLanguage = "Russian" };
            var free = new FakeFreeDictionary { Error = new LlmException("Dictionary returned HTTP 429.") };
            var labels = new List<string>();
            var store = new StudyStore(new StudyDependencies(
                settings,
                dictionary: WordNetDictionary.Load(new StringReader("know\tv\tbe aware\t\n")),
                configFilePath: "cfg",
                freeDictionary: free));
            store.ObserveLabels(l => labels.Add(l.Message));
            var line = new DialogueLine("Kim", "A smartphone appeared.", 9, 11);
            store.Dispatch(new StudyIntent.Open(line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(line, "smartphone"));
            await WaitUntilAsync(() => store.State.Card!.WordNetStatus == WordNetStatus.Failed);

            Assert.Equal("Free web dictionary", store.State.Card!.DictionaryName);
            Assert.Empty(store.State.Card!.Senses);
            Assert.Contains(labels, l => l.StartsWith("Free dictionary failed:"));
        }

        [Fact]
        public void Phrase_taps_do_not_trigger_the_free_web_dictionary()
        {
            var settings = new LlmSettings { LearnLanguage = "English", TargetLanguage = "Russian" };
            var free = new FakeFreeDictionary { UsePending = true };
            var store = new StudyStore(new StudyDependencies(
                settings,
                dictionary: WordNetDictionary.Load(new StringReader("know\tv\tbe aware\t\n")),
                configFilePath: "cfg",
                freeDictionary: free));
            var line = new DialogueLine("Kim", "A walking stick appeared.", 9, 11);
            store.Dispatch(new StudyIntent.Open(line, Array.Empty<DialogueLine>()));

            store.Dispatch(new StudyIntent.WordTapped(line, "walking stick"));

            Assert.Equal(0, free.Calls);
            Assert.Empty(store.State.Card!.Senses);
            Assert.NotEqual(WordNetStatus.Loading, store.State.Card!.WordNetStatus);
        }

        [Fact]
        public void Same_learn_and_target_language_skips_the_free_web_dictionary()
        {
            var settings = new LlmSettings { LearnLanguage = "Russian", TargetLanguage = "Russian" };
            var free = new FakeFreeDictionary { UsePending = true };
            var store = new StudyStore(new StudyDependencies(settings, configFilePath: "cfg", freeDictionary: free));
            var line = new DialogueLine("Kim", "Привет.", 9, 11);
            store.Dispatch(new StudyIntent.Open(line, Array.Empty<DialogueLine>()));

            store.Dispatch(new StudyIntent.WordTapped(line, "Привет"));

            Assert.Equal(WordNetStatus.NotAvailableForLanguage, store.State.Card!.WordNetStatus);
            Assert.Equal(0, free.Calls);
        }
    }
}

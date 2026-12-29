using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using DiscoStudy.Core;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace DiscoStudy.Plugin
{
    [BepInPlugin(Guid, Name, Version)]
    public sealed class Plugin : BasePlugin
    {
        public const string Guid = "dev.discostudy.plugin";
        public const string Name = "Disco Study";
        public const string Version = "0.1.0";

        internal static ManualLogSource Logger { get; private set; } = null!;

        internal static ConfigEntry<bool> ProbeEnabled { get; private set; } = null!;

        private IDisposable? _explainerDisposable;
        private IDisposable? _translatorDisposable;
        private SettingsController? _settingsController;

        public override bool Unload()
        {
            StudyPanelBehaviour.ReleaseSharedAssets();
            StudyPanelBehaviour.Settings = null;
            try
            {
                _explainerDisposable?.Dispose();
            }
            catch (Exception)
            {
                // process is exiting; nothing useful to do
            }

            try
            {
                _translatorDisposable?.Dispose();
            }
            catch (Exception)
            {
                // process is exiting; nothing useful to do
            }

            try
            {
                _settingsController?.Dispose();
            }
            catch (Exception)
            {
                // process is exiting; nothing useful to do
            }

            _explainerDisposable = null;
            _translatorDisposable = null;
            _settingsController = null;
            return true;
        }

        public override void Load()
        {
            Logger = Log;
            ProbeEnabled = Config.Bind(
                "Probe",
                "Enabled",
                true,
                "Log the current dialogue line, speaker and entry id when the game shows a new subtitle.");

            var hotkey = Config.Bind(
                "Study",
                "Hotkey",
                "H",
                "Key that opens the study panel (a Unity KeyCode name, e.g. H, F8, F9). Function keys may need Fn on Mac keyboards.");
            var docked = Config.Bind(
                "Study",
                "Docked",
                true,
                "Keep the study panel docked on the left side of the screen and update it live as dialogue continues. H still hides/shows it.");
            var learnLanguage = Config.Bind(
                "Study",
                "LearnLanguage",
                "English",
                "Language being learned (the language of the game dialogue and words), e.g. English, German, French, Spanish. Free dictionaries: language packs in data/language-packs/ (any pair), WordNet for English, and the keyless free web dictionary fallback.");
            var targetLanguage = Config.Bind(
                "Study",
                "TargetLanguage",
                "Russian",
                "Language of the explanations and translations. Any language name the LLM understands, e.g. Russian, Turkish, Polish, Spanish.");
            var learnerLevel = Config.Bind(
                "Study",
                "LearnerLevel",
                "B1",
                "Learner level used in the prompt (A1-C2).");
            var closeAfterSave = Config.Bind(
                "Study",
                "CloseAfterSave",
                true,
                "Hide the study panel right after a card is saved into the deck (duplicates and saves still waiting for the AI answer keep the panel open).");
            var translateOnlyReplies = Config.Bind(
                "Study",
                "TranslateOnlyReplies",
                false,
                "When true, only your own reply option cards show the Translate button; sentence cards for NPC/other lines stay in the language being learned (and are never translated). Word cards are unchanged.");
            var ankiConnectUrl = Config.Bind(
                "Anki",
                "ConnectUrl",
                string.Empty,
                "Optional AnkiConnect URL of a running Anki desktop app, e.g. http://127.0.0.1:8765 (AnkiConnect add-on required). Leave empty (default) to use only the portable disco-study.apkg export. When set, every saved card is also pushed to Anki; a failed push is only logged and never blocks saving.");
            var provider = Config.Bind(
                "Llm",
                "Provider",
                "auto",
                "LLM provider: auto (default: Apple Intelligence on supported Macs, otherwise the OpenAI-compatible endpoint when ApiKey is set), apple (force Apple Intelligence), openai (force the HTTP endpoint).");
            var baseUrl = Config.Bind(
                "Llm",
                "BaseUrl",
                "https://api.openai.com/v1",
                "OpenAI-compatible API base URL (OpenAI, OpenRouter, a local Ollama server, ...). Used when Provider is auto without Apple Intelligence, or openai.");
            var apiKey = Config.Bind(
                "Llm",
                "ApiKey",
                string.Empty,
                "API key for the OpenAI-compatible endpoint. Not needed when Apple Intelligence is used (the default on supported Macs). Leave empty for offline WordNet only when no Apple Intelligence is available.");
            var model = Config.Bind(
                "Llm",
                "Model",
                "gpt-4o-mini",
                "Model name sent to the OpenAI-compatible LLM endpoint (Apple Intelligence uses its on-device model).");

            Logger.LogInfo($"{Name} {Version} loading");

            var harmony = new Harmony(Guid);
            var applied = SubtitleProbe.Apply(harmony);
            Logger.LogInfo($"Probe hooks applied: {applied}");

            // Offline dictionary and LLM cache live beside the plugin, never in the repository.
            var pluginDir = Path.Combine(Paths.PluginPath, "DiscoStudy");
            var wordNetPath = Path.Combine(pluginDir, "data", "wordnet-en.tsv");
            WordNetDictionary? dictionary = null;
            if (File.Exists(wordNetPath))
            {
                try
                {
                    var started = DateTime.UtcNow;
                    dictionary = WordNetDictionary.LoadFile(wordNetPath);
                    Logger.LogInfo($"WordNet loaded: {dictionary.SenseCount} senses, " +
                                   $"{dictionary.LemmaCount} lemmas in {(DateTime.UtcNow - started).TotalMilliseconds:F0} ms");
                }
                catch (Exception e)
                {
                    Logger.LogWarning("Could not load WordNet data: " + e.Message);
                }
            }
            else
            {
                Logger.LogWarning("WordNet data not found at " + wordNetPath + " (build it with tools/wordnet/build_wordnet.py)");
            }

            // Free offline language packs (Wiktionary/Kaikki TSV or .tsv.gz) live beside WordNet.
            var packsPath = Path.Combine(pluginDir, "data", "language-packs");
            var languagePacks = LanguagePackLibrary.LoadDirectory(packsPath);
            if (languagePacks.PackCount > 0)
            {
                foreach (var pack in languagePacks.Packs)
                {
                    Logger.LogInfo($"Language pack loaded: {pack.Info.Name} ({pack.Info.LearnLanguage} → {pack.Info.TargetLanguage}, {pack.LemmaCount} lemmas, {pack.SenseCount} entries)");
                }
            }
            else
            {
                Logger.LogInfo("No language packs in " + packsPath + " (English still uses WordNet; any pair can use the free web dictionary/translator)");
            }

            foreach (var packError in languagePacks.Errors)
            {
                Logger.LogWarning("Could not load language pack: " + packError);
            }

            var requestedProvider = ParseProvider(provider.Value, out var providerWarning);
            if (providerWarning.Length > 0)
            {
                Logger.LogWarning(providerWarning);
            }

            // Apple Intelligence (macOS Foundation Models, 26+): probe the small Swift helper beside
            // the plugin whenever it exists, even if the config currently forces OpenAI-compatible,
            // so the in-game settings UI can switch to Apple Intelligence live. On supported Macs
            // auto mode picks it by default; missing helper / older macOS / disabled Apple
            // Intelligence just leaves it unavailable for the fallback path.
            IAppleIntelligenceRunner? appleRunner = null;
            AppleIntelligenceProbe? appleProbe = null;
            var helperPath = Path.Combine(pluginDir, "DiscoStudyAppleAI");
            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX) &&
                File.Exists(helperPath))
            {
                var runner = new ProcessAppleIntelligenceRunner(helperPath, 40);
                try
                {
                    appleProbe = Task.Run(() => runner.ProbeAsync()).GetAwaiter().GetResult();
                }
                catch (Exception e)
                {
                    appleProbe = AppleIntelligenceProbe.Unavailable(e.Message);
                }

                if (appleProbe.Available)
                {
                    appleRunner = runner;
                    Logger.LogInfo($"Apple Intelligence available: {appleProbe.Model}");
                }
                else if (requestedProvider != LlmProvider.Auto || !string.IsNullOrWhiteSpace(apiKey.Value))
                {
                    Logger.LogInfo("Apple Intelligence unavailable: " + appleProbe.Reason);
                }
            }
            else if (requestedProvider == LlmProvider.AppleIntelligence && !File.Exists(helperPath))
            {
                appleProbe = AppleIntelligenceProbe.Unavailable("helper not found at " + helperPath);
                Logger.LogWarning("Apple Intelligence helper not found at " + helperPath + " (run scripts/build-apple-ai.sh).");
            }

            var settings = new LlmSettings
            {
                Provider = requestedProvider,
                AppleIntelligenceAvailable = appleProbe?.Available == true && appleRunner != null,
                BaseUrl = baseUrl.Value,
                ApiKey = apiKey.Value,
                Model = model.Value,
                LearnLanguage = learnLanguage.Value,
                TargetLanguage = targetLanguage.Value,
                LearnerLevel = learnerLevel.Value,
            };
            ExplanationCache? cache = null;
            try
            {
                cache = new ExplanationCache(Path.Combine(pluginDir, "cache"));
            }
            catch (Exception e)
            {
                Logger.LogWarning("Could not open explanation cache: " + e.Message);
            }

            SentenceCache? sentenceCache = null;
            try
            {
                sentenceCache = new SentenceCache(Path.Combine(pluginDir, "sentence-cache"));
            }
            catch (Exception e)
            {
                Logger.LogWarning("Could not open sentence cache: " + e.Message);
            }

            ParagraphCache? paragraphCache = null;
            try
            {
                paragraphCache = new ParagraphCache(Path.Combine(pluginDir, "paragraph-cache"));
            }
            catch (Exception e)
            {
                Logger.LogWarning("Could not open paragraph cache: " + e.Message);
            }

            RepliesGroupCache? repliesGroupCache = null;
            try
            {
                repliesGroupCache = new RepliesGroupCache(Path.Combine(pluginDir, "replies-cache"));
            }
            catch (Exception e)
            {
                Logger.LogWarning("Could not open replies cache: " + e.Message);
            }

            // Saved words (explicit Save on a card): one small JSON file beside the caches. The
            // Anki exporter in tools/anki reads it; nothing derived from the game is ever committed.
            WordStore? wordStore = null;
            try
            {
                wordStore = new WordStore(Path.Combine(pluginDir, "words.json"));
                if (wordStore.LoadError.Length > 0)
                {
                    Logger.LogWarning("Word list was unreadable and was moved aside: " + wordStore.LoadError);
                }
                else
                {
                    Logger.LogInfo($"Word list loaded: {wordStore.Count} saved word(s)");
                }
            }
            catch (Exception e)
            {
                Logger.LogWarning("Could not open the word list: " + e.Message);
            }

            // Both LLM clients exist for the lifetime of the plugin; LlmRouter picks the active one
            // per request from the live LlmSettings, so the settings UI can switch provider, model,
            // endpoint and API key without a restart.
            var appleClient = appleRunner != null ? new AppleIntelligenceClient(settings, appleRunner) : null;
            var openAiClient = new OpenAiCompatibleClient(settings);
            IExplainer explainer = new LlmRouter(settings, appleClient, openAiClient);
            var translator = new FreeWebTranslator();
            _explainerDisposable = explainer as IDisposable;
            _translatorDisposable = translator;
            var dependencies = new StudyDependencies(
                settings,
                dictionary,
                cache,
                explainer,
                "BepInEx/config/" + Guid + ".cfg",
                sentenceCache,
                translator,
                wordStore,
                closeAfterSave.Value,
                translateOnlyReplies.Value,
                null,
                paragraphCache,
                repliesGroupCache,
                languagePacks,
                translator);
            var settingsController = new SettingsController(
                Config,
                dependencies,
                settings,
                appleProbe,
                provider,
                baseUrl,
                apiKey,
                model,
                learnLanguage,
                targetLanguage,
                learnerLevel,
                closeAfterSave,
                translateOnlyReplies,
                ankiConnectUrl);
            _settingsController = settingsController;
            StudyPanelBehaviour.Settings = settingsController;
            StudyPanelBehaviour.Dependencies = dependencies;
            StudyPanelBehaviour.ToggleKey = Enum.TryParse<KeyCode>(hotkey.Value, true, out var parsedKey)
                ? parsedKey
                : KeyCode.H;
            StudyPanelBehaviour.Docked = docked.Value;

            if (dependencies.AnkiConnect != null)
            {
                Logger.LogInfo("AnkiConnect push enabled: " + dependencies.AnkiConnect.Url);
            }

            Logger.LogInfo("In-game settings: sliders HUD icon (target=" + settings.TargetLanguage + ", learn=" + settings.LearnLanguage + ", level=" + settings.LearnerLevel + ")");

            Logger.LogInfo($"Study settings: hotkey={StudyPanelBehaviour.ToggleKey}, docked={StudyPanelBehaviour.Docked}, learnLanguage={settings.LearnLanguage}, targetLanguage={settings.TargetLanguage}, " +
                           $"llm={DescribeLlm(settings)}");

            ClassInjector.RegisterTypeInIl2Cpp<StudyPanelBehaviour>();
            AddComponent<StudyPanelBehaviour>();
        }

        private static LlmProvider ParseProvider(string? value, out string warning)
        {
            warning = string.Empty;
            var text = (value ?? string.Empty).Trim().ToLowerInvariant();
            switch (text)
            {
                case "":
                case "auto":
                    return LlmProvider.Auto;
                case "apple":
                case "apple-intelligence":
                case "appleintelligence":
                    return LlmProvider.AppleIntelligence;
                case "openai":
                case "openai-compatible":
                case "api":
                    return LlmProvider.OpenAiCompatible;
                default:
                    warning = "Unknown Llm.Provider '" + value + "'; using auto.";
                    return LlmProvider.Auto;
            }
        }

        private static string DescribeLlm(LlmSettings settings)
        {
            switch (settings.ResolvedProvider)
            {
                case ResolvedLlmProvider.AppleIntelligence:
                    return "apple-intelligence";
                case ResolvedLlmProvider.OpenAiCompatible:
                    return settings.Model;
                default:
                    return "not configured (offline only)";
            }
        }
    }
}

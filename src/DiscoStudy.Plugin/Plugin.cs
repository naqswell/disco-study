using System;
using System.IO;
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
                "Hide the study panel right after a word is saved into the deck (saves that go to the recap tray keep the panel open).");
            var baseUrl = Config.Bind(
                "Llm",
                "BaseUrl",
                "https://api.openai.com/v1",
                "OpenAI-compatible API base URL (OpenAI, OpenRouter, a local Ollama server, ...).");
            var apiKey = Config.Bind(
                "Llm",
                "ApiKey",
                string.Empty,
                "API key for the LLM endpoint. Leave empty to use only the offline WordNet dictionary.");
            var model = Config.Bind(
                "Llm",
                "Model",
                "gpt-4o-mini",
                "Model name sent to the LLM endpoint.");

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

            var settings = new LlmSettings
            {
                BaseUrl = baseUrl.Value,
                ApiKey = apiKey.Value,
                Model = model.Value,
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

            StudyPanelBehaviour.Dependencies = new StudyDependencies(
                settings,
                dictionary,
                cache,
                new OpenAiCompatibleClient(settings),
                "BepInEx/config/" + Guid + ".cfg",
                sentenceCache,
                new FreeWebTranslator(),
                wordStore,
                closeAfterSave.Value);
            StudyPanelBehaviour.ToggleKey = Enum.TryParse<KeyCode>(hotkey.Value, true, out var parsedKey)
                ? parsedKey
                : KeyCode.H;
            StudyPanelBehaviour.Docked = docked.Value;

            Logger.LogInfo($"Study settings: hotkey={StudyPanelBehaviour.ToggleKey}, docked={StudyPanelBehaviour.Docked}, targetLanguage={settings.TargetLanguage}, " +
                           $"llm={(settings.IsConfigured ? settings.Model : "not configured (offline only)")}");

            ClassInjector.RegisterTypeInIl2Cpp<StudyPanelBehaviour>();
            AddComponent<StudyPanelBehaviour>();
        }
    }
}

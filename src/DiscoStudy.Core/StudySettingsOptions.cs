using System;
using System.Collections.Generic;

namespace DiscoStudy.Core
{
    /// <summary>A named preset value (e.g. "OpenAI" → https://api.openai.com/v1).</summary>
    public sealed class SettingsPreset
    {
        public SettingsPreset(string label, string value)
        {
            Label = label ?? string.Empty;
            Value = value ?? string.Empty;
        }

        public string Label { get; }

        public string Value { get; }
    }

    /// <summary>One LLM provider choice for the settings UI.</summary>
    public sealed class ProviderOption
    {
        public ProviderOption(string label, LlmProvider provider)
        {
            Label = label ?? string.Empty;
            Provider = provider;
        }

        public string Label { get; }

        public LlmProvider Provider { get; }
    }

    /// <summary>
    /// Presets offered by the in-game settings UI. Pure data so the choices and their defaults
    /// are unit-tested; any value can still be typed in the UI (or edited in the config file).
    /// </summary>
    public static class StudySettingsOptions
    {
        /// <summary>Explanation / translation languages (language names as the prompts expect them).</summary>
        public static readonly IReadOnlyList<string> TargetLanguages = new[]
        {
            "Russian", "English", "Ukrainian", "Turkish", "Polish", "Spanish",
            "German", "French", "Italian", "Portuguese", "Dutch", "Czech",
            "Swedish", "Greek", "Chinese", "Japanese", "Korean", "Arabic",
        };

        /// <summary>Languages the learner may be learning (the language of the game line).</summary>
        public static readonly IReadOnlyList<string> LearnLanguages = new[]
        {
            "English", "German", "French", "Spanish", "Italian", "Portuguese",
            "Russian", "Ukrainian", "Polish", "Turkish", "Dutch", "Czech",
            "Swedish", "Greek", "Chinese", "Japanese", "Korean", "Arabic",
        };

        public static readonly IReadOnlyList<string> LearnerLevels = new[]
        {
            "A1", "A2", "B1", "B2", "C1", "C2",
        };

        public static readonly IReadOnlyList<ProviderOption> Providers = new[]
        {
            new ProviderOption("Auto", LlmProvider.Auto),
            new ProviderOption("Apple Intelligence", LlmProvider.AppleIntelligence),
            new ProviderOption("OpenAI-compatible", LlmProvider.OpenAiCompatible),
        };

        /// <summary>Common OpenAI-compatible model names (free text can still be typed in the UI).</summary>
        public static readonly IReadOnlyList<string> ModelPresets = new[]
        {
            "gpt-4o-mini", "gpt-4o", "gpt-4.1-mini", "gpt-4.1", "o4-mini",
            "llama3.2:3b", "llama3.1:8b", "qwen2.5:7b", "mistral",
        };

        /// <summary>Common OpenAI-compatible endpoints.</summary>
        public static readonly IReadOnlyList<SettingsPreset> BaseUrlPresets = new[]
        {
            new SettingsPreset("OpenAI", "https://api.openai.com/v1"),
            new SettingsPreset("OpenRouter", "https://openrouter.ai/api/v1"),
            new SettingsPreset("Ollama", "http://127.0.0.1:11434/v1"),
            new SettingsPreset("LM Studio", "http://127.0.0.1:1234/v1"),
        };

        /// <summary>AnkiConnect choices: empty = off, otherwise the local add-on URL.</summary>
        public const string LocalAnkiConnectUrl = "http://127.0.0.1:8765";

        /// <summary>Human label for a provider option.</summary>
        public static string ProviderLabel(LlmProvider provider)
        {
            foreach (var option in Providers)
            {
                if (option.Provider == provider)
                {
                    return option.Label;
                }
            }

            return provider.ToString();
        }

        /// <summary>Config-file spelling: "auto", "apple" or "openai".</summary>
        public static string ProviderConfigValue(LlmProvider provider)
        {
            switch (provider)
            {
                case LlmProvider.AppleIntelligence:
                    return "apple";
                case LlmProvider.OpenAiCompatible:
                    return "openai";
                default:
                    return "auto";
            }
        }

        /// <summary>True when <paramref name="value"/> equals <paramref name="candidate"/> ignoring case and outer whitespace.</summary>
        public static bool SameValue(string? value, string? candidate)
        {
            return string.Equals((value ?? string.Empty).Trim(), (candidate ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }
}

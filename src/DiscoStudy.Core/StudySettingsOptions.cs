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

        /// <summary>OpenAI model presets (shown when the endpoint is api.openai.com).</summary>
        public static readonly IReadOnlyList<string> OpenAiModelPresets = new[]
        {
            "gpt-4o-mini", "gpt-4o", "gpt-4.1-mini", "gpt-4.1", "o4-mini",
        };

        /// <summary>Alibaba Token Plan chat models available on its OpenAI-compatible endpoint.</summary>
        public static readonly IReadOnlyList<string> AlibabaTokenPlanModelPresets = new[]
        {
            "qwen3.8-flash", "qwen3.8-max", "qwen3.7-plus", "qwen3.7-max",
            "deepseek-v4.1-flash", "deepseek-v4.1-flash-1214", "deepseek-v4-pro", "glm-5.4",
        };

        /// <summary>Local (Ollama / LM Studio) model presets.</summary>
        public static readonly IReadOnlyList<string> LocalModelPresets = new[]
        {
            "llama3.2:3b", "llama3.1:8b", "qwen2.5:7b", "mistral",
        };

        /// <summary>All common model names (default/generic endpoints; free text can still be typed in the UI).</summary>
        public static readonly IReadOnlyList<string> ModelPresets = new[]
        {
            "gpt-4o-mini", "gpt-4o", "gpt-4.1-mini", "gpt-4.1", "o4-mini",
            "qwen3.8-flash", "qwen3.8-max", "qwen3.7-plus", "qwen3.7-max",
            "deepseek-v4.1-flash", "deepseek-v4.1-flash-1214", "deepseek-v4-pro", "glm-5.4",
            "llama3.2:3b", "llama3.1:8b", "qwen2.5:7b", "mistral",
        };

        /// <summary>The Alibaba Token Plan OpenAI-compatible endpoint.</summary>
        public const string AlibabaTokenPlanBaseUrl = "https://token-plan.ap-southeast-1.maas.aliyuncs.com/compatible-mode/v1";

        /// <summary>Common OpenAI-compatible endpoints.</summary>
        public static readonly IReadOnlyList<SettingsPreset> BaseUrlPresets = new[]
        {
            new SettingsPreset("OpenAI", "https://api.openai.com/v1"),
            new SettingsPreset("Alibaba Token Plan", AlibabaTokenPlanBaseUrl),
            new SettingsPreset("OpenRouter", "https://openrouter.ai/api/v1"),
            new SettingsPreset("Ollama", "http://127.0.0.1:11434/v1"),
            new SettingsPreset("LM Studio", "http://127.0.0.1:1234/v1"),
        };

        /// <summary>
        /// Model presets for the configured endpoint: Alibaba Token Plan shows its qwen/deepseek/glm
        /// chat models, api.openai.com the GPT models, local endpoints the Ollama/LM Studio names,
        /// and any other/custom endpoint all common presets. The UI still allows typing any model.
        /// </summary>
        public static IReadOnlyList<string> ModelPresetsFor(string? baseUrl)
        {
            var url = (baseUrl ?? string.Empty).Trim().ToLowerInvariant();
            if (url.Length == 0)
            {
                return ModelPresets;
            }

            if (url.Contains("token-plan") || url.Contains("aliyuncs.com"))
            {
                return AlibabaTokenPlanModelPresets;
            }

            if (url.Contains("api.openai.com"))
            {
                return OpenAiModelPresets;
            }

            if (url.Contains("localhost") || url.Contains("127.0.0.1"))
            {
                return LocalModelPresets;
            }

            return ModelPresets;
        }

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

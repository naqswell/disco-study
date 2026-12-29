using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using DiscoStudy.Core;

namespace DiscoStudy.Plugin
{
    /// <summary>
    /// Live settings used by the in-game settings overlay. Every change is applied immediately to
    /// the shared <see cref="LlmSettings"/> / <see cref="StudyDependencies"/> (so the next lookup,
    /// card render or save uses it) and written back through BepInEx ConfigEntry values so the
    /// config file persists it for the next launch.
    /// </summary>
    internal sealed class SettingsController : IDisposable
    {
        private readonly ConfigFile _config;
        private readonly StudyDependencies _dependencies;
        private readonly LlmSettings _settings;
        private readonly ConfigEntry<string> _provider;
        private readonly ConfigEntry<string> _baseUrl;
        private readonly ConfigEntry<string> _apiKey;
        private readonly ConfigEntry<string> _model;
        private readonly ConfigEntry<string> _learnLanguage;
        private readonly ConfigEntry<string> _targetLanguage;
        private readonly ConfigEntry<string> _learnerLevel;
        private readonly ConfigEntry<bool> _closeAfterSave;
        private readonly ConfigEntry<bool> _translateOnlyReplies;
        private readonly ConfigEntry<string> _ankiConnectUrl;
        private readonly string _appleReason;
        private readonly string _appleModel;
        private AnkiConnectClient? _ankiConnect;

        public SettingsController(
            ConfigFile config,
            StudyDependencies dependencies,
            LlmSettings settings,
            AppleIntelligenceProbe? appleProbe,
            ConfigEntry<string> provider,
            ConfigEntry<string> baseUrl,
            ConfigEntry<string> apiKey,
            ConfigEntry<string> model,
            ConfigEntry<string> learnLanguage,
            ConfigEntry<string> targetLanguage,
            ConfigEntry<string> learnerLevel,
            ConfigEntry<bool> closeAfterSave,
            ConfigEntry<bool> translateOnlyReplies,
            ConfigEntry<string> ankiConnectUrl)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _dependencies = dependencies ?? throw new ArgumentNullException(nameof(dependencies));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _provider = provider;
            _baseUrl = baseUrl;
            _apiKey = apiKey;
            _model = model;
            _learnLanguage = learnLanguage;
            _targetLanguage = targetLanguage;
            _learnerLevel = learnerLevel;
            _closeAfterSave = closeAfterSave;
            _translateOnlyReplies = translateOnlyReplies;
            _ankiConnectUrl = ankiConnectUrl;
            _appleReason = appleProbe != null && !appleProbe.Available ? appleProbe.Reason : string.Empty;
            _appleModel = appleProbe != null && appleProbe.Available ? appleProbe.Model : string.Empty;

            _dependencies.CloseAfterSave = closeAfterSave.Value;
            _dependencies.TranslateOnlyReplies = translateOnlyReplies.Value;
            UpdateAnkiClient();
        }

        public string LearnLanguage => StudyPrompts.NormalizeLanguage(_learnLanguage.Value, StudyPrompts.DefaultLearnLanguage);

        public string TargetLanguage => StudyPrompts.NormalizeLanguage(_targetLanguage.Value, StudyPrompts.DefaultLearnLanguage);

        public string LearnerLevel => StudyPrompts.NormalizeLevel(_learnerLevel.Value);

        public LlmProvider Provider => _settings.Provider;

        public string BaseUrl => string.IsNullOrWhiteSpace(_baseUrl.Value) ? "https://api.openai.com/v1" : _baseUrl.Value.Trim();

        public string ApiKey => (_apiKey.Value ?? string.Empty).Trim();

        public string Model => string.IsNullOrWhiteSpace(_model.Value) ? "gpt-4o-mini" : _model.Value.Trim();

        public bool CloseAfterSave => _closeAfterSave.Value;

        public bool TranslateOnlyReplies => _translateOnlyReplies.Value;

        public bool AppleAvailable => _settings.AppleIntelligenceAvailable;

        public string AppleUnavailableReason => _appleReason;

        public string AnkiConnectUrl => (_ankiConnectUrl.Value ?? string.Empty).Trim();

        /// <summary>What free dictionaries/translation are available right now (shown in Settings).</summary>
        public string DictionarySummary()
        {
            var parts = new List<string>();
            if (_dependencies.Dictionary != null)
            {
                parts.Add("WordNet (English)");
            }

            var packs = _dependencies.LanguagePacks;
            if (packs != null && packs.PackCount > 0)
            {
                foreach (var pack in packs.Packs)
                {
                    parts.Add(pack.Info.Name);
                }
            }

            parts.Add("free web dictionary + translator (online fallback)");
            var summary = string.Join(" · ", parts);
            if (packs != null && packs.Errors.Count > 0)
            {
                summary += " · " + packs.Errors.Count + " pack error(s), see log";
            }

            return summary;
        }

        /// <summary>One-line status shown under the Settings title: what the AI will actually use right now.</summary>
        public string StatusText()
        {
            switch (_settings.ResolvedProvider)
            {
                case ResolvedLlmProvider.AppleIntelligence:
                    return "AI: Apple Intelligence on-device" + (string.IsNullOrWhiteSpace(_appleModel) ? string.Empty : " (" + _appleModel + ")");
                case ResolvedLlmProvider.OpenAiCompatible:
                    return "AI: OpenAI-compatible · " + Model + " @ " + BaseUrl;
                default:
                    if (_settings.Provider == LlmProvider.AppleIntelligence && !_settings.AppleIntelligenceAvailable)
                    {
                        return "AI off: Apple Intelligence is unavailable" + (string.IsNullOrWhiteSpace(_appleReason) ? "." : " (" + _appleReason + ").") +
                               (string.IsNullOrWhiteSpace(ApiKey) ? " Switch provider or add an API key." : string.Empty);
                    }

                    if (_settings.Provider == LlmProvider.Auto && !_settings.AppleIntelligenceAvailable && string.IsNullOrWhiteSpace(ApiKey))
                    {
                        return "AI off: Apple Intelligence unavailable" +
                               (string.IsNullOrWhiteSpace(_appleReason) ? string.Empty : " (" + _appleReason + ")") +
                               " — add an API key below.";
                    }

                    if (string.IsNullOrWhiteSpace(ApiKey))
                    {
                        return "AI off: add an API key for the OpenAI-compatible endpoint.";
                    }

                    return "AI off: check the provider, API key and endpoint.";
            }
        }

        public void SetTargetLanguage(string value)
        {
            var normalized = StudyPrompts.NormalizeLanguage(value, StudyPrompts.DefaultLearnLanguage);
            _targetLanguage.Value = normalized;
            _settings.TargetLanguage = normalized;
            Save();
        }

        public void SetLearnLanguage(string value)
        {
            var normalized = StudyPrompts.NormalizeLanguage(value, StudyPrompts.DefaultLearnLanguage);
            _learnLanguage.Value = normalized;
            _settings.LearnLanguage = normalized;
            Save();
        }

        public void SetLearnerLevel(string value)
        {
            var normalized = StudyPrompts.NormalizeLevel(value);
            _learnerLevel.Value = normalized;
            _settings.LearnerLevel = normalized;
            Save();
        }

        public void SetProvider(LlmProvider provider)
        {
            _provider.Value = StudySettingsOptions.ProviderConfigValue(provider);
            _settings.Provider = provider;
            Save();
        }

        public void SetBaseUrl(string value)
        {
            var trimmed = (value ?? string.Empty).Trim();
            if (trimmed.Length == 0)
            {
                return;
            }

            _baseUrl.Value = trimmed;
            _settings.BaseUrl = trimmed;
            Save();
        }

        public void SetModel(string value)
        {
            var trimmed = (value ?? string.Empty).Trim();
            if (trimmed.Length == 0)
            {
                return;
            }

            _model.Value = trimmed;
            _settings.Model = trimmed;
            Save();
        }

        public void SetApiKey(string value)
        {
            var trimmed = (value ?? string.Empty).Trim();
            _apiKey.Value = trimmed;
            _settings.ApiKey = trimmed;
            Save();
        }

        public void SetCloseAfterSave(bool value)
        {
            _closeAfterSave.Value = value;
            _dependencies.CloseAfterSave = value;
            Save();
        }

        public void SetTranslateOnlyReplies(bool value)
        {
            _translateOnlyReplies.Value = value;
            _dependencies.TranslateOnlyReplies = value;
            Save();
        }

        public void SetAnkiConnectUrl(string value)
        {
            var trimmed = (value ?? string.Empty).Trim();
            _ankiConnectUrl.Value = trimmed;
            UpdateAnkiClient();
            Save();
        }

        private void UpdateAnkiClient()
        {
            var old = _ankiConnect;
            _ankiConnect = null;
            if (old != null)
            {
                try
                {
                    old.Dispose();
                }
                catch (Exception)
                {
                    // best effort on live URL change
                }
            }

            var url = AnkiConnectUrl;
            if (url.Length == 0)
            {
                _dependencies.AnkiConnect = null;
                return;
            }

            _ankiConnect = new AnkiConnectClient(url);
            _dependencies.AnkiConnect = _ankiConnect;
        }

        private void Save()
        {
            try
            {
                _config.Save();
            }
            catch (Exception e)
            {
                Plugin.Logger?.LogWarning("Could not save plugin config: " + e.Message);
            }
        }

        public void Dispose()
        {
            var client = _ankiConnect;
            _ankiConnect = null;
            _dependencies.AnkiConnect = null;
            try
            {
                client?.Dispose();
            }
            catch (Exception)
            {
                // process is exiting
            }
        }
    }
}

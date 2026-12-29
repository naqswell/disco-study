using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DiscoStudy.Core
{
    /// <summary>Which LLM provider the user asked for.</summary>
    public enum LlmProvider
    {
        /// <summary>Apple Intelligence when available on this Mac, else OpenAI-compatible when configured, else offline.</summary>
        Auto,

        /// <summary>Force Apple Intelligence (Foundation Models); offline if unavailable.</summary>
        AppleIntelligence,

        /// <summary>Force the OpenAI-compatible HTTP endpoint.</summary>
        OpenAiCompatible,
    }

    /// <summary>The provider actually chosen after checking availability/configuration.</summary>
    public enum ResolvedLlmProvider
    {
        None,
        AppleIntelligence,
        OpenAiCompatible,
    }

    /// <summary>User settings for the LLM lookup. Apple Intelligence is the default on supported Macs; any OpenAI-compatible endpoint works too.</summary>
    public sealed class LlmSettings
    {
        /// <summary>auto (default), apple or openai.</summary>
        public LlmProvider Provider { get; set; } = LlmProvider.Auto;

        /// <summary>Set by the plugin after probing the macOS Apple Intelligence helper.</summary>
        public bool AppleIntelligenceAvailable { get; set; }

        public string BaseUrl { get; set; } = "https://api.openai.com/v1";

        public string ApiKey { get; set; } = string.Empty;

        public string Model { get; set; } = "gpt-4o-mini";

        /// <summary>Language of the explanation and translation; any language name (e.g. "Russian", "Turkish").</summary>
        public string TargetLanguage { get; set; } = "English";

        /// <summary>Language the learner is learning (the language of the game line being read); e.g. "English", "German".</summary>
        public string LearnLanguage { get; set; } = "English";

        public string LearnerLevel { get; set; } = "B1";

        public int TimeoutSeconds { get; set; } = 40;

        public bool OpenAiConfigured =>
            !string.IsNullOrWhiteSpace(ApiKey) &&
            !string.IsNullOrWhiteSpace(BaseUrl) &&
            !string.IsNullOrWhiteSpace(Model);

        /// <summary>Chosen provider: explicit choice wins; auto prefers Apple Intelligence, then OpenAI-compatible.</summary>
        public ResolvedLlmProvider ResolvedProvider
        {
            get
            {
                switch (Provider)
                {
                    case LlmProvider.AppleIntelligence:
                        return AppleIntelligenceAvailable ? ResolvedLlmProvider.AppleIntelligence : ResolvedLlmProvider.None;

                    case LlmProvider.OpenAiCompatible:
                        return OpenAiConfigured ? ResolvedLlmProvider.OpenAiCompatible : ResolvedLlmProvider.None;

                    default:
                        if (AppleIntelligenceAvailable)
                        {
                            return ResolvedLlmProvider.AppleIntelligence;
                        }

                        return OpenAiConfigured ? ResolvedLlmProvider.OpenAiCompatible : ResolvedLlmProvider.None;
                }
            }
        }

        public bool IsConfigured => ResolvedProvider != ResolvedLlmProvider.None;

        /// <summary>True when the language being learned is English (WordNet and the English name-skip heuristic apply).</summary>
        public bool LearnsEnglish => string.Equals(
            StudyPrompts.NormalizeLanguage(LearnLanguage),
            "English",
            StringComparison.OrdinalIgnoreCase);

        /// <summary>Model key used for cache keys/logs: "apple-intelligence" on-device, else the configured HTTP model.</summary>
        public string ActiveModel => ResolvedProvider == ResolvedLlmProvider.AppleIntelligence ? "apple-intelligence" : Model;
    }

    public sealed class LlmException : Exception
    {
        public LlmException(string message, Exception? inner = null)
            : base(message, inner)
        {
        }
    }

    /// <summary>Minimal client for the OpenAI /chat/completions format (OpenAI, OpenRouter, Ollama, ...).</summary>
    public sealed class OpenAiCompatibleClient : IExplainer, IDisposable
    {
        private readonly LlmSettings _settings;
        private readonly HttpClient _http;
        private readonly bool _ownsHttp;

        public OpenAiCompatibleClient(LlmSettings settings, HttpClient? httpClient = null)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            if (httpClient == null)
            {
                _http = new HttpClient { Timeout = TimeSpan.FromSeconds(Math.Max(5, settings.TimeoutSeconds)) };
                _ownsHttp = true;
            }
            else
            {
                _http = httpClient;
                _ownsHttp = false;
            }
        }

        public async Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default)
        {
            var content = await CompleteAsync(
                StudyPrompts.System(_settings.TargetLanguage, _settings.LearnerLevel, _settings.LearnLanguage),
                StudyPrompts.User(_settings.TargetLanguage, _settings.LearnerLevel, speaker, line, word, replyOption, _settings.LearnLanguage),
                400,
                cancellationToken).ConfigureAwait(false);
            var explanation = LlmExplanation.FromModelContent(content);
            if (explanation.IsEmpty)
            {
                throw new LlmException("LLM returned an empty answer.");
            }

            return explanation;
        }

        public async Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default)
        {
            var content = await CompleteAsync(
                StudyPrompts.SystemSentence(_settings.TargetLanguage, _settings.LearnerLevel, _settings.LearnLanguage),
                StudyPrompts.UserSentence(_settings.TargetLanguage, _settings.LearnerLevel, speaker, sentence, context, replyOption, _settings.LearnLanguage),
                560,
                cancellationToken).ConfigureAwait(false);
            var explanation = SentenceExplanation.FromModelContent(content, sentence);
            if (explanation.IsEmpty)
            {
                throw new LlmException("LLM returned an empty answer.");
            }

            return explanation;
        }

        public async Task<ParagraphExplanation> ExplainParagraphAsync(IReadOnlyList<ParagraphSentence> sentences, CancellationToken cancellationToken = default)
        {
            var content = await CompleteAsync(
                StudyPrompts.SystemParagraph(_settings.TargetLanguage, _settings.LearnerLevel, _settings.LearnLanguage),
                StudyPrompts.UserParagraph(_settings.TargetLanguage, _settings.LearnerLevel, _settings.LearnLanguage, sentences),
                520,
                cancellationToken).ConfigureAwait(false);
            var explanation = ParagraphExplanation.FromModelContent(content, sentences);
            if (explanation.IsEmpty)
            {
                throw new LlmException("LLM returned an empty answer.");
            }

            return explanation;
        }

        public async Task<RepliesGroupExplanation> ExplainRepliesGroupAsync(IReadOnlyList<string> options, CancellationToken cancellationToken = default)
        {
            var content = await CompleteAsync(
                StudyPrompts.SystemReplies(_settings.TargetLanguage, _settings.LearnerLevel, _settings.LearnLanguage),
                StudyPrompts.UserReplies(_settings.TargetLanguage, _settings.LearnerLevel, _settings.LearnLanguage, options),
                400,
                cancellationToken).ConfigureAwait(false);
            var explanation = RepliesGroupExplanation.FromModelContent(content, options != null ? options.Count : 0);
            if (explanation.IsEmpty)
            {
                throw new LlmException("LLM returned an empty answer.");
            }

            return explanation;
        }

        private async Task<string> CompleteAsync(string systemPrompt, string userPrompt, int maxTokens, CancellationToken cancellationToken)
        {
            if (!_settings.OpenAiConfigured)
            {
                throw new LlmException("LLM is not configured: set BaseUrl, ApiKey and Model in the plugin config.");
            }

            var url = _settings.BaseUrl.TrimEnd('/') + "/chat/completions";
            var payload = new
            {
                model = _settings.Model,
                temperature = 0.2,
                max_tokens = maxTokens,
                messages = new[]
                {
                    new { role = "system", content = systemPrompt },
                    new { role = "user", content = userPrompt },
                },
            };

            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.ApiKey);
            request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (TaskCanceledException e)
            {
                throw new LlmException("LLM request timed out.", e);
            }
            catch (HttpRequestException e)
            {
                throw new LlmException("LLM request failed: " + e.Message, e);
            }

            using (response)
            {
                var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    throw new LlmException($"LLM returned HTTP {(int)response.StatusCode}: {Clip(body, 200)}");
                }

                return ExtractContent(body);
            }
        }

        public void Dispose()
        {
            if (_ownsHttp)
            {
                _http.Dispose();
            }
        }

        internal static string ExtractContent(string responseBody)
        {
            try
            {
                using var document = JsonDocument.Parse(responseBody);
                var root = document.RootElement;
                if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
                {
                    var first = choices[0];
                    if (first.TryGetProperty("message", out var message) && message.TryGetProperty("content", out var content))
                    {
                        if (content.ValueKind == JsonValueKind.String)
                        {
                            return content.GetString() ?? string.Empty;
                        }

                        // Some providers return content as an array of parts.
                        if (content.ValueKind == JsonValueKind.Array)
                        {
                            var builder = new StringBuilder();
                            foreach (var part in content.EnumerateArray())
                            {
                                if (part.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                                {
                                    builder.Append(text.GetString());
                                }
                            }

                            return builder.ToString();
                        }
                    }
                }
            }
            catch (JsonException)
            {
                // fall through
            }

            return string.Empty;
        }

        private static string Clip(string value, int max)
        {
            return value.Length <= max ? value : value.Substring(0, max) + "...";
        }
    }
}

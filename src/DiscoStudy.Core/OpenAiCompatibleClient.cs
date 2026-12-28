using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DiscoStudy.Core
{
    /// <summary>User settings for the LLM lookup. Any OpenAI-compatible endpoint works.</summary>
    public sealed class LlmSettings
    {
        public string BaseUrl { get; set; } = "https://api.openai.com/v1";

        public string ApiKey { get; set; } = string.Empty;

        public string Model { get; set; } = "gpt-4o-mini";

        /// <summary>Language of the explanation and translation; any language name (e.g. "Russian", "Turkish").</summary>
        public string TargetLanguage { get; set; } = "English";

        public string LearnerLevel { get; set; } = "B1";

        public int TimeoutSeconds { get; set; } = 40;

        public bool IsConfigured =>
            !string.IsNullOrWhiteSpace(ApiKey) &&
            !string.IsNullOrWhiteSpace(BaseUrl) &&
            !string.IsNullOrWhiteSpace(Model);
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
                StudyPrompts.System(_settings.TargetLanguage, _settings.LearnerLevel),
                StudyPrompts.User(_settings.TargetLanguage, _settings.LearnerLevel, speaker, line, word, replyOption),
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
                StudyPrompts.SystemSentence(_settings.TargetLanguage, _settings.LearnerLevel),
                StudyPrompts.UserSentence(_settings.TargetLanguage, _settings.LearnerLevel, speaker, sentence, context, replyOption),
                560,
                cancellationToken).ConfigureAwait(false);
            var explanation = SentenceExplanation.FromModelContent(content, sentence);
            if (explanation.IsEmpty)
            {
                throw new LlmException("LLM returned an empty answer.");
            }

            return explanation;
        }

        private async Task<string> CompleteAsync(string systemPrompt, string userPrompt, int maxTokens, CancellationToken cancellationToken)
        {
            if (!_settings.IsConfigured)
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

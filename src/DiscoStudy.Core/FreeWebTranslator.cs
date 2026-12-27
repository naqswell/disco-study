using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DiscoStudy.Core
{
    /// <summary>Plain text translation into the learner's language (no LLM, no API key needed).</summary>
    public interface ITranslator
    {
        Task<string> TranslateAsync(string text, string sourceLanguage, string targetLanguage, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Keyless web translator used when the LLM is not configured (or for a quick translation of a
    /// line/sentence). Uses the public Google Translate web endpoint with the dictionary
    /// extension client id (client=dict-chrome-ex; the older client=gtx is rate-limited with 429
    /// from .NET's HttpClient) and parses its nested JSON: [[["translated","source",...],...],...].
    /// No API key, free, rate-limited by the service; a failure is reported as an exception so the
    /// card can show it.
    /// </summary>
    public sealed class FreeWebTranslator : ITranslator, IDisposable
    {
        private readonly HttpClient _http;
        private readonly bool _ownsHttp;
        private readonly string _endpoint;

        public FreeWebTranslator(HttpClient? httpClient = null, string endpoint = "https://translate.googleapis.com/translate_a/single")
        {
            _endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
            if (httpClient == null)
            {
                _http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
                _ownsHttp = true;
            }
            else
            {
                _http = httpClient;
                _ownsHttp = false;
            }
        }

        public static string LanguageCode(string? language)
        {
            var name = (language ?? string.Empty).Trim().ToLowerInvariant();
            switch (name)
            {
                case "russian":
                case "ru":
                    return "ru";
                case "english":
                case "en":
                    return "en";
                case "turkish":
                case "tr":
                    return "tr";
                case "polish":
                case "pl":
                    return "pl";
                case "spanish":
                case "es":
                    return "es";
                case "german":
                case "de":
                    return "de";
                case "french":
                case "fr":
                    return "fr";
                case "italian":
                case "it":
                    return "it";
                case "portuguese":
                case "pt":
                    return "pt";
                case "ukrainian":
                case "uk":
                    return "uk";
                case "chinese":
                case "zh":
                    return "zh-CN";
                case "japanese":
                case "ja":
                    return "ja";
                case "korean":
                case "ko":
                    return "ko";
                case "arabic":
                case "ar":
                    return "ar";
                case "dutch":
                case "nl":
                    return "nl";
                case "czech":
                case "cs":
                    return "cs";
                case "swedish":
                case "sv":
                    return "sv";
                case "greek":
                case "el":
                    return "el";
                default:
                    return name.Length >= 2 ? name.Substring(0, 2) : "en";
            }
        }

        public async Task<string> TranslateAsync(string text, string sourceLanguage, string targetLanguage, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            var source = LanguageCode(sourceLanguage);
            var target = LanguageCode(targetLanguage);
            if (source == target || target == "en")
            {
                return text; // English -> English: nothing to do
            }

            var url = _endpoint + "?client=dict-chrome-ex&sl=" + Uri.EscapeDataString(source) + "&tl=" + Uri.EscapeDataString(target) +
                      "&dt=t&q=" + Uri.EscapeDataString(text!);

            string body;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    throw new LlmException($"Translator returned HTTP {(int)response.StatusCode}.");
                }

                body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException e) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (TaskCanceledException e)
            {
                throw new LlmException("Translator request timed out.", e);
            }
            catch (HttpRequestException e)
            {
                throw new LlmException("Translator request failed: " + e.Message, e);
            }

            var result = ParseTranslation(body);
            if (string.IsNullOrWhiteSpace(result))
            {
                throw new LlmException("Translator returned an empty answer.");
            }

            return result;
        }

        /// <summary>Extracts the translated text from the nested-array JSON response.</summary>
        public static string ParseTranslation(string responseBody)
        {
            try
            {
                using var document = JsonDocument.Parse(responseBody);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
                {
                    return string.Empty;
                }

                if (root[0].ValueKind == JsonValueKind.String)
                {
                    // Flat array of translated phrases: ["text", ...].
                    var flat = new StringBuilder();
                    foreach (var item in root.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String)
                        {
                            flat.Append(item.GetString());
                        }
                    }

                    return flat.ToString().Trim();
                }

                var segments = root[0];
                if (segments.ValueKind != JsonValueKind.Array)
                {
                    return string.Empty;
                }

                var builder = new StringBuilder();
                var simple = true;
                foreach (var segment in segments.EnumerateArray())
                {
                    if (segment.ValueKind == JsonValueKind.Array)
                    {
                        simple = false;
                        if (segment.GetArrayLength() > 0 && segment[0].ValueKind == JsonValueKind.String)
                        {
                            builder.Append(segment[0].GetString());
                        }
                    }
                }

                if (simple)
                {
                    // Some endpoints answer with a flat array of translated phrases: ["text", ...].
                    foreach (var segment in segments.EnumerateArray())
                    {
                        if (segment.ValueKind == JsonValueKind.String)
                        {
                            builder.Append(segment.GetString());
                        }
                    }
                }

                return builder.ToString().Trim();
            }
            catch (JsonException)
            {
                return string.Empty;
            }
        }

        public void Dispose()
        {
            if (_ownsHttp)
            {
                _http.Dispose();
            }
        }
    }
}

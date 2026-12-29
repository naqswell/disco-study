using System;
using System.Collections.Generic;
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

    /// <summary>Keyless bilingual dictionary lookup (part of speech + target-language translations).</summary>
    public interface IDictionaryLookup
    {
        /// <summary>
        /// Looks up <paramref name="word"/> in a free dictionary for the language pair. Returns an
        /// empty list when the dictionary has no entry; network/service failures throw.
        /// </summary>
        Task<IReadOnlyList<WordNetSense>> LookupAsync(string word, string sourceLanguage, string targetLanguage, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Keyless web translator and free dictionary used when the LLM is not configured (or for a
    /// quick translation of a line/sentence). Uses the public Google Translate web endpoint with
    /// the dictionary extension client id (client=dict-chrome-ex; the older client=gtx is
    /// rate-limited with 429 from .NET's HttpClient) and parses its nested JSON translation
    /// response: [[["translated","source",...],...],...]. With dt=bd the same endpoint returns
    /// part-of-speech groups with target-language equivalents, which serve as a free bilingual
    /// dictionary. No API key, free, rate-limited by the service; a failure is reported as an
    /// exception so the card can show it.
    /// </summary>
    public sealed class FreeWebTranslator : ITranslator, IDictionaryLookup, IDisposable
    {
        private const int MaxDictionaryCacheEntries = 256;

        private readonly HttpClient _http;
        private readonly bool _ownsHttp;
        private readonly string _endpoint;
        private readonly Dictionary<string, IReadOnlyList<WordNetSense>> _dictionaryCache = new Dictionary<string, IReadOnlyList<WordNetSense>>(StringComparer.Ordinal);
        private readonly object _dictionaryCacheGate = new object();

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

        public static string LanguageCode(string? language) => LanguageCodes.Code(language);

        public async Task<string> TranslateAsync(string text, string sourceLanguage, string targetLanguage, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            var source = LanguageCode(sourceLanguage);
            var target = LanguageCode(targetLanguage);
            if (source == target)
            {
                return text; // same language: nothing to do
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
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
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

        /// <summary>
        /// Free bilingual dictionary lookup: asks the same keyless web endpoint for dictionary
        /// entries (dt=bd). Returns one sense per part of speech with the target-language words in
        /// <see cref="WordNetSense.Translations"/> (and an empty Gloss). An empty list means the
        /// service has no dictionary entry for the word.
        /// </summary>
        public async Task<IReadOnlyList<WordNetSense>> LookupAsync(string word, string sourceLanguage, string targetLanguage, CancellationToken cancellationToken = default)
        {
            // Keep the raw spelling/case for the query (German nouns, Turkish İ, names); the
            // local pack/WordNet lookup already handled lower-cased matching.
            var query = (word ?? string.Empty).Trim();
            if (query.Length == 0 || WordForms.Normalize(query).Length == 0)
            {
                return Array.Empty<WordNetSense>();
            }

            var source = LanguageCode(sourceLanguage);
            var target = LanguageCode(targetLanguage);
            if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
            {
                return Array.Empty<WordNetSense>();
            }

            var cacheKey = source + "|" + target + "|" + query;
            lock (_dictionaryCacheGate)
            {
                if (_dictionaryCache.TryGetValue(cacheKey, out var cached))
                {
                    return cached;
                }
            }

            var url = _endpoint + "?client=dict-chrome-ex&sl=" + Uri.EscapeDataString(source) + "&tl=" + Uri.EscapeDataString(target) +
                      "&dt=t&dt=bd&q=" + Uri.EscapeDataString(query);

            string body;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    throw new LlmException($"Dictionary returned HTTP {(int)response.StatusCode}.");
                }

                body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (TaskCanceledException e)
            {
                throw new LlmException("Dictionary request timed out.", e);
            }
            catch (HttpRequestException e)
            {
                throw new LlmException("Dictionary request failed: " + e.Message, e);
            }

            var senses = ParseDictionary(body);
            lock (_dictionaryCacheGate)
            {
                if (_dictionaryCache.Count >= MaxDictionaryCacheEntries)
                {
                    _dictionaryCache.Clear();
                }

                // Cache empty results too, so re-tapping a locally-unknown word does not hammer
                // the rate-limited keyless endpoint.
                _dictionaryCache[cacheKey] = senses;
            }

            return senses;
        }

        /// <summary>
        /// Extracts dictionary senses from the web endpoint's JSON response:
        /// [[translation segments], [[pos, [words...], ...], ...], "en", ...].
        /// </summary>
        public static IReadOnlyList<WordNetSense> ParseDictionary(string responseBody)
        {
            try
            {
                using var document = JsonDocument.Parse(responseBody);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() < 2)
                {
                    return Array.Empty<WordNetSense>();
                }

                var groups = root[1];
                if (groups.ValueKind != JsonValueKind.Array)
                {
                    return Array.Empty<WordNetSense>();
                }

                var result = new List<WordNetSense>();
                foreach (var group in groups.EnumerateArray())
                {
                    if (group.ValueKind != JsonValueKind.Array || group.GetArrayLength() < 2)
                    {
                        continue;
                    }

                    var pos = group[0].ValueKind == JsonValueKind.String
                        ? PartsOfSpeech.Normalize(group[0].GetString())
                        : "word";
                    var wordsElement = group[1];
                    if (wordsElement.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    var words = new List<string>();
                    foreach (var item in wordsElement.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.String)
                        {
                            continue;
                        }

                        var value = (item.GetString() ?? string.Empty).Trim();
                        if (value.Length > 0 && !words.Contains(value))
                        {
                            words.Add(value);
                        }

                        if (words.Count >= 8)
                        {
                            break;
                        }
                    }

                    if (words.Count > 0)
                    {
                        result.Add(new WordNetSense(pos, string.Empty, Array.Empty<string>(), words));
                    }
                }

                return result;
            }
            catch (JsonException)
            {
                return Array.Empty<WordNetSense>();
            }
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

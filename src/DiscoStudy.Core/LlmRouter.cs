using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace DiscoStudy.Core
{
    /// <summary>
    /// Explainer that follows the live <see cref="LlmSettings.ResolvedProvider"/>: Apple
    /// Intelligence (when available) or the OpenAI-compatible client. The in-game settings UI
    /// can switch provider, model, endpoint and API key while the game is running, so both
    /// clients are created once and routing happens per request.
    /// </summary>
    public sealed class LlmRouter : IExplainer, IDisposable
    {
        private readonly LlmSettings _settings;
        private readonly IExplainer? _apple;
        private readonly IExplainer? _openAi;

        public LlmRouter(LlmSettings settings, IExplainer? apple, IExplainer? openAi)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _apple = apple;
            _openAi = openAi;
        }

        public Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default)
        {
            return Active().ExplainAsync(speaker, line, word, replyOption, cancellationToken);
        }

        public Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default)
        {
            return Active().ExplainSentenceAsync(speaker, sentence, context, replyOption, cancellationToken);
        }

        public Task<ParagraphExplanation> ExplainParagraphAsync(IReadOnlyList<ParagraphSentence> sentences, CancellationToken cancellationToken = default)
        {
            return Active().ExplainParagraphAsync(sentences, cancellationToken);
        }

        public Task<RepliesGroupExplanation> ExplainRepliesGroupAsync(IReadOnlyList<string> options, CancellationToken cancellationToken = default)
        {
            return Active().ExplainRepliesGroupAsync(options, cancellationToken);
        }

        private IExplainer Active()
        {
            switch (_settings.ResolvedProvider)
            {
                case ResolvedLlmProvider.AppleIntelligence when _apple != null:
                    return _apple;
                case ResolvedLlmProvider.OpenAiCompatible when _openAi != null:
                    return _openAi;
                default:
                    throw new LlmException(
                        "The LLM is not configured: enable Apple Intelligence or set Llm.BaseUrl, Llm.ApiKey and Llm.Model in the settings.");
            }
        }

        public void Dispose()
        {
            (_apple as IDisposable)?.Dispose();
            (_openAi as IDisposable)?.Dispose();
        }
    }
}

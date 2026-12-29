using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DiscoStudy.Core
{
    /// <summary>Result of probing the macOS Foundation Models (Apple Intelligence) helper.</summary>
    public sealed class AppleIntelligenceProbe
    {
        public AppleIntelligenceProbe(bool available, string reason = "", string model = "apple-intelligence")
        {
            Available = available;
            Reason = reason ?? string.Empty;
            Model = string.IsNullOrWhiteSpace(model) ? "apple-intelligence" : model.Trim();
        }

        public bool Available { get; }

        /// <summary>Empty when available; otherwise a short reason (deviceNotEligible, appleIntelligenceNotEnabled, modelNotReady, helper failure...).</summary>
        public string Reason { get; }

        public string Model { get; }

        public static AppleIntelligenceProbe Unavailable(string reason) => new AppleIntelligenceProbe(false, reason);
    }

    /// <summary>Seam over the Apple Intelligence helper process (real runner in the plugin, fake in tests).</summary>
    public interface IAppleIntelligenceRunner
    {
        Task<AppleIntelligenceProbe> ProbeAsync(CancellationToken cancellationToken = default);

        Task<string> CompleteAsync(string kind, string systemPrompt, string userPrompt, int maxTokens, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Runs the small Swift helper beside the plugin DLL (tools/apple-intelligence/DiscoStudyAppleAI.swift,
    /// compiled with scripts/build-apple-ai.sh). One process per request keeps Swift/FoundationModels
    /// out of the .NET IL2CPP process, and an old macOS or missing helper simply probes as unavailable.
    /// </summary>
    public sealed class ProcessAppleIntelligenceRunner : IAppleIntelligenceRunner
    {
        private readonly string _helperPath;
        private readonly TimeSpan _requestTimeout;
        private readonly TimeSpan _probeTimeout;

        public ProcessAppleIntelligenceRunner(string helperPath, int timeoutSeconds = 40)
        {
            if (string.IsNullOrWhiteSpace(helperPath))
            {
                throw new ArgumentException("A helper path is required.", nameof(helperPath));
            }

            _helperPath = helperPath;
            _requestTimeout = TimeSpan.FromSeconds(Math.Max(5, timeoutSeconds));
            _probeTimeout = TimeSpan.FromSeconds(8);
        }

        public string HelperPath => _helperPath;

        public async Task<AppleIntelligenceProbe> ProbeAsync(CancellationToken cancellationToken = default)
        {
            if (!File.Exists(_helperPath))
            {
                return AppleIntelligenceProbe.Unavailable("helper not found at " + _helperPath);
            }

            try
            {
                var output = await RunAsync("--probe", null, _probeTimeout, cancellationToken).ConfigureAwait(false);
                return ParseProbe(output);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                return AppleIntelligenceProbe.Unavailable(e.Message);
            }
        }

        public async Task<string> CompleteAsync(string kind, string systemPrompt, string userPrompt, int maxTokens, CancellationToken cancellationToken = default)
        {
            if (!File.Exists(_helperPath))
            {
                throw new LlmException("Apple Intelligence helper not found at " + _helperPath + ".");
            }

            var request = JsonSerializer.Serialize(new
            {
                kind = string.IsNullOrWhiteSpace(kind) ? "word" : kind,
                system = systemPrompt ?? string.Empty,
                user = userPrompt ?? string.Empty,
                maxTokens = maxTokens,
                temperature = 0.2,
            });

            string output;
            try
            {
                output = await RunAsync(string.Empty, request, _requestTimeout, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (LlmException e)
            {
                throw new LlmException(
                    e.Message.StartsWith("Apple Intelligence", StringComparison.Ordinal) ? e.Message : "Apple Intelligence: " + e.Message,
                    e);
            }
            catch (Exception e)
            {
                throw new LlmException("Apple Intelligence request failed: " + e.Message, e);
            }

            try
            {
                using var document = JsonDocument.Parse(output);
                var root = document.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                    {
                        return text.GetString() ?? string.Empty;
                    }

                    if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String)
                    {
                        throw new LlmException("Apple Intelligence: " + (error.GetString() ?? "request failed"));
                    }
                }
            }
            catch (JsonException e)
            {
                throw new LlmException("Apple Intelligence returned an invalid response: " + Clip(output, 160), e);
            }

            throw new LlmException("Apple Intelligence returned an invalid response: " + Clip(output, 160));
        }

        private async Task<string> RunAsync(string argument, string? stdin, TimeSpan timeout, CancellationToken cancellationToken)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = _helperPath,
                Arguments = argument,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };

            using var process = new Process { StartInfo = startInfo };
            try
            {
                if (!process.Start())
                {
                    throw new LlmException("could not start Apple Intelligence helper");
                }
            }
            catch (Exception e) when (!(e is LlmException))
            {
                throw new LlmException("could not start Apple Intelligence helper: " + e.Message, e);
            }

            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            try
            {
                if (stdin != null)
                {
                    await process.StandardInput.WriteAsync(stdin).ConfigureAwait(false);
                    await process.StandardInput.FlushAsync().ConfigureAwait(false);
                }

                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // The helper may have exited before reading stdin (e.g. old macOS or a missing framework).
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);
            using var registration = timeoutCts.Token.Register(() =>
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill();
                    }
                }
                catch
                {
                    // Best effort: WaitForExit below still observes the exit.
                }
            });

            await Task.Run(() => process.WaitForExit(), CancellationToken.None).ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);

            if (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            if (timeoutCts.IsCancellationRequested)
            {
                throw new LlmException("Apple Intelligence helper timed out.");
            }

            if (process.ExitCode != 0)
            {
                var message = TryReadError(stdout);
                if (string.IsNullOrWhiteSpace(message))
                {
                    var errorText = (stderr ?? string.Empty).Trim();
                    message = errorText.Length > 0 ? errorText : "helper exited with code " + process.ExitCode;
                }

                throw new LlmException(Clip(message, 300));
            }

            return (stdout ?? string.Empty).Trim();
        }

        private static AppleIntelligenceProbe ParseProbe(string output)
        {
            try
            {
                using var document = JsonDocument.Parse(output);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return AppleIntelligenceProbe.Unavailable("invalid probe response");
                }

                var available = root.TryGetProperty("available", out var value) && value.ValueKind == JsonValueKind.True;
                var reason = ReadString(root, "reason");
                var model = ReadString(root, "model");
                return new AppleIntelligenceProbe(available, reason, model);
            }
            catch (JsonException)
            {
                return AppleIntelligenceProbe.Unavailable("invalid probe response: " + Clip(output, 120));
            }
        }

        private static string? TryReadError(string? stdout)
        {
            var text = (stdout ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                return null;
            }

            try
            {
                using var document = JsonDocument.Parse(text);
                var root = document.RootElement;
                if (root.ValueKind == JsonValueKind.Object &&
                    root.TryGetProperty("error", out var error) &&
                    error.ValueKind == JsonValueKind.String)
                {
                    return error.GetString();
                }
            }
            catch (JsonException)
            {
                // Not a helper JSON error; fall back to raw text.
            }

            return text;
        }

        private static string ReadString(JsonElement root, string name)
        {
            return root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : string.Empty;
        }

        private static string Clip(string? value, int max)
        {
            var text = (value ?? string.Empty).Trim();
            return text.Length <= max ? text : text.Substring(0, max) + "…";
        }
    }

    /// <summary>Apple Intelligence (Foundation Models) implementation of <see cref="IExplainer"/> using the StudyPrompts schema.</summary>
    public sealed class AppleIntelligenceClient : IExplainer
    {
        private readonly LlmSettings _settings;
        private readonly IAppleIntelligenceRunner _runner;

        public AppleIntelligenceClient(LlmSettings settings, IAppleIntelligenceRunner runner)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        }

        public async Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default)
        {
            var content = await _runner.CompleteAsync(
                "word",
                StudyPrompts.System(_settings.TargetLanguage, _settings.LearnerLevel, _settings.LearnLanguage),
                StudyPrompts.User(_settings.TargetLanguage, _settings.LearnerLevel, speaker, line, word, replyOption, _settings.LearnLanguage),
                400,
                cancellationToken).ConfigureAwait(false);
            var explanation = LlmExplanation.FromModelContent(content);
            if (explanation.IsEmpty)
            {
                throw new LlmException("Apple Intelligence returned an empty answer.");
            }

            return explanation;
        }

        public async Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default)
        {
            var content = await _runner.CompleteAsync(
                "sentence",
                StudyPrompts.SystemSentence(_settings.TargetLanguage, _settings.LearnerLevel, _settings.LearnLanguage),
                StudyPrompts.UserSentence(_settings.TargetLanguage, _settings.LearnerLevel, speaker, sentence, context, replyOption, _settings.LearnLanguage),
                560,
                cancellationToken).ConfigureAwait(false);
            var explanation = SentenceExplanation.FromModelContent(content, sentence);
            if (explanation.IsEmpty)
            {
                throw new LlmException("Apple Intelligence returned an empty answer.");
            }

            return explanation;
        }

        public async Task<ParagraphExplanation> ExplainParagraphAsync(IReadOnlyList<ParagraphSentence> sentences, CancellationToken cancellationToken = default)
        {
            var content = await _runner.CompleteAsync(
                "paragraph",
                StudyPrompts.SystemParagraph(_settings.TargetLanguage, _settings.LearnerLevel, _settings.LearnLanguage),
                StudyPrompts.UserParagraph(_settings.TargetLanguage, _settings.LearnerLevel, _settings.LearnLanguage, sentences),
                520,
                cancellationToken).ConfigureAwait(false);
            var explanation = ParagraphExplanation.FromModelContent(content, sentences);
            if (explanation.IsEmpty)
            {
                throw new LlmException("Apple Intelligence returned an empty answer.");
            }

            return explanation;
        }

        public async Task<RepliesGroupExplanation> ExplainRepliesGroupAsync(IReadOnlyList<string> options, CancellationToken cancellationToken = default)
        {
            var content = await _runner.CompleteAsync(
                "replies",
                StudyPrompts.SystemReplies(_settings.TargetLanguage, _settings.LearnerLevel, _settings.LearnLanguage),
                StudyPrompts.UserReplies(_settings.TargetLanguage, _settings.LearnerLevel, _settings.LearnLanguage, options),
                400,
                cancellationToken).ConfigureAwait(false);
            var explanation = RepliesGroupExplanation.FromModelContent(content, options != null ? options.Count : 0);
            if (explanation.IsEmpty)
            {
                throw new LlmException("Apple Intelligence returned an empty answer.");
            }

            return explanation;
        }
    }
}

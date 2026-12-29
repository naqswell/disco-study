using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DiscoStudy.Core
{
    public sealed class AnkiConnectException : Exception
    {
        public AnkiConnectException(string message, Exception? inner = null)
            : base(message, inner)
        {
        }
    }

    public enum AnkiConnectOutcome
    {
        /// <summary>A new note was added to the Anki deck.</summary>
        Added,

        /// <summary>AnkiConnect refused the note as a duplicate: it is already in the collection.</summary>
        AlreadyInAnki,

        /// <summary>An existing note's fields were updated (later reveals after the first push).</summary>
        Updated,
    }

    public sealed class AnkiConnectResult
    {
        public AnkiConnectResult(AnkiConnectOutcome outcome, long? noteId, string note)
        {
            Outcome = outcome;
            NoteId = noteId;
            Note = note ?? string.Empty;
        }

        public AnkiConnectOutcome Outcome { get; }

        public long? NoteId { get; }

        public string Note { get; }
    }

    /// <summary>
    /// Optional push to a running Anki desktop app through the AnkiConnect add-on
    /// (http://127.0.0.1:8765 by default). Only used when [Anki] ConnectUrl is set; the portable
    /// disco-study.apkg export stays the default workflow. Creates the deck and both cloze note
    /// types on first use (same fields, template and CSS as tools/anki/export_anki.py), then adds
    /// one note per saved card. A duplicate note is reported as AlreadyInAnki, not as an error.
    /// </summary>
    public sealed class AnkiConnectClient : IDisposable
    {
        public const string DeckName = AnkiExporter.DeckName;
        public const string TextField = "Text";
        public const string BackField = "Back Extra";
        public const string CardFront = "{{cloze:Text}}";
        public const string CardBack = "{{cloze:Text}}\n<div id=\"answer\">{{Back Extra}}</div>";

        /// <summary>Same card styling as tools/anki/export_anki.py STYLE (keep the two in sync).</summary>
        public const string StyleCss =
            ".card { font-family: -apple-system, \"Helvetica Neue\", Arial, sans-serif; font-size: 20px;\n" +
            "        text-align: left; color: #1c1c1e; background-color: #fbfaf7; }\n" +
            ".speaker { font-size: 12px; font-weight: bold; letter-spacing: 0.08em; text-transform: uppercase;\n" +
            "           color: #9a6b1f; margin-bottom: 10px; }\n" +
            ".line { font-family: Georgia, \"Times New Roman\", serif; font-size: 22px; line-height: 1.5; }\n" +
            ".cloze { font-weight: bold; color: #c2410c; }\n" +
            "#answer { border-top: 1px solid #d9d4c7; margin-top: 16px; padding-top: 12px; }\n" +
            ".label { font-size: 11px; font-weight: bold; letter-spacing: 0.08em; text-transform: uppercase;\n" +
            "         color: #7c818c; margin-top: 12px; margin-bottom: 2px; }\n" +
            ".meaning { font-size: 19px; }\n" +
            ".rephrase, .translation, .gist, .chunk, .notice, .grammar, .tone { font-size: 18px; }\n" +
            ".muted { color: #8a8f98; font-style: italic; }\n";

        private readonly string _url;
        private readonly HttpClient _http;
        private readonly bool _ownsHttp;
        private readonly SemaphoreSlim _readyGate = new SemaphoreSlim(1, 1);
        private readonly object _readyState = new object();
        private readonly HashSet<string> _modelsEnsured = new HashSet<string>(StringComparer.Ordinal);
        private bool _deckEnsured;

        public AnkiConnectClient(string url, HttpClient? httpClient = null, int timeoutSeconds = 8)
        {
            _url = (url ?? string.Empty).Trim();
            if (httpClient == null)
            {
                _http = new HttpClient { Timeout = TimeSpan.FromSeconds(Math.Max(2, timeoutSeconds)) };
                _ownsHttp = true;
            }
            else
            {
                _http = httpClient;
                _ownsHttp = false;
            }
        }

        public string Url => _url;

        public bool IsConfigured => _url.Length > 0;

        public Task<AnkiConnectResult> AddWordAsync(SavedWord word, CancellationToken cancellationToken = default)
        {
            if (word == null)
            {
                throw new ArgumentNullException(nameof(word));
            }

            var notes = AnkiExporter.BuildNotes(new[] { word });
            if (notes.Count == 0)
            {
                throw new AnkiConnectException("Nothing to send: the saved word or its line is empty.");
            }

            return AddNoteAsync(notes[0], cancellationToken);
        }

        public Task<AnkiConnectResult> AddSentenceAsync(SavedSentence sentence, CancellationToken cancellationToken = default)
        {
            if (sentence == null)
            {
                throw new ArgumentNullException(nameof(sentence));
            }

            var notes = AnkiExporter.BuildSentenceNotes(new[] { sentence });
            if (notes.Count == 0)
            {
                throw new AnkiConnectException("Nothing to send: the saved sentence is empty.");
            }

            return AddNoteAsync(notes[0], cancellationToken);
        }

        public async Task<AnkiConnectResult> AddNoteAsync(AnkiNote note, CancellationToken cancellationToken = default)
        {
            if (note == null)
            {
                throw new ArgumentNullException(nameof(note));
            }

            if (!IsConfigured)
            {
                throw new AnkiConnectException("AnkiConnect URL is not configured.");
            }

            await EnsureReadyAsync(note.Model, cancellationToken).ConfigureAwait(false);
            var fields = BuildFields(note);
            var tags = (note.Tags ?? string.Empty).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var request = new
            {
                action = "addNote",
                version = 6,
                @params = new
                {
                    note = new
                    {
                        deckName = DeckName,
                        modelName = note.Model,
                        fields,
                        tags,
                        options = new { allowDuplicate = false, duplicateScope = "deck" },
                    },
                },
            };

            try
            {
                var result = await InvokeAsync(request, cancellationToken).ConfigureAwait(false);
                long? noteId = result.ValueKind == JsonValueKind.Number && result.TryGetInt64(out var id) ? id : (long?)null;
                return new AnkiConnectResult(AnkiConnectOutcome.Added, noteId, "Added to Anki ✓");
            }
            catch (AnkiConnectException e) when (e.Message.IndexOf("duplicate", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return new AnkiConnectResult(AnkiConnectOutcome.AlreadyInAnki, null, "Already in Anki");
            }
        }

        /// <summary>Rewrites the fields of an already-pushed word note (e.g. after a later reveal added answers).</summary>
        public Task<AnkiConnectResult> UpdateWordAsync(SavedWord word, long noteId, CancellationToken cancellationToken = default)
        {
            if (word == null)
            {
                throw new ArgumentNullException(nameof(word));
            }

            var notes = AnkiExporter.BuildNotes(new[] { word });
            if (notes.Count == 0)
            {
                throw new AnkiConnectException("Nothing to send: the saved word or its line is empty.");
            }

            return UpdateNoteAsync(notes[0], noteId, cancellationToken);
        }

        /// <summary>Rewrites the fields of an already-pushed sentence note (e.g. after its translation was revealed).</summary>
        public Task<AnkiConnectResult> UpdateSentenceAsync(SavedSentence sentence, long noteId, CancellationToken cancellationToken = default)
        {
            if (sentence == null)
            {
                throw new ArgumentNullException(nameof(sentence));
            }

            var notes = AnkiExporter.BuildSentenceNotes(new[] { sentence });
            if (notes.Count == 0)
            {
                throw new AnkiConnectException("Nothing to send: the saved sentence is empty.");
            }

            return UpdateNoteAsync(notes[0], noteId, cancellationToken);
        }

        public async Task<AnkiConnectResult> UpdateNoteAsync(AnkiNote note, long noteId, CancellationToken cancellationToken = default)
        {
            if (note == null)
            {
                throw new ArgumentNullException(nameof(note));
            }

            if (!IsConfigured)
            {
                throw new AnkiConnectException("AnkiConnect URL is not configured.");
            }

            if (noteId <= 0)
            {
                throw new AnkiConnectException("Invalid Anki note id.");
            }

            var request = new
            {
                action = "updateNoteFields",
                version = 6,
                @params = new
                {
                    note = new
                    {
                        id = noteId,
                        fields = BuildFields(note),
                    },
                },
            };
            await InvokeAsync(request, cancellationToken).ConfigureAwait(false);
            return new AnkiConnectResult(AnkiConnectOutcome.Updated, noteId, "Updated in Anki ✓");
        }

        private static Dictionary<string, string> BuildFields(AnkiNote note)
        {
            return new Dictionary<string, string>
            {
                [TextField] = note.Front,
                [BackField] = note.Back,
            };
        }

        /// <summary>
        /// Ensures the deck and the note type exist before adding a note. Serialised so two rapid
        /// saves cannot both create the same model; successful checks are remembered for the
        /// lifetime of the client, so later notes only need the addNote call.
        /// </summary>
        private async Task EnsureReadyAsync(string modelName, CancellationToken cancellationToken)
        {
            if (IsReady(modelName))
            {
                return;
            }

            await _readyGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (IsReady(modelName))
                {
                    return;
                }

                bool deckEnsured;
                lock (_readyState)
                {
                    deckEnsured = _deckEnsured;
                }

                if (!deckEnsured)
                {
                    await InvokeAsync(
                        new { action = "createDeck", version = 6, @params = new { deck = DeckName } },
                        cancellationToken).ConfigureAwait(false);
                    lock (_readyState)
                    {
                        _deckEnsured = true;
                    }
                }

                bool modelEnsured;
                lock (_readyState)
                {
                    modelEnsured = _modelsEnsured.Contains(modelName);
                }

                if (!modelEnsured)
                {
                    var names = await InvokeAsync(
                        new { action = "modelNames", version = 6, @params = new { } },
                        cancellationToken).ConfigureAwait(false);
                    var exists = false;
                    if (names.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in names.EnumerateArray())
                        {
                            if (item.ValueKind == JsonValueKind.String && string.Equals(item.GetString(), modelName, StringComparison.Ordinal))
                            {
                                exists = true;
                                break;
                            }
                        }
                    }

                    if (!exists)
                    {
                        try
                        {
                            await InvokeAsync(
                                new
                                {
                                    action = "createModel",
                                    version = 6,
                                    @params = new
                                    {
                                        modelName,
                                        inOrderFields = new[] { TextField, BackField },
                                        css = StyleCss,
                                        isCloze = true,
                                        cardTemplates = new[]
                                        {
                                            new { Name = "Cloze", Front = CardFront, Back = CardBack },
                                        },
                                    },
                                },
                                cancellationToken).ConfigureAwait(false);
                        }
                        catch (AnkiConnectException e) when (e.Message.IndexOf("already exists", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            // Another AnkiConnect client created it between modelNames and createModel.
                        }
                    }

                    lock (_readyState)
                    {
                        _modelsEnsured.Add(modelName);
                    }
                }
            }
            finally
            {
                _readyGate.Release();
            }
        }

        private bool IsReady(string modelName)
        {
            lock (_readyState)
            {
                return _deckEnsured && _modelsEnsured.Contains(modelName);
            }
        }

        private async Task<JsonElement> InvokeAsync(object request, CancellationToken cancellationToken)
        {
            if (!IsConfigured)
            {
                throw new AnkiConnectException("AnkiConnect URL is not configured.");
            }

            string body;
            try
            {
                using var content = new StringContent(JsonSerializer.Serialize(request), Encoding.UTF8, "application/json");
                using var response = await _http.PostAsync(_url, content, cancellationToken).ConfigureAwait(false);
                body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    throw new AnkiConnectException($"AnkiConnect returned HTTP {(int)response.StatusCode}: {Clip(body, 160)}");
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (TaskCanceledException e)
            {
                throw new AnkiConnectException("AnkiConnect request timed out.", e);
            }
            catch (HttpRequestException e)
            {
                throw new AnkiConnectException("AnkiConnect request failed: " + e.Message, e);
            }

            try
            {
                using var document = JsonDocument.Parse(body);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    throw new AnkiConnectException("AnkiConnect returned an invalid response: " + Clip(body, 160));
                }

                if (root.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null)
                {
                    var message = error.ValueKind == JsonValueKind.String ? error.GetString() ?? "request failed" : error.ToString();
                    if (message.Length > 0)
                    {
                        throw new AnkiConnectException(message);
                    }
                }

                return root.TryGetProperty("result", out var result) ? result.Clone() : default;
            }
            catch (JsonException e)
            {
                throw new AnkiConnectException("AnkiConnect returned an invalid response: " + Clip(body, 160), e);
            }
        }

        public void Dispose()
        {
            if (_ownsHttp)
            {
                _http.Dispose();
            }

            _readyGate.Dispose();
        }

        private static string Clip(string? value, int max)
        {
            var text = (value ?? string.Empty).Trim();
            return text.Length <= max ? text : text.Substring(0, max) + "…";
        }
    }
}

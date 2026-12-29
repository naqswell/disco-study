using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DiscoStudy.Core;
using Xunit;

namespace DiscoStudy.Core.Tests
{
    public class AnkiConnectClientTests
    {
        private sealed class AnkiHandler : HttpMessageHandler
        {
            private readonly Func<JsonElement, HttpResponseMessage> _respond;

            public AnkiHandler(Func<JsonElement, HttpResponseMessage> respond) => _respond = respond;

            public List<JsonElement> Requests { get; } = new List<JsonElement>();

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var body = request.Content != null ? await request.Content.ReadAsStringAsync().ConfigureAwait(false) : string.Empty;
                using var document = JsonDocument.Parse(body);
                var root = document.RootElement.Clone();
                Requests.Add(root);
                return _respond(root);
            }
        }

        private static HttpResponseMessage Ok(string resultJson) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":" + resultJson + ",\"error\":null}", Encoding.UTF8, "application/json"),
            };

        private static HttpResponseMessage Error(string message) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":null,\"error\":" + JsonSerializer.Serialize(message) + "}", Encoding.UTF8, "application/json"),
            };

        private static SavedWord Word() => new SavedWord
        {
            Id = 1,
            Word = "squalor",
            Lemma = "squalor",
            Line = "The squalor here is unusual.",
            Speaker = "Kim Kitsuragi",
            EntryKey = "12:34",
            Gloss = "(noun) a state of extreme poverty",
            Rephrase = "This place is very poor.",
            Translation = "Здесь царит нищета.",
            Language = "Russian",
            Status = WordStore.StatusSaved,
        };

        private static SavedSentence Sentence() => new SavedSentence
        {
            Id = 1,
            Sentence = "The squalor here is unusual.",
            Speaker = "Kim Kitsuragi",
            Line = "The squalor here is unusual.",
            EntryKey = "12:34",
            KeyChunk = "squalor here",
            Gist = "This place is very poor.",
            Chunks = new List<SavedChunk> { new SavedChunk { Text = "squalor here", Plain = "this place is very poor" } },
            Language = "Russian",
            Status = WordStore.StatusSaved,
        };

        [Fact]
        public async Task Adding_a_word_creates_the_deck_and_model_then_adds_the_note()
        {
            var handler = new AnkiHandler(request =>
            {
                switch (request.GetProperty("action").GetString())
                {
                    case "createDeck": return Ok("1");
                    case "modelNames": return Ok("[\"Basic\"]");
                    case "createModel": return Ok("{\"id\":1}");
                    case "addNote": return Ok("1234567890");
                    default: return Error("unexpected action");
                }
            });
            using var client = new AnkiConnectClient("http://127.0.0.1:8765", new HttpClient(handler));

            var result = await client.AddWordAsync(Word());

            Assert.Equal(AnkiConnectOutcome.Added, result.Outcome);
            Assert.Equal(1234567890L, result.NoteId);
            Assert.Equal(
                new[] { "createDeck", "modelNames", "createModel", "addNote" },
                handler.Requests.Select(r => r.GetProperty("action").GetString()).ToArray());

            var model = handler.Requests[2].GetProperty("params");
            Assert.Equal("DiscoStudy Sentence Cloze", model.GetProperty("modelName").GetString());
            Assert.True(model.GetProperty("isCloze").GetBoolean());
            Assert.Equal(
                new[] { "Text", "Back Extra" },
                model.GetProperty("inOrderFields").EnumerateArray().Select(x => x.GetString()).ToArray());
            Assert.Equal("{{cloze:Text}}", model.GetProperty("cardTemplates")[0].GetProperty("Front").GetString());
            Assert.Contains("{{Back Extra}}", model.GetProperty("cardTemplates")[0].GetProperty("Back").GetString());
            Assert.Contains(".card", model.GetProperty("css").GetString());

            var note = handler.Requests[3].GetProperty("params").GetProperty("note");
            Assert.Equal("Disco Study", note.GetProperty("deckName").GetString());
            Assert.Equal("DiscoStudy Sentence Cloze", note.GetProperty("modelName").GetString());
            var fields = note.GetProperty("fields");
            Assert.Contains("Kim Kitsuragi", fields.GetProperty("Text").GetString());
            Assert.Contains("{{c1::squalor}}", fields.GetProperty("Text").GetString());
            Assert.Contains("Simpler version", fields.GetProperty("Back Extra").GetString());
            Assert.Contains("Здесь царит нищета.", fields.GetProperty("Back Extra").GetString());
            Assert.Equal(
                new[] { "disco-study", "lang::russian" },
                note.GetProperty("tags").EnumerateArray().Select(x => x.GetString()).ToArray());
            Assert.False(note.GetProperty("options").GetProperty("allowDuplicate").GetBoolean());
        }

        [Fact]
        public async Task Existing_models_are_not_created_again_and_sentence_notes_use_the_sentence_model()
        {
            var handler = new AnkiHandler(request =>
            {
                switch (request.GetProperty("action").GetString())
                {
                    case "createDeck": return Ok("1");
                    case "modelNames": return Ok("[\"DiscoStudy Sentence\",\"DiscoStudy Sentence Cloze\"]");
                    case "addNote": return Ok("42");
                    default: return Error("unexpected action " + request.GetProperty("action").GetString());
                }
            });
            using var client = new AnkiConnectClient("http://127.0.0.1:8765", new HttpClient(handler));

            var result = await client.AddSentenceAsync(Sentence());

            Assert.Equal(AnkiConnectOutcome.Added, result.Outcome);
            Assert.Equal(new[] { "createDeck", "modelNames", "addNote" }, handler.Requests.Select(r => r.GetProperty("action").GetString()).ToArray());
            var note = handler.Requests[2].GetProperty("params").GetProperty("note");
            Assert.Equal("DiscoStudy Sentence", note.GetProperty("modelName").GetString());
            Assert.Contains("{{c1::squalor here}}", note.GetProperty("fields").GetProperty("Text").GetString());
            Assert.Contains("Breakdown", note.GetProperty("fields").GetProperty("Back Extra").GetString());
        }

        [Fact]
        public async Task A_duplicate_note_is_reported_as_already_in_anki_not_as_a_failure()
        {
            var handler = new AnkiHandler(request =>
            {
                switch (request.GetProperty("action").GetString())
                {
                    case "createDeck": return Ok("1");
                    case "modelNames": return Ok("[\"DiscoStudy Sentence Cloze\",\"DiscoStudy Sentence\"]");
                    case "addNote": return Error("cannot create note because it is a duplicate");
                    default: return Error("unexpected action");
                }
            });
            using var client = new AnkiConnectClient("http://127.0.0.1:8765", new HttpClient(handler));

            var result = await client.AddWordAsync(Word());

            Assert.Equal(AnkiConnectOutcome.AlreadyInAnki, result.Outcome);
            Assert.Null(result.NoteId);
        }

        [Fact]
        public async Task An_anki_connect_error_is_thrown_as_AnkiConnectException()
        {
            var handler = new AnkiHandler(_ => Error("AnkiConnect not running"));
            using var client = new AnkiConnectClient("http://127.0.0.1:8765", new HttpClient(handler));

            var error = await Assert.ThrowsAsync<AnkiConnectException>(() => client.AddWordAsync(Word()));
            Assert.Contains("AnkiConnect not running", error.Message);
        }

        [Fact]
        public async Task A_connection_failure_is_wrapped_in_AnkiConnectException()
        {
            var handler = new AnkiHandler(_ => throw new HttpRequestException("connection refused"));
            using var client = new AnkiConnectClient("http://127.0.0.1:8765", new HttpClient(handler));

            var error = await Assert.ThrowsAsync<AnkiConnectException>(() => client.AddWordAsync(Word()));
            Assert.Contains("connection refused", error.Message);
        }

        [Fact]
        public async Task An_unconfigured_client_refuses_to_send_without_a_request()
        {
            var handler = new AnkiHandler(_ => throw new InvalidOperationException("must not be called"));
            using var client = new AnkiConnectClient("  ", new HttpClient(handler));

            Assert.False(client.IsConfigured);
            await Assert.ThrowsAsync<AnkiConnectException>(() => client.AddWordAsync(Word()));
            Assert.Empty(handler.Requests);
        }
    }

    public class AnkiConnectSaveFlowTests
    {
        private static readonly DialogueLine Line = new DialogueLine("Kim Kitsuragi", "The squalor here is unusual.", 12, 34);

        private sealed class FakeExplainer : IExplainer
        {
            public Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default)
                => Task.FromResult(new LlmExplanation("нищета", "This place is very poor.", "Здесь царит нищета."));

            public Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default)
                => Task.FromResult(new SentenceExplanation("g", new[] { new SentenceChunk("squalor here", "this place is very poor") }, "t", "g", "n", "tr"));
        }

        private sealed class Workspace : IDisposable
        {
            public Workspace()
            {
                DirectoryPath = Path.Combine(Path.GetTempPath(), "discostudy-anki-" + Guid.NewGuid().ToString("N"));
                Words = new WordStore(Path.Combine(DirectoryPath, "words.json"));
            }

            public string DirectoryPath { get; }

            public WordStore Words { get; }

            public void Dispose()
            {
                try
                {
                    if (Directory.Exists(DirectoryPath))
                    {
                        Directory.Delete(DirectoryPath, true);
                    }
                }
                catch (IOException)
                {
                }
            }
        }

        private sealed class StubHandler : HttpMessageHandler
        {
            private readonly Func<JsonElement, HttpResponseMessage> _respond;

            public StubHandler(Func<JsonElement, HttpResponseMessage> respond) => _respond = respond;

            public ConcurrentQueue<string> Actions { get; } = new ConcurrentQueue<string>();

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var body = request.Content != null ? await request.Content.ReadAsStringAsync().ConfigureAwait(false) : string.Empty;
                using var document = JsonDocument.Parse(body);
                var root = document.RootElement.Clone();
                var action = root.GetProperty("action").GetString() ?? string.Empty;
                Actions.Enqueue(action);
                return _respond(root);
            }
        }

        private static HttpResponseMessage Ok(string resultJson) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":" + resultJson + ",\"error\":null}", Encoding.UTF8, "application/json"),
            };

        private static HttpResponseMessage Error(string message) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":null,\"error\":" + JsonSerializer.Serialize(message) + "}", Encoding.UTF8, "application/json"),
            };

        private static HttpResponseMessage Successful(JsonElement request)
        {
            switch (request.GetProperty("action").GetString())
            {
                case "createDeck": return Ok("1");
                case "modelNames": return Ok("[\"DiscoStudy Sentence\",\"DiscoStudy Sentence Cloze\"]");
                case "addNote": return Ok("777");
                default: return Error("unexpected action");
            }
        }

        private static LlmSettings Settings() => new LlmSettings
        {
            BaseUrl = "https://llm.example/v1",
            ApiKey = "test-key",
            Model = "test-model",
            TargetLanguage = "Russian",
            LearnerLevel = "B1",
        };

        private static async Task WaitForLabelAsync(ConcurrentQueue<string> labels, string fragment)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!labels.Any(l => l.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0))
            {
                if (DateTime.UtcNow >= deadline)
                {
                    throw new TimeoutException("Expected label containing '" + fragment + "', got: " + string.Join(" | ", labels));
                }

                await Task.Delay(5);
            }
        }

        [Fact]
        public async Task Saving_a_word_also_pushes_its_note_to_AnkiConnect()
        {
            using var workspace = new Workspace();
            var handler = new StubHandler(Successful);
            using var anki = new AnkiConnectClient("http://127.0.0.1:8765", new HttpClient(handler));
            using var store = new StudyStore(new StudyDependencies(Settings(), null, null, new FakeExplainer(), "cfg", null, null, workspace.Words, false, false, anki));
            var labels = new ConcurrentQueue<string>();
            store.ObserveLabels(label => labels.Enqueue(label.Message));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            store.Dispatch(StudyIntent.SaveCard.Instance);

            Assert.Equal(1, workspace.Words.Count);
            await WaitForLabelAsync(labels, "AnkiConnect: added");
            Assert.Contains("addNote", handler.Actions);
            Assert.Contains("createDeck", handler.Actions);
            Assert.Contains("modelNames", handler.Actions);
        }

        [Fact]
        public async Task Saving_a_sentence_pushes_the_sentence_note_to_AnkiConnect()
        {
            using var workspace = new Workspace();
            var handler = new StubHandler(Successful);
            using var anki = new AnkiConnectClient("http://127.0.0.1:8765", new HttpClient(handler));
            using var store = new StudyStore(new StudyDependencies(Settings(), null, null, new FakeExplainer(), "cfg", null, null, workspace.Words, false, false, anki));
            var labels = new ConcurrentQueue<string>();
            store.ObserveLabels(label => labels.Enqueue(label.Message));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Line));
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (store.State.Card!.SentenceStatus == LlmStatus.Loading && DateTime.UtcNow < deadline)
            {
                await Task.Delay(5);
            }

            store.Dispatch(StudyIntent.SaveCard.Instance);

            Assert.Equal(1, workspace.Words.SentenceCount);
            await WaitForLabelAsync(labels, "AnkiConnect: added sentence");
            Assert.Contains("addNote", handler.Actions);
        }

        [Fact]
        public async Task A_failed_push_never_blocks_or_undoes_the_save()
        {
            using var workspace = new Workspace();
            var handler = new StubHandler(_ => Error("AnkiConnect not running"));
            using var anki = new AnkiConnectClient("http://127.0.0.1:8765", new HttpClient(handler));
            using var store = new StudyStore(new StudyDependencies(Settings(), null, null, new FakeExplainer(), "cfg", null, null, workspace.Words, true, false, anki));
            var labels = new ConcurrentQueue<string>();
            store.ObserveLabels(label => labels.Enqueue(label.Message));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            store.Dispatch(StudyIntent.SaveCard.Instance);

            // The local save and CloseAfterSave still happened, and the row is on disk.
            Assert.False(store.State.IsOpen);
            Assert.Equal(1, workspace.Words.Count);
            Assert.Equal(1, new WordStore(workspace.Words.FilePath).Count);
            await WaitForLabelAsync(labels, "AnkiConnect push failed");
        }
    }
}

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
            private readonly int _delayMs;

            public AnkiHandler(Func<JsonElement, HttpResponseMessage> respond, int delayMs = 0)
            {
                _respond = respond;
                _delayMs = delayMs;
            }

            public List<JsonElement> Requests { get; } = new List<JsonElement>();

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                if (_delayMs > 0)
                {
                    await Task.Delay(_delayMs, cancellationToken).ConfigureAwait(false);
                }

                var body = request.Content != null ? await request.Content.ReadAsStringAsync().ConfigureAwait(false) : string.Empty;
                using var document = JsonDocument.Parse(body);
                var root = document.RootElement.Clone();
                lock (Requests)
                {
                    Requests.Add(root);
                }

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
        public async Task A_second_note_on_the_same_client_reuses_the_ensured_deck_and_model()
        {
            var handler = new AnkiHandler(request =>
            {
                switch (request.GetProperty("action").GetString())
                {
                    case "createDeck": return Ok("1");
                    case "modelNames": return Ok("[\"Basic\"]");
                    case "createModel": return Ok("{\"id\":1}");
                    case "addNote": return Ok("42");
                    default: return Error("unexpected action");
                }
            });
            using var client = new AnkiConnectClient("http://127.0.0.1:8765", new HttpClient(handler));

            await client.AddWordAsync(Word());
            Assert.Equal(4, handler.Requests.Count);

            var result = await client.AddWordAsync(Word());

            Assert.Equal(AnkiConnectOutcome.Added, result.Outcome);
            Assert.Equal("addNote", handler.Requests[4].GetProperty("action").GetString());
            Assert.Equal(5, handler.Requests.Count);
        }

        [Fact]
        public async Task Model_already_exists_from_a_concurrent_client_is_treated_as_ready()
        {
            var handler = new AnkiHandler(request =>
            {
                switch (request.GetProperty("action").GetString())
                {
                    case "createDeck": return Ok("1");
                    case "modelNames": return Ok("[\"Basic\"]");
                    case "createModel": return Error("model name already exists");
                    case "addNote": return Ok("77");
                    default: return Error("unexpected action");
                }
            });
            using var client = new AnkiConnectClient("http://127.0.0.1:8765", new HttpClient(handler));

            var result = await client.AddWordAsync(Word());

            Assert.Equal(AnkiConnectOutcome.Added, result.Outcome);
            Assert.Equal(77L, result.NoteId);
            Assert.Contains("addNote", handler.Requests.Select(r => r.GetProperty("action").GetString()));
        }

        [Fact]
        public async Task Rapid_concurrent_saves_create_the_model_only_once()
        {
            var createModelCalls = 0;
            var handler = new AnkiHandler(request =>
            {
                switch (request.GetProperty("action").GetString())
                {
                    case "createDeck": return Ok("1");
                    case "modelNames": return Ok("[\"Basic\"]");
                    case "createModel":
                        System.Threading.Interlocked.Increment(ref createModelCalls);
                        return Ok("{\"id\":1}");
                    case "addNote": return Ok("99");
                    default: return Error("unexpected action");
                }
            }, delayMs: 15);
            using var client = new AnkiConnectClient("http://127.0.0.1:8765", new HttpClient(handler));

            var results = await Task.WhenAll(
                client.AddWordAsync(Word()),
                client.AddWordAsync(Word()),
                client.AddWordAsync(Word()),
                client.AddWordAsync(Word()));

            Assert.All(results, r => Assert.Equal(AnkiConnectOutcome.Added, r.Outcome));
            Assert.Equal(1, createModelCalls);
            var actions = handler.Requests.Select(r => r.GetProperty("action").GetString()).ToList();
            Assert.Equal(1, actions.Count(a => a == "createModel"));
            Assert.Equal(1, actions.Count(a => a == "createDeck"));
            Assert.Equal(4, actions.Count(a => a == "addNote"));
        }

        [Fact]
        public async Task Updating_a_word_sends_updateNoteFields_for_the_stored_note_id()
        {
            var handler = new AnkiHandler(request => request.GetProperty("action").GetString() == "updateNoteFields"
                ? Ok("null")
                : Error("unexpected action"));
            using var client = new AnkiConnectClient("http://127.0.0.1:8765", new HttpClient(handler));

            var result = await client.UpdateWordAsync(Word(), 987654321);

            Assert.Equal(AnkiConnectOutcome.Updated, result.Outcome);
            Assert.Equal(987654321L, result.NoteId);
            Assert.Single(handler.Requests);
            var request = handler.Requests[0];
            Assert.Equal("updateNoteFields", request.GetProperty("action").GetString());
            var note = request.GetProperty("params").GetProperty("note");
            Assert.Equal(987654321L, note.GetProperty("id").GetInt64());
            var fields = note.GetProperty("fields");
            Assert.Contains("{{c1::squalor}}", fields.GetProperty("Text").GetString());
            Assert.Contains("Здесь царит нищета.", fields.GetProperty("Back Extra").GetString());
        }

        [Fact]
        public async Task Updating_a_sentence_sends_updateNoteFields_for_the_stored_note_id()
        {
            var handler = new AnkiHandler(request => request.GetProperty("action").GetString() == "updateNoteFields"
                ? Ok("null")
                : Error("unexpected action"));
            using var client = new AnkiConnectClient("http://127.0.0.1:8765", new HttpClient(handler));

            var result = await client.UpdateSentenceAsync(Sentence(), 42);

            Assert.Equal(AnkiConnectOutcome.Updated, result.Outcome);
            var note = handler.Requests[0].GetProperty("params").GetProperty("note");
            Assert.Equal(42L, note.GetProperty("id").GetInt64());
            Assert.Contains("{{c1::squalor here}}", note.GetProperty("fields").GetProperty("Text").GetString());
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
            public TaskCompletionSource<LlmExplanation>? Pending { get; set; }

            public TaskCompletionSource<SentenceExplanation>? SentencePending { get; set; }

            public Task<LlmExplanation> ExplainAsync(string speaker, string line, string word, bool replyOption = false, CancellationToken cancellationToken = default)
                => Pending != null
                    ? Pending.Task
                    : Task.FromResult(new LlmExplanation("нищета", "This place is very poor.", "Здесь царит нищета."));

            public Task<SentenceExplanation> ExplainSentenceAsync(string speaker, string sentence, string context = "", bool replyOption = false, CancellationToken cancellationToken = default)
                => SentencePending != null
                    ? SentencePending.Task
                    : Task.FromResult(new SentenceExplanation("g", new[] { new SentenceChunk("squalor here", "this place is very poor") }, "t", "g", "n", "tr"));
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

            public ConcurrentQueue<JsonElement> Requests { get; } = new ConcurrentQueue<JsonElement>();

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var body = request.Content != null ? await request.Content.ReadAsStringAsync().ConfigureAwait(false) : string.Empty;
                using var document = JsonDocument.Parse(body);
                var root = document.RootElement.Clone();
                var action = root.GetProperty("action").GetString() ?? string.Empty;
                Actions.Enqueue(action);
                Requests.Enqueue(root);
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
                case "updateNoteFields": return Ok("null");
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
            using var store = new StudyStore(new StudyDependencies(Settings(), null, null, new FakeExplainer(), "cfg", null, null, workspace.Words, false, anki));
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
            using var store = new StudyStore(new StudyDependencies(Settings(), null, null, new FakeExplainer(), "cfg", null, null, workspace.Words, false, anki));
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
        public async Task A_word_saved_while_the_ai_answer_loads_is_pushed_when_the_answer_fills_the_row()
        {
            using var workspace = new Workspace();
            var handler = new StubHandler(Successful);
            using var anki = new AnkiConnectClient("http://127.0.0.1:8765", new HttpClient(handler));
            var explainer = new FakeExplainer { Pending = new TaskCompletionSource<LlmExplanation>(TaskCreationOptions.RunContinuationsAsynchronously) };
            using var store = new StudyStore(new StudyDependencies(Settings(), null, null, explainer, "cfg", null, null, workspace.Words, false, anki));
            var labels = new ConcurrentQueue<string>();
            store.ObserveLabels(label => labels.Enqueue(label.Message));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            store.Dispatch(StudyIntent.RevealNext.Instance); // rung 2 starts the LLM call (Loading)
            store.Dispatch(StudyIntent.SaveCard.Instance);

            // Saved while loading: the panel stays open and the row exists, but nothing is pushed yet.
            Assert.True(store.State.IsOpen);
            Assert.Equal(1, workspace.Words.Count);
            await Task.Delay(100);
            Assert.DoesNotContain("addNote", handler.Actions);

            explainer.Pending.SetResult(new LlmExplanation("нищета", "This place is very poor.", "Здесь царит нищета."));
            await WaitForLabelAsync(labels, "AnkiConnect: added");

            var add = handler.Requests.Last(r => r.GetProperty("action").GetString() == "addNote");
            var back = add.GetProperty("params").GetProperty("note").GetProperty("fields").GetProperty("Back Extra").GetString();
            Assert.Contains("This place is very poor.", back);
            Assert.DoesNotContain("No meaning was saved", back);
            Assert.Equal("This place is very poor.", workspace.Words.Words.Single().Rephrase);
        }

        [Fact]
        public async Task A_sentence_saved_while_the_ai_answer_loads_is_pushed_with_the_filled_in_note()
        {
            using var workspace = new Workspace();
            var handler = new StubHandler(Successful);
            using var anki = new AnkiConnectClient("http://127.0.0.1:8765", new HttpClient(handler));
            var explainer = new FakeExplainer { SentencePending = new TaskCompletionSource<SentenceExplanation>(TaskCreationOptions.RunContinuationsAsynchronously) };
            using var store = new StudyStore(new StudyDependencies(Settings(), null, null, explainer, "cfg", null, null, workspace.Words, false, anki));
            var labels = new ConcurrentQueue<string>();
            store.ObserveLabels(label => labels.Enqueue(label.Message));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Line));
            Assert.Equal(LlmStatus.Loading, store.State.Card!.SentenceStatus);
            store.Dispatch(StudyIntent.SaveCard.Instance);

            Assert.True(store.State.IsOpen);
            Assert.Equal(1, workspace.Words.SentenceCount);
            await Task.Delay(100);
            Assert.DoesNotContain("addNote", handler.Actions);

            explainer.SentencePending.SetResult(new SentenceExplanation(
                "g",
                new[] { new SentenceChunk("squalor here", "this place is very poor") },
                "tone",
                "grammar",
                "notice",
                "tr"));
            await WaitForLabelAsync(labels, "AnkiConnect: added sentence");

            var add = handler.Requests.Last(r => r.GetProperty("action").GetString() == "addNote");
            var fields = add.GetProperty("params").GetProperty("note").GetProperty("fields");
            Assert.Contains("{{c1::squalor here}}", fields.GetProperty("Text").GetString());
            Assert.Contains("this place is very poor", fields.GetProperty("Back Extra").GetString());
            Assert.Contains("Gist", fields.GetProperty("Back Extra").GetString());
        }

        [Fact]
        public async Task A_failed_push_never_blocks_or_undoes_the_save()
        {
            using var workspace = new Workspace();
            var handler = new StubHandler(_ => Error("AnkiConnect not running"));
            using var anki = new AnkiConnectClient("http://127.0.0.1:8765", new HttpClient(handler));
            using var store = new StudyStore(new StudyDependencies(Settings(), null, null, new FakeExplainer(), "cfg", null, null, workspace.Words, false, anki));
            var labels = new ConcurrentQueue<string>();
            store.ObserveLabels(label => labels.Enqueue(label.Message));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            store.Dispatch(StudyIntent.SaveCard.Instance);

            // The local save still happened (and the panel stays open showing the saved state).
            Assert.True(store.State.IsOpen);
            Assert.True(store.State.Card!.Saved);
            Assert.Contains("Saved ✓", store.State.Card.SaveNote);
            Assert.Equal(1, workspace.Words.Count);
            Assert.Equal(1, new WordStore(workspace.Words.FilePath).Count);
            await WaitForLabelAsync(labels, "AnkiConnect sync failed");
        }

        private static async Task WaitForAsync(Func<bool> condition, string what)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!condition())
            {
                if (DateTime.UtcNow >= deadline)
                {
                    throw new TimeoutException("Condition was not met in time: " + what);
                }

                await Task.Delay(5);
            }
        }

        [Fact]
        public async Task A_later_word_reveal_updates_the_existing_Anki_note_and_persists_its_id()
        {
            using var workspace = new Workspace();
            var handler = new StubHandler(Successful);
            using var anki = new AnkiConnectClient("http://127.0.0.1:8765", new HttpClient(handler));
            using var store = new StudyStore(new StudyDependencies(Settings(), null, null, new FakeExplainer(), "cfg", null, null, workspace.Words, false, anki));
            var labels = new ConcurrentQueue<string>();
            store.ObserveLabels(label => labels.Enqueue(label.Message));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            store.Dispatch(StudyIntent.RevealNext.Instance); // rung 2: rephrase
            await WaitForAsync(() => store.State.Card!.Llm.Status == LlmStatus.Success, "rung 2 answer");
            store.Dispatch(StudyIntent.SaveCard.Instance);
            await WaitForLabelAsync(labels, "AnkiConnect: added");

            Assert.Equal(777L, workspace.Words.Words.Single().AnkiNoteId);
            Assert.Equal(777L, new WordStore(workspace.Words.FilePath).Words.Single().AnkiNoteId);
            Assert.Equal(1, handler.Actions.Count(a => a == "addNote"));
            Assert.DoesNotContain("updateNoteFields", handler.Actions);

            // Rung 3 (meaning) then rung 4 (translation) update the same Anki note.
            store.Dispatch(StudyIntent.RevealNext.Instance);
            store.Dispatch(StudyIntent.RevealNext.Instance);
            await WaitForAsync(
                () => workspace.Words.Words.Single().Translation.Length > 0 &&
                      handler.Requests.Any(r => r.GetProperty("action").GetString() == "updateNoteFields" &&
                                                r.GetProperty("params").GetProperty("note").GetProperty("fields").GetProperty("Back Extra").GetString()!.Contains("Здесь царит нищета.")),
                "updateNoteFields with translation");

            var update = handler.Requests.Last(r => r.GetProperty("action").GetString() == "updateNoteFields");
            var note = update.GetProperty("params").GetProperty("note");
            Assert.Equal(777L, note.GetProperty("id").GetInt64());
            var back = note.GetProperty("fields").GetProperty("Back Extra").GetString();
            Assert.Contains("нищета", back);
            Assert.Contains("Здесь царит нищета.", back);
            Assert.Equal(1, handler.Actions.Count(a => a == "addNote"));
            Assert.True(handler.Actions.Count(a => a == "updateNoteFields") >= 1);
        }

        [Fact]
        public async Task A_later_sentence_translation_updates_the_existing_Anki_note()
        {
            using var workspace = new Workspace();
            var handler = new StubHandler(Successful);
            using var anki = new AnkiConnectClient("http://127.0.0.1:8765", new HttpClient(handler));
            using var store = new StudyStore(new StudyDependencies(Settings(), null, null, new FakeExplainer(), "cfg", null, null, workspace.Words, false, anki));
            var labels = new ConcurrentQueue<string>();
            store.ObserveLabels(label => labels.Enqueue(label.Message));

            store.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            store.Dispatch(new StudyIntent.SentenceRequested(Line));
            await WaitForAsync(() => store.State.Card!.SentenceStatus == LlmStatus.Success, "sentence answer");
            store.Dispatch(StudyIntent.SaveCard.Instance);
            await WaitForLabelAsync(labels, "AnkiConnect: added sentence");
            Assert.Equal(777L, workspace.Words.Sentences.Single().AnkiNoteId);

            // Reveal the already-fetched translation: the row gains it and the Anki note is updated.
            store.Dispatch(StudyIntent.RevealNext.Instance);
            await WaitForAsync(
                () => workspace.Words.Sentences.Single().Translation.Length > 0 &&
                      handler.Requests.Any(r => r.GetProperty("action").GetString() == "updateNoteFields" &&
                                                r.GetProperty("params").GetProperty("note").GetProperty("fields").GetProperty("Back Extra").GetString()!.Contains("Translation · Russian")),
                "sentence updateNoteFields with translation");

            var update = handler.Requests.Last(r => r.GetProperty("action").GetString() == "updateNoteFields");
            var note = update.GetProperty("params").GetProperty("note");
            Assert.Equal(777L, note.GetProperty("id").GetInt64());
            Assert.Contains("{{c1::squalor here}}", note.GetProperty("fields").GetProperty("Text").GetString());
            Assert.Contains("tr", note.GetProperty("fields").GetProperty("Back Extra").GetString());
            Assert.Equal(1, handler.Actions.Count(a => a == "addNote"));
        }

        [Fact]
        public async Task A_saved_note_id_persists_so_a_duplicate_save_in_a_new_session_updates_instead_of_re_adding()
        {
            using var workspace = new Workspace();
            var handler = new StubHandler(Successful);
            using var anki = new AnkiConnectClient("http://127.0.0.1:8765", new HttpClient(handler));
            using (var first = new StudyStore(new StudyDependencies(Settings(), null, null, new FakeExplainer(), "cfg", null, null, workspace.Words, false, anki)))
            {
                var firstLabels = new ConcurrentQueue<string>();
                first.ObserveLabels(label => firstLabels.Enqueue(label.Message));
                first.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
                first.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
                first.Dispatch(StudyIntent.RevealNext.Instance);
                await WaitForAsync(() => first.State.Card!.Llm.Status == LlmStatus.Success, "first session answer");
                first.Dispatch(StudyIntent.SaveCard.Instance);
                await WaitForLabelAsync(firstLabels, "AnkiConnect: added");
            }

            // New game session: reload words.json (with its saved note id) and save the same word again.
            var reloaded = new WordStore(workspace.Words.FilePath);
            using var second = new StudyStore(new StudyDependencies(Settings(), null, null, new FakeExplainer(), "cfg", null, null, reloaded, false, anki));
            var labels = new ConcurrentQueue<string>();
            second.ObserveLabels(label => labels.Enqueue(label.Message));
            second.Dispatch(new StudyIntent.Open(Line, Array.Empty<DialogueLine>()));
            second.Dispatch(new StudyIntent.WordTapped(Line, "squalor"));
            second.Dispatch(StudyIntent.SaveCard.Instance);

            await WaitForLabelAsync(labels, "AnkiConnect: updated");
            Assert.Equal(1, handler.Actions.Count(a => a == "addNote"));
            Assert.Contains("updateNoteFields", handler.Actions);
            Assert.Equal(777L, reloaded.Words.Single().AnkiNoteId);
        }
    }
}

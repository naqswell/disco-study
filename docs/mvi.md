# MVI in Disco Study

The study panel is built on a small MVI (Model-View-Intent) layer modelled on
[MVIKotlin 4.x](https://github.com/arkivanov/MVIKotlin/blob/master/docs/store.md) by Arkadii Ivanov.
The layer is game-free and lives in `src/DiscoStudy.Core`; the Unity view only renders state and
dispatches intents.

## MVIKotlin 4.x model

MVIKotlin's Store is a synchronous, main-thread state machine with **separate channels**:

```
          Intent ──▶ Executor ──▶ Message ──▶ Reducer ──▶ State ──▶ View
                       │                                ▲
                       ├──────▶ Label ──▶ side effect  │ (State is read by the executor)
                       │
                       └──────▶ Forward(Action) ──▶ Store ──▶ Executor.executeAction
Bootstrapper ──▶ Action ──▶ Executor
```

- **Intent** — external input (`store.accept(intent)`), delivered to `Executor.executeIntent`.
- **Message** — executor output (`dispatch(msg)`), delivered **only** to the pure `Reducer`.
- **Action** — internal command delivered **only** to `Executor.executeAction` (from the optional
  `Bootstrapper` at init, or forwarded by the executor itself with `forward(action)` so wrapping
  stores can observe it). Actions never reach the reducer.
- **Label** — one-off output (`publish(label)`) emitted straight to subscribers; never cached.
- **Reducer** — pure `(State, Message) -> State`; the only place state changes.
- **Executor** — owns all side effects; in MVIKotlin it is a stateful object on the main thread
  with `state()` access to the current state, and a new state is visible right after `dispatch(msg)`.

## Disco Study mapping

| MVIKotlin 4.x | Disco Study (C#) | Where |
|---|---|---|
| `Store<Intent, State, Label>` with `accept`/`states`/`labels` | `IStore<TState, TIntent, TLabel>` (`Dispatch`, `Observe`, `ObserveLabels`); `StudyStore` implements it | `Mvi/Store.cs`, `StudyStore.cs` |
| Store components `Intent`, `Action`, `Message`, `State`, `Label` | `Store<TState, TIntent, TAction, TMsg, TLabel>`; `StudyIntent`, (empty) `StudyAction`, `StudyMsg`, `StudyState`, `StudyLabel` | `Mvi/Store.cs`, `StudyStore.cs`, `StudyState.cs` |
| `Intent` | `Open`, `Close`, `WordTapped`, `SentenceRequested`, `RevealNext`, `TranslateTapped`, `ExplainGrammarTapped`, `SaveCard`, `DismissCard`, `BrowseStarted`, `FollowLatest`, `CaptureChanged` | `StudyStore.cs` |
| `Executor` (`executeIntent`, `executeAction`, `state()`, `dispatch`, `publish`, `forward`) | `ExecuteIntent` + private executor methods on `StudyStore` (e.g. `ExecuteWordTapped`, `RevealWord`, `ExecuteSaveCard`), plus async continuations (`RequestExplanationAsync`, `RequestSentenceAsync`, `TranslateAsync`); they talk back through `IStoreContext` (`State`, `Send(msg)`, `Forward(action)`, `Publish(label)`, and `Synchronized(state => …)` for an atomic guard + side effects + Send on async completions) | `Mvi/Store.cs`, `StudyStore.cs` |
| `Msg` — Executor → Reducer only | `StudyMsg` (`PanelOpened`, `PanelClosed`, `CaptureChanged`, `BrowseStarted`, `FollowLatest`, `CardShown`, `CardRevealed`, `CardSaved`, `CardDismissed`, `LlmUpdated`, `SentenceUpdated`, `TranslationUpdated`, `HintShown`, `NoticeShown`) sent with `context.Send(msg)`; the reducer is the only consumer | `StudyStore.cs`, `StudyReducer.cs` |
| `Action` — Executor → Store → Executor only | Generic `Store` has the channel: `context.Forward(action)` runs the `executeAction` handler, never the reducer. `StudyStore` currently has **no actions** (`StudyAction` is a sealed empty marker with a private constructor, like MVIKotlin's `Nothing`; generic `Store` tests exercise the channel); there is no optional `Bootstrapper` either — the store needs no startup work | `Mvi/Store.cs` |
| `Reducer<State, Msg>` — pure | `Reducer<TState, in TMsg>` delegate; `StudyReducer.Reduce(StudyState, StudyMsg) -> StudyState`, pure; `StudyState`/`StudyCard` immutable (`With…` returns new instances) | `StudyReducer.cs`, `Mvi/Store.cs`, `StudyState.cs` |
| `Label` — Executor → outside world | `StudyLabel`: one-off log lines (`Panel opened …`, `Word clicked …`, `WordNet: …`, `LLM card shown …`, `Saved word …`, `Panel closed after save`, …) published from the executor with `context.Publish(label)` | `StudyStore.cs` |
| `states(observer)` / `labels(observer)` | `Observe(Action<TState>)` (posts the current state through the scheduler) / `ObserveLabels(Action<TLabel>)`; both return `IDisposable`. Notifications are queued in emission order with an observer snapshot and delivered through `post`, so re-entrant or throwing observers never reorder or stop delivery; an optional `onObserverError` handler receives observer exceptions | `Mvi/Store.cs` |
| `Bootstrapper` (optional, produces Actions) | not implemented (no init work; `StudyState.Initial` is the start) | — |
| `StoreFactory`, logging/time-travel wrappers | not needed; `StudyStore` constructs the generic `Store` directly, labels already carry log lines | `StudyStore.cs` |

### What is synchronous (same as MVIKotlin)

State transitions are synchronous and re-entrant under one lock, like MVIKotlin on the main thread:

- `Dispatch(intent)` runs the executor immediately;
- `context.Send(msg)` runs the reducer and updates state **before it returns** (so the executor
  sees the new state right away, as MVIKotlin documents);
- `context.Forward(action)` runs the executor action handler immediately;
- `context.Synchronized(state => …)` holds the store lock around a state check, side effects and
  `Send`, so an async completion cannot race a close/new tap between its guard and its effects;
- `Publish(label)` queues the label for the current observers and schedules a `post` drain; with
  an immediate/main-thread `post` the label reaches observers before `Publish` returns.

MVIKotlin forbids calling these from background threads; this store keeps the same one-at-a-time
ordering itself: `Dispatch`, `Send`, `Forward`, `Publish` and the `post` drain are thread-safe and
may be called from any thread (e.g. after an async LLM/translation call).

State and label notifications share one FIFO queue and carry a snapshot of the current observers:
re-entrant notifications raised from an observer (a dispatch, send or publish) are appended and
delivered after the current notification has reached every observer, so nobody sees an older
state/label after a newer one. A throwing observer is reported to `onObserverError` (the plugin
logs it); the remaining observers, labels and executor keep running. If no handler is supplied, the
first exception is rethrown after the current drain. `Dispose` drops queued notifications and
stops delivery to observers that have not run yet.

The scheduler is the only thread hop:

- tests omit `post`, so the drain runs immediately and synchronously on the calling thread;
- the plugin passes `Post`, which runs the drain inline on the Unity main thread when called from
  the main thread, and queues it for the next `Update` when called from a background thread. No
  Unity UI is touched off the main thread. `post` is invoked while the store lock is held, so it
  must hand work off (or run it) without blocking on another thread that calls the store.

### Where side effects live

All side effects are in the executor layer, never in the reducer or in message handling:

- intent handlers: WordNet lookup, cache reads, publishing `Word clicked` / `WordNet:` /
  `Sentence card requested` / `Saved word …` labels, starting async requests;
- async completions (`RequestExplanationAsync`, `RequestSentenceAsync`, `TranslateAsync`):
  only the awaited LLM/translator call (and, for LLM/sentence answers, the cache write) is inside
  the try/catch that classifies request failure — side effects and `Send` are outside it, so a
  reducer exception is not mislabelled as a request failure; the cache is written even if the
  panel moved on (so the next tap is instant); then, inside `context.Synchronized` (guard + side
  effects + `Send` atomic under the lock), a success
  publishes `LLM card shown` / `Sentence card shown` / `Translation shown` and updates a saved row
  (`UpdateSavedRow`) only while the result is still the current lookup/card scope of an open
  panel. Failure labels (`Translation failed`, `Sentence card failed`) are logged as diagnostics
  regardless of the current lookup, and the reducer still ignores stale messages by `LookupId`;
- `Dispose` does not cancel in-flight async calls: they may still write the cache, but
  `Synchronized` returns false and `Send`/`Publish` are no-ops on a disposed store;
- `SendRevealed`: updates a saved row when the reader reveals more of a saved card, then sends
  the `CardRevealed` message.

The reducer only computes the next immutable `StudyState`; the view renders state and observes
labels (logging them through `Plugin.Logger`).

## Files

| File | Contents |
|---|---|
| `src/DiscoStudy.Core/Mvi/Store.cs` | generic `Store<TState, TIntent, TAction, TMsg, TLabel>`, `Reducer<TState, TMsg>`, `IStore`, `IStoreContext` |
| `src/DiscoStudy.Core/StudyState.cs` | `DialogueLine`, `StudyState`, `StudyCard`, `LlmCard`, `LlmStatus`, `WordNetStatus` |
| `src/DiscoStudy.Core/StudyStore.cs` | `StudyIntent`, `StudyAction` (unused marker), `StudyMsg`, `StudyLabel`, `StudyDependencies`, `IExplainer`, `StudyStore` (executor methods + async side effects) |
| `src/DiscoStudy.Core/StudyReducer.cs` | `StudyReducer.Reduce(state, msg)` — all state transitions |
| `src/DiscoStudy.Core/StudyFormat.cs` | formatting helpers (title, card word, WordNet text, LLM text, status) |
| `src/DiscoStudy.Plugin/StudyPanelBehaviour.cs` | thin Unity view: builds the UI, maps input to intents, renders `StudyState`, logs labels |
| `tests/DiscoStudy.Core.Tests/MviStoreTests.cs` | generic store: intent→executor→message→reducer, message vs action channels, forwarded actions, labels, scheduler, threads, re-entrant observer dispatch/publish, observer exceptions, dispose, `Synchronized` |
| `tests/DiscoStudy.Core.Tests/StudyStoreTests.cs` | store flows, reducer, formatting |

## Word tap flow (current)

```
view        user clicks a word chip
              -> store.Dispatch(new StudyIntent.WordTapped(line, word))

store       ExecuteIntent -> ExecuteWordTapped (executor)
              -> publish label: Word clicked ...
              -> WordNet: dictionary.Find / lemma via ExpandCandidates
                 -> publish label: WordNet: N sense(s) ...
              -> no LLM call on tap. Cache hit -> card with LlmCard.Cached(answer) (hidden at rung 1)
                 not configured / not initialised -> card with NotConfigured / NotInitialised
                 otherwise -> card with LlmCard.NotFetched
              -> Send(StudyMsg.CardShown(lookupId, card))

reducer     CardShown -> state.Card = card, state.LookupId = lookupId ...
view        Render(state)

view        user clicks "Show me more" (StudyIntent.RevealNext)
store       ExecuteIntent -> ExecuteReveal -> RevealWord (executor)
              -> cached answer: SendRevealed(context, lookupId, card at rung 2) + label
              -> otherwise: SendRevealed(card at rung 2, LlmCard.Loading) + label,
                 start async RequestExplanationAsync(...)
                     success: cache.Set(key, answer)
                              if still current & open: publish label LLM card shown;
                                if the card is saved: UpdateSavedRow(card at rung 2)
                              Send(StudyMsg.LlmUpdated(lookupId, LlmCard.Success(answer)))
                     failure: Send(StudyMsg.LlmUpdated(lookupId, LlmCard.Error(msg)))

reducer     CardRevealed -> replace the current card when msg.LookupId == state.LookupId && state.Card != null
            LlmUpdated   -> replace card.Llm when msg.LookupId == state.LookupId && card.Scope == Word
view        Render(state) -> card shows SIMPLER VERSION and the next reveal chip
```

Stale lookups are ignored by the reducer (`LookupId` is bumped on open, close, word tap,
sentence request and dismissal). Async success completions check `LookupId`/`IsOpen`/card scope
inside `context.Synchronized` before publishing a completion label or updating a saved row; cache
writes are unconditional and failure labels are logged regardless, as described above.

## View responsibilities

`StudyPanelBehaviour` keeps only things that need the game or Unity: building the UI hierarchy,
polling option input (`DialogueCapture`), hotkey/backspace handling, pointer hit-testing, hover
and drag state, and mapping clicks/drags to intents. It never computes lookups, decides LLM
states, handles cache keys, or tracks request ids; all of that is in `StudyStore` and covered by
Core tests using a fake `IExplainer` and a temporary-directory `ExplanationCache`.

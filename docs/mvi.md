# MVI in Disco Study

The study panel is built on a small MVI (Model-View-Intent) layer modelled on
[MVIKotlin](https://github.com/arkivanov/MVIKotlin). The layer is game-free and lives in
`src/DiscoStudy.Core`; the Unity view only renders state and dispatches intents.

## MVIKotlin concept mapping

| MVIKotlin | Disco Study (C#) | Where |
|---|---|---|
| `Store<Intent, State, Label>` | `Store<TState, TIntent, TAction, TLabel>` / `IStore<TState, TIntent, TLabel>`; `StudyStore` is the study-specific store | `Mvi/Store.cs`, `StudyStore.cs` |
| `State` | `StudyState` (immutable: open flag, line, reply options, card, lookup generation) | `StudyState.cs` |
| `Intent` | `StudyIntent.Open`, `Close`, `WordTapped`, `SentenceRequested`, `RevealNext`, `TranslateTapped`, `ExplainGrammarTapped`, `SaveCard`, `DismissCard`, `BrowseStarted`, `FollowLatest` (with `CaptureChanged`) | `StudyStore.cs` |
| `Reducer` | pure `StudyReducer.Reduce(state, action)`; generic `Reducer<TState, TAction>` delegate | `StudyReducer.cs`, `Mvi/Store.cs` |
| `Executor` / `ActionExecutor` (`executeIntent`, `executeAction`, `dispatch`, `forward`, `publish`) | `executeIntent` / `executeAction` callbacks passed to `Store`; they talk back through `IStoreContext` (`State`, `Send(action)`, `Publish(label)`) | `Mvi/Store.cs`, `StudyStore.cs` |
| `Msg` (Executor → Reducer) and `Action` (forwarded back to Executor) | merged into one `TAction` (`StudyAction`): `context.Send(action)` runs the optional `executeAction` callback and then the reducer, so an action can both trigger follow-up work and change state | `Mvi/Store.cs` |
| `Label` (one-off events) | `StudyLabel` — one-off log lines (`Panel opened ...`, `Word clicked ...`, `WordNet: ...`, `LLM card shown ...`, `Saved word ...`, `Panel closed after save`) | `StudyStore.cs` |
| `states(observer)` / `labels(observer)` | `Observe(Action<TState>)` (emits the current state immediately) and `ObserveLabels(Action<TLabel>)`; both return an `IDisposable` subscription | `Mvi/Store.cs` |
| `accept(intent)` | `Dispatch(intent)` | `Mvi/Store.cs` |
| `Bootstrapper` | not implemented — the store starts from `StudyState.Initial` and has no startup work, so there is no `init()` step | — |
| Middleware / logging / time-travel store wrappers | not implemented; labels already carry the log lines and `Observe` is the hook if a wrapper is ever needed | — |
| `StoreFactory` | not needed; `StudyStore` constructs the generic `Store` directly | `StudyStore.cs` |

MVIKotlin runs everything on the main thread and expects async adapters to switch back before
calling `dispatch`. Our store goes one step further: `Dispatch`, `context.Send` and
`context.Publish` are thread-safe and may be called from any thread. Events are processed one at
a time in order under a lock; state and label observers are always invoked through a `post`
callback:

- tests omit `post`, so callbacks run immediately and synchronously;
- the plugin passes `Post`, which runs the callback inline on the Unity main thread and queues
  it for `Update` when it comes from a background thread. No Unity UI is touched off the main
  thread.

## Files

| File | Contents |
|---|---|
| `src/DiscoStudy.Core/Mvi/Store.cs` | generic `Store`, `Reducer`, `IStore`, `IStoreContext` |
| `src/DiscoStudy.Core/StudyState.cs` | `DialogueLine`, `StudyState`, `StudyCard`, `LlmCard`, `LlmStatus`, `WordNetStatus` |
| `src/DiscoStudy.Core/StudyStore.cs` | `StudyIntent`, `StudyAction`, `StudyLabel`, `StudyDependencies`, `IExplainer`, `StudyStore` (executor + async side effects) |
| `src/DiscoStudy.Core/StudyReducer.cs` | `StudyReducer.Reduce` — all state transitions |
| `src/DiscoStudy.Core/StudyFormat.cs` | formatting of state into the panel's strings (title, card word, WordNet senses, LLM text, status) |
| `src/DiscoStudy.Plugin/StudyPanelBehaviour.cs` | thin Unity view: builds the UI, maps input to intents, renders `StudyState`, logs labels |
| `tests/DiscoStudy.Core.Tests/MviStoreTests.cs` | store utilities: reducers, action chaining, labels, scheduling, threads, dispose |
| `tests/DiscoStudy.Core.Tests/StudyStoreTests.cs` | store flows, reducer, formatting |

## Word tap flow

```
view        user clicks a word chip
              -> store.Dispatch(new StudyIntent.WordTapped(line, word))

store       executeIntent (StudyStore.ExecuteWordTapped)
              -> capture lookupId = state.LookupId + 1
              -> publish label: Word clicked ...
              -> WordNet: dictionary.Find / lemma via ExpandCandidates
                 -> publish label: WordNet: N sense(s) ...
              -> LLM dependencies missing
                 -> Send(CardShown(lookupId, card with LlmCard.NotInitialised))     [done]
              -> cache hit for (language, model, line.Key, word)
                 -> Send(CardShown(lookupId, card with LlmCard.Cached(answer)))
                 -> publish label: LLM card shown (cache=True)                       [done]
              -> settings not configured
                 -> Send(CardShown(lookupId, card with LlmCard.NotConfigured))       [done]
              -> otherwise
                 -> Send(CardShown(lookupId, card with LlmCard.Loading))
                 -> start async ExplainAsync(...)
                      success: cache.Set(key, answer)
                               context.Send(LlmUpdated(lookupId, LlmCard.Success))
                      failure: context.Send(LlmUpdated(lookupId, LlmCard.Error(msg)))

reducer     CardShown  -> state.Card = card, state.LookupId = lookupId
            LlmUpdated -> if action.LookupId == state.LookupId and a card exists,
                          replace card.Llm (stale answers for an older tap, or after
                          close/open, are ignored)

store       executeAction (on LlmUpdated): when the answer is still current and the
            panel is open, publish label: LLM card shown (cache=False)
            reducer applies -> state observers are notified

view        Render(state): rebuilds line/reply chips only when line/options change,
            refreshes the card texts via StudyFormat (title, card word, WordNet,
            LLM, status), shows/hides the root with state.IsOpen
            label observer: Plugin.Logger.LogInfo(label.Message)
```

## View responsibilities

`StudyPanelBehaviour` keeps only things that need the game or Unity: building the UI hierarchy,
polling option input (`DialogueCapture`), hotkey/Backspace detection, hover highlighting, and
mapping a click to `WordTapped`. It never computes lookups, decides LLM states, handles cache
keys, or tracks request ids; all of that is in `StudyStore` and covered by Core tests using a fake
`IExplainer` and a temporary-directory `ExplanationCache`.

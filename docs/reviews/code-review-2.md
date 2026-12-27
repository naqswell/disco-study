# Code review 2 — Disco Study (HEAD `9eb7bed`, parent `1f51b69`)

Read-only review of the two latest commits; `dotnet test` passes 120/120 and the plugin builds with no warnings. The game was not run.

## Summary

- Core fixes hold up: `WithLlm/WithSentence/WithTranslation/WithHint` and every `StudyState.With` call copy all fields; unchanged `Options` keep their instance; `FollowLatest` clears `CardHeld`; cache keys include level + prompt version.
- No [High] defects found. Four [Medium]: card action chips are hit-tested outside the masked/scrolled card viewport; a card opened while browsing claims the hold and dismiss jumps to latest; `SentenceSplitter` now swallows real boundaries after "no.", "etc.", "May."; repeated Translate while Loading can overwrite success with an error.
- `FreeWebTranslator` ignores the `CancellationToken` it is given; both `HttpClient`s are `IDisposable` but never disposed.
- Leftovers from the width-cache change: `MeasureEntryHeight` still measures the bold speaker prefix at Normal weight.
- The new card scroll resets to the top on any card rebuild (new line flips the "earlier" tag, translation status changes).

## Findings

### [High]

None.

### [Medium]

1. **Card action chips are clickable outside the masked card viewport** — `src/DiscoStudy.Plugin/StudyPanelBehaviour.cs:2784-2818` (called at `:2580`).
   Buttons live under `_cardContent` inside the `RectMask2D` `CardViewport`, but `RectangleContainsScreenPoint` ignores masks and `_cardScroll`. Once a tall card scrolls, the chips move above/below the visible card; they still hover-highlight and consume clicks, and because `UpdateCardButtons` runs before the pill/chip tests and returns `true` on click, an invisible chip can swallow a transcript word click at the same screen position. Fix: compute `overCard` before button hit-testing, require the pointer inside `_cardViewportRect`, and only count the intersection of each button rect with the viewport (also bail out while `_dragList >= 0`).

2. **A card opened while already browsing is treated as holding the view; dismissing jumps to latest and drops unseen** — `src/DiscoStudy.Core/StudyReducer.cs:110-123` (`cardHeld: true` at `:120`), `:185-203`.
   `CardShown` sets `cardHeld` unconditionally. Reader scrolls up (`Follow=false, CardHeld=false, Unseen>0`), opens a card from an old line, closes it: `CardDismissed` sees `resumeFollow = CardHeld == true`, sets `Follow=true, Unseen=0`, and the view (`StudyPanelBehaviour.cs:1339-1342`, `:1284-1287`) snaps to the bottom. Reading position and unseen count are lost. Tests only cover opening while following and scrolling by hand after opening. Fix: `cardHeld: state.Follow` in `CardShown` (only a view at the bottom can be held), plus a reducer test.

3. **`SentenceSplitter` over-suppresses: "no.", "etc.", "May." at a sentence end no longer split** — `src/DiscoStudy.Core/SentenceSplitter.cs:31`, `:120-145`.
   `IsAbbreviation` suppresses any period whose preceding word is in the list or a single letter, regardless of what follows. `No. I won't.`, `... etc. Then ...`, `It was late May. The ...` each come back as one sentence, so the S-key card shows the wrong sentence and cycling is off; "No." and month names are common in dialogue. Fix: split the list into always-join (Mr/Mrs/Ms/Dr/St/Prof/Rev/Gen/Col/Capt/Lt/Sgt/Hon/Pres/Jr/Sr/vs/Mt/Ft/Ave/Blvd/Rd, initials) and weak ones (etc/e.g./i.e./no/inc/ltd/co/est/fig/vol/misc/months); suppress weak ones only when the next non-space char is a digit or lowercase, so `No. 5` and `Jan. 5` join but `No. Then` splits. Add tests.

4. **Translate chip stays active while translation is Loading; duplicate requests share one `LookupId`** — `src/DiscoStudy.Core/StudyStore.cs:699-720`; `StudyPanelBehaviour.cs:1869-1875`, `:1999-2005`.
   The offline/default branch draws the chips on every rebuild, including when `TranslationStatus == Loading`, and `ExecuteTranslate` has no Loading guard (only the T key is guarded at `:2775`). A second click starts a second request under the same `lookupId`; whichever finishes last wins, so a late failure overwrites a shown translation with an error. Fix: return early in `ExecuteTranslate` when `card.TranslationStatus == LlmStatus.Loading` (or give each translation request a generation), and render the chip disabled/omitted while Loading. The view currently rebuilds and resets card scroll on each status change too (see 8).

### [Low]

5. **`FreeWebTranslator.TranslateAsync` ignores its `CancellationToken`** — `src/DiscoStudy.Core/FreeWebTranslator.cs:109-137` (`GetStringAsync(url)` at `:128`).
   Superseded or closed-panel requests cannot be cancelled, and a caller cancellation would be caught as `TaskCanceledException` and reported as "timed out". Fix: `GetStringAsync(url, cancellationToken)`; catch `OperationCanceledException` when `cancellationToken.IsCancellationRequested` and rethrow instead of wrapping; optionally pass a per-lookup CTS from `StudyStore` (`:742`) cancelled on dismiss/close.

6. **"does" resolves to "doe" when the dictionary has no exception rows** — `src/DiscoStudy.Core/WordForms.cs:97-105`.
   `-s` before `-es` yields `does, doe, do`; `Find`/the lemma loop stop at the first candidate with senses and "doe" is a noun. With the shipped WordNet (verb.exc "does do") `ExpandCandidates` inserts "do" right after "does", so it works today, but the test dictionary has no exceptions and the new tests only assert `Contains`. Fix: a small explicit irregular map (`does→do`, `goes→go`) applied before morphological candidates, and a test with a dictionary containing both "doe" and "do" asserting lemma/senses "do".

7. **`MeasureEntryHeight` still measures the speaker prefix at Normal weight** — `StudyPanelBehaviour.cs:2312` vs `:2510-2514`.
   Now that widths are style-keyed, the bold prefix rendered by `BuildEntryView` is wider than the height estimate assumes; a long speaker name can wrap a token in rendering but not in the height math, overlapping the next entry. Fix: use the same `prefixStyle` in both.

8. **Card scroll resets to top on any card rebuild** — `StudyPanelBehaviour.cs:1372-1381` (with `:1351-1364`).
   `SetCardContentHeight` resets `_cardScroll = 0`. A rebuild happens whenever `earlier` flips (a new line arrives while you read a tall sentence card) or a translation status changes, so a scrolled reader is thrown back to the top. Fix: keep `_cardScroll` across rebuilds of the same card and let `ApplyCardBounds` clamp it; reset only when a different card opens.

9. **"Explain grammar" from a word in a multi-sentence line always opens sentence 0** — `StudyStore.cs:760-764`, `:643-654`.
   The word card only forwards the line; `ExecuteSentenceRequested` starts at index 0. If the tapped word is in sentence 2, the grammar card describes sentence 1. Fix: locate the word's offset in `line.Text` among the split sentence spans and start at that index (extend the intent with an optional index).

10. **Cached answers are unreachable when `explainer == null`** — `StudyStore.cs:598-616`, `:662-681`.
    Both paths return before `cache.TryGet` when the explainer is null. The plugin always passes one, so impact is small, but the cache check should come before the explainer check.

11. **Cache write is delete-then-move** — `ExplanationCache.cs:88-95`, `SentenceCache.cs:90-97`.
    A reader in the gap misses; a concurrent writer's `File.Move` throws (destination exists), is swallowed, and its entry is dropped. Fix: `File.Move(temp, path, overwrite: true)` (or `File.Replace`) and keep the `finally` cleanup. Orphaned pre-version files are acceptable (old prompt answers should not be served); they just accumulate — optionally sweep files not matching the current key scheme at startup.

12. **Learner level is raw in the cache key but trimmed/defaulted in the word prompt** — `StudyStore.cs:607`, `:671`; `StudyPrompts.cs:14` vs `:28-32`.
    `" B1 "` and `"B1"` produce the same prompt but separate entries; a blank level produces "at  level" in `SystemSentence`. Fix: normalize once (trim, default "B1") and use it for prompts and keys.

13. **`FreeWebTranslator` input/language limits** — `FreeWebTranslator.cs:104-106`, `:117-123`.
    Unknown language names fall back to their first two letters (`"Chinese (Simplified)" → "ch"`); the English shortcut only matches the literal "English" so target `"en"` makes a pointless request; long dialogue lines are put in the GET query (several hundred chars of escaped text can hit the endpoint's URL limit and return 414/400). Fix: compare `LanguageCode(target) == "en"`; cap/chunk or POST the text and surface a clear error.

14. **Owned `HttpClient`s are never disposed** — `Plugin.cs:127-134`.
    `OpenAiCompatibleClient` and `FreeWebTranslator` each own an `HttpClient` and implement `IDisposable`, but nothing disposes them (no unload hook). Low impact for a process-lifetime plugin. Each UI rebuild also creates new sprites/textures (strip, icon, panel) without destroying the old ones; fix both in `Unload`/`OnDestroy`.

### [Nit]

15. **Dead constants** — `StudyPanelBehaviour.cs:47`, `:55-64`: `CardDividerBottom`, `CardWordBottom`, `WordNetBottom`, `WordNetHeight`, `LlmBottom`, `LlmHeight`, `WordNetTopBottom`, `WordNetMaxHeight`, `WordNetLlmGap`, `StatusBottom` are unreferenced; `RepliesBottom` is overwritten by `ApplyBottomLayout`. Delete.
16. **Pill text loses its gold colour after the first hover** — `:705` creates it Gold, `:2592` sets `TextColor` on hover-out. Use `GoldColor`.
17. **Per-frame `GetComponent`** — `:2603` calls `_cardMoreGo.GetComponent<RectTransform>()` every frame while the cue shows; cache the rect at build.
18. **Misleading test name** — `tests/DiscoStudy.Core.Tests/TranslationTests.cs:65` says gtx; the call uses `dict-chrome-ex`.
19. **Redundant condition** — `OpenAiCompatibleClient.cs:70`: `IsEmpty && string.IsNullOrEmpty(Translation)` (IsEmpty already includes Translation).
20. **Digit-start boundary** — `SentenceSplitter.cs:149`: `IsSentenceStart` accepts digits, so `in 3. 5` splits; rare.

## Test gaps

- No test that a `TranslationUpdated`/`SentenceUpdated` for an old `LookupId` is ignored after dismiss or a new card (the reducer check looks right, but it is untested for translations), nor two `TranslateTapped` while Loading.
- No reducer test for opening a card while browsing then dismissing (finding 2), and `CountAppended`'s overlap test matches on `ConversationId + Seq` only, so an in-conversation reset that reuses the old last `Seq` undercounts (not tested).
- `SentenceSplitter`: no cases for `No.`, `etc.`, `May.` at sentence end, `U.S.`, lowercase continuations, or `3. 5`.
- `WordForms`: no test that `does`/`goes`/`this`/`series`/`news`/`lens` hit the intended lemma/senses against a dictionary containing the collision words (`doe`, `new`, `lens`).
- `FreeWebTranslator`: no cancellation, timeout, non-2xx (stub always returns 200), long-input, unknown-language or `en → "en"` tests.
- Cache: no `TryGet` racing `Set`, and no key test for whitespace/blank learner level.
- Plugin layout has no tests: card max-height/scroll clamp/cue visibility, hit-testing versus the mask, phrase heading wrap and HUD visibility are all view code; `ApplyCardBounds`/`ScrollCardBy` math could move to Core and be tested.

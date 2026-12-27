# Code review — Disco Study (HEAD `703a338`)

Reviewed the committed tree (`git archive HEAD`); uncommitted working-tree edits were ignored. Core tests pass (86/86). Items marked *(verified)* were reproduced against `DiscoStudy.Core` in a scratch console project. The plugin was not compiled (it needs the local BepInEx interop assemblies).

## Summary

- Core MVI + `LookupId` invalidation are sound in the common path. Gaps: LLM calls ignore the cancellation seam, `CountAppended` breaks after an in-conversation reset, `FollowLatest` leaves `CardHeld` set, WordNet/sentence heuristics mis-resolve common words.
- Worst view defects: a tall card (or long reply list) overflows the panel and covers the replies; dismissing a card while browsing never re-lays out the transcript.
- Churn: every new line rebuilds the unchanged reply block (one `Text` per token); the whole transcript is destroyed/recreated on every `Render` while following and every wheel notch.
- Hit-testing ignores the viewport mask; width measurement ignores bold; cache writes race and a non-object JSON root can throw.
- Tests cover Core flows well; the plugin has none. `docs/architecture.md` and `docs/mvi.md` have drifted from the code.

## Findings

### [High]

1. **Card layout has no clamp and no mask — card covers replies and leaves the panel** — `src/DiscoStudy.Plugin/StudyPanelBehaviour.cs:2004-2021`, card root unmasked at `:501-514`, `RebuildSentenceCard` `:1368`.
   The `else` branch sets `_viewportTop = 16 + _cardHeight + 16` and `cardBottom = panelHeight - (16 + _cardHeight)` unconstrained. A long sentence/word card (500–700 px: quote, gist, clauses, grammar, notice, tone, translation) plus a 3–6 option reply block makes the viewport height negative (transcript stops rendering) and `cardBottom` fall below the replies top; the card has no `RectMask2D`, so it is drawn over the replies and, if taller than the panel, over the HUD. Fix: clamp `_cardHeight` to `panelHeight - ViewportTopOffset - bottomOffset - CardLogGap - minViewport` and put the card body in a masked/scrollable container.

2. **Dismissing a card while browsing never restores the viewport** — `StudyPanelBehaviour.cs:1151-1157` (with `:1127-1130`).
   `RenderCard` sets `_cardHeight = 0`, `_viewportTop = 16` and returns without setting `_transcriptDirty` or calling `ApplyBottomLayout`. If the card was opened while browsing (`CardHeld == false`), dismissing keeps `Follow == false`, so `Render` skips `RebuildTranscript`; `_viewportRect.offsetMax` keeps the old `-_viewportTop`, leaving a dead gap and stale scroll bounds until the next scroll or line. Fix: set `_transcriptDirty = true` and call `ApplyBottomLayout()` on close.

3. **Every capture update rebuilds the unchanged reply list** — `src/DiscoStudy.Core/StudyReducer.cs:59-69`, `StudyStore.cs:462-478`, `StudyPanelBehaviour.cs:1100-1105`, `:1762-1850`.
   `ExecuteCaptureChanged` sends a fresh `Options` copy and the reducer stores it even when `optionsChanged == false`; the view compares `_renderedOptions` by reference, resets `_hovered` and calls `RebuildReplies`, which destroys/recreates one `Text` per reply token. Every spoken line rebuilds unchanged replies (hover flicker, in-progress drag cancelled at `:1774-1776`). *(verified.)* Fix: keep `state.Options` when `SameOptions`; compare contents in the view; consider one wrapped `Text` per option.

### [Medium]

4. **`-es` candidate tried before `-s` → wrong lemma and wrong senses** — `src/DiscoStudy.Core/WordForms.cs:84-103`.
   `Find` stops at the first candidate with senses, so `notes` → `not`, `uses` → `us`, `cares` → `car`, `sites` → `sit`, `planes` → `plan`. *(verified.)* The card headlines `notes → not` and shows the wrong WordNet senses. Fix: add the `-s` stem before `-es` (rank exact > exception > `-s` > `-es`) and add tests.

5. **No `-ier`/`-iest` → `y` rule** — `WordForms.cs:128-143`.
   `happier`, `easier`, `happiest` produce only `happie`/`happi` and find no lemma. *(verified.)* Fix: `EndsWith("ier")` → `stem[..^3] + "y"`, same for `iest`, before the generic `-er`/`-est` guesses.

6. **Sentence splitter splits abbreviations and decimals** — `src/DiscoStudy.Core/SentenceSplitter.cs:49-59,112-115`.
   `"Mr. Smith went home. It cost 3.5 reál. Dr. Kim agreed."` → `Mr.` / `Smith went home.` / `It cost 3.` / `5 reál.` / `Dr.` / `Kim agreed.` *(verified.)* Sentence cards then show fragments and S-cycling is confusing. Fix: no boundary after a known abbreviation (`Mr`, `Mrs`, `Ms`, `Dr`, `St`, `vs`, initials) or when a digit follows `.` directly.

7. **Learner level is hardcoded for word cards and missing from cache keys** — `src/DiscoStudy.Core/StudyPrompts.cs:18,50-57`, `ExplanationCache.cs:23-25`, `SentenceCache.cs:23-26`.
   The word system prompt always says "simple B1 English" while `User()` sends `LearnerLevel`; both cache keys omit `LearnerLevel` (and a prompt version), so changing it serves stale cards. `docs/ux/learning-process.md:14` already flags this. Fix: pass `learnerLevel` into `System(...)` and include it in both `BuildKey`s.

8. **Disabling the logging probe disables dialogue capture** — `src/DiscoStudy.Plugin/SubtitleProbe.cs:100,178` (calls at `:110,190`).
   `DialogueCapture.Set` sits behind `Plugin.ProbeEnabled.Value`, described as "log the current dialogue line". Turning it off silently leaves the panel with no transcript and no line. Fix: always call `DialogueCapture.Set`; gate only the logging.

9. **Chip hit-testing ignores the viewport mask** — `StudyPanelBehaviour.cs:2202-2223` vs `:2062-2075`.
   Entries are built ±40 px (`EntryBuffer`) beyond the viewport with real `RectTransform`s, and `RectangleContainsScreenPoint` ignores `RectMask2D`. A clipped transcript chip under the replies (or under the card's bottom edge) wins over the reply chip because `tHover` is tested first. Fix: require the pointer inside `_viewportRect` before testing `_tChips` (and the pill).

10. **Width cache ignores font style** — `StudyPanelBehaviour.cs:1889-1902`, bold users at `:2115-2118` (prefix) and `:1313-1324`, `:1530-1534`.
    `_tokenWidths` is keyed `fontSize|text` and `_measureText` is always `FontStyle.Normal`, while the speaker prefix and GIST/heading blocks render Bold (wider). Wrapped card blocks can exceed `ContentWidth` and the first transcript word overlaps the bold prefix tail. Fix: include `FontStyle` in the key and set `_measureText.fontStyle`.

11. **Reply options are keyed by `destinationEntry`** — `src/DiscoStudy.Plugin/DialogueCapture.cs:153-156` (with `DialogueTranscript.cs:110-135`).
    Two replies leading to the same node (common in Dialogue System) share `DialogueLine.Key`: the explanation cache returns the other reply's card, "same word dismiss" and highlight checks conflate them, and the second line is dropped as `Duplicate` by transcript dedupe. Fix: key options by the response entry's own id (verify what the spoken "You" line reports) or a separate namespace.

12. **`CountAppended` returns 0 after a reset inside the same conversation** — `StudyReducer.cs:254-285`.
    After `DialogueTranscript.Reset()` (teardown rebuild, `StudyPanelBehaviour.cs:241`) `Seq` restarts at 1 while the store still holds the old transcript of the same conversation; every new entry has `Seq <= last.Seq`, so `Unseen` stays 0. *(verified.)* Fix: if no entry in `next` matches `previous[^1].Seq` (same `ConversationId`), return `next.Count`, or carry a transcript generation counter.

13. **LLM tasks are fire-and-forget with no cancellation** — `StudyStore.cs:556,621,635-660`, `OpenAiCompatibleClient.cs:116-128`.
    `IExplainer`'s `CancellationToken` is never used; after Close, a newer lookup or `Dispose`, the HTTP request still runs up to 40 s (holding the socket) and still writes the cache. `TaskCanceledException` is always reported as "timed out", so caller cancellation would be mislabelled too. Fix: one CTS per lookup, cancelled on supersession/Close/Dispose; rethrow when the caller token is cancelled.

14. **Full transcript rebuild on every state change and every scroll step** — `StudyPanelBehaviour.cs:1127-1130`, `:1964-1968`, `:2105-2172`, `:2398`.
    `Render` rebuilds while `Follow` is true (every LLM update, card change, new line) and `ScrollTo` per wheel notch; each rebuild destroys/recreates every visible token `Text` (hundreds of GameObjects, `Tokenize` of all 60 entries) with no pooling — GC hitches in dialogue and scrolling. Fix: rebuild only when `_transcriptDirty`; pool token `Text`s; append incrementally for a new last entry.

### [Low]

15. **Drag-select dies on any rebuild; phrase card never highlights its words** — `StudyPanelBehaviour.cs:1774-1776,1969-1971` and `:1730-1758,2373`.
    Any rebuild between press and release (every new line triggers `RebuildReplies`, #3) clears `_dragList`, cancelling the gesture. A phrase card sets `card.Word` to the whole phrase, which no chip equals, so nothing turns gold; and `phrase.IndexOf(' ') < 0` treats a selection separated by `\n`/`\t` as a plain click. Fix: defer rebuilds while `_dragList >= 0`; highlight chips inside the card's span; test for multiple words instead of a space.

16. **Dead constants and stale comments** — `StudyPanelBehaviour.cs:47,55-64,67`, comments `:1871-1886,2000`.
    `CardDividerBottom`…`StatusBottom` are unused; `RepliesBottom` is overwritten by `ApplyBottomLayout` (`RepliesBottomNoCard = 64`); `MaxSensesShown` duplicates `StudyFormat.MaxSensesShown`; the "222 px" comments no longer match the 64 px layout. Delete/derive from `StudyFormat`.

17. **Dead production code** — `StudyFormat.cs:106-123` (`Status`, still "Offline: WordNet only", tests only), `SentenceSplitter.cs:80-110` (`CountWords`/`IsSentenceLike`, tests only), `StudyState.cs:270` (`CardFromEarlierLine`, duplicated by the view's `IsCardFromEarlierLine`).

18. **Cache write race and uncaught non-object JSON root** — `ExplanationCache.cs:56,72-81`, `SentenceCache.cs:62,81-90`.
    `Set` uses a shared `path + ".tmp"` and delete-then-move; two concurrent lookups for one key can collide on the temp file and lose the entry (IO errors are swallowed). `TryGet` catches only `IOException`/`JsonException`/`UnauthorizedAccessException`; a cache file whose root is an array/primitive throws `InvalidOperationException` from `root.TryGetProperty`, escaping `ExecuteWordTapped` → `Dispatch` into `Update`. Fix: GUID temp name + overwrite move; check `root.ValueKind == JsonValueKind.Object`.

19. **Static canvas and generated textures leak** — `StudyPanelBehaviour.cs:210-215,346-372,652,1213,2493`.
    `OnDestroy` does not destroy the static `DontDestroyOnLoad` canvas (orphaned HUD button if the behaviour is destroyed). Each `Build` creates new `Texture2D`/`Sprite`s (320×640 panel, icon, rounded) and only destroys the old canvas, never the textures; `BuildPanelSprite`'s 204k-pixel fractal also runs on the main thread at load. Fix: destroy sprites/textures on destroy/rebuild; build the panel sprite once per process.

20. **`CreateFont` accepts a font the comments say is glyphless** — `StudyPanelBehaviour.cs:901-925`, `_serifFont` `:138,2115`.
    Any non-null result from `CreateDynamicFontFromOSFont` is used, although the comment and `docs/architecture.md:175-178,230-231` say OS fonts come back with no glyphs (all text would be invisible). `_serifFont` is always false (dead ternary). Fix: use the built-in Arial directly or validate with `font.HasCharacter('A')`; drop `_serifFont`.

21. **`FollowLatest` keeps `CardHeld = true`** — `StudyReducer.cs:90-106`.
    After jumping to the latest entry while a card holds the view, state says `Follow == true && CardHeld == true`, breaking the "card holds the view" invariant used by dismiss-resumes-follow. Fix: pass `cardHeld: false` when following resumes.

22. **Store lock covers executors, reducers and inline observers** — `Mvi/Store.cs:108-125,193-257`.
    `Observe`/`Publish`/`Drain` invoke `_post` while holding `_gate`; the plugin's main-thread `Post` runs `Render` inline under that lock, and `ExecuteWordTapped` does cache reads and WordNet lookups inside it. An exception from an inline observer unwinds `Drain` (queued events wait for the next `Dispatch`/`Send`), and a subscription disposed after a callback was queued still receives it. Fix: snapshot observers under the lock, invoke after release, guard each callback. Also `DialogueTranscript.cs:88` returns the live internal list.

23. **Minor nits** — `SentenceExplanation.cs:43` (`IsEmpty` ignores `Tone`/`Notice`, so a tone-only answer throws "empty answer"); `OpenAiCompatibleClient.cs:70` (redundant `IsEmpty && Translation == ""`); `Plugin.cs:131` (`OpenAiCompatibleClient` never disposed; no `Unload`); `DialogueCapture.cs:175-179` (`SetOptions` dedupe ignores `ConversationId`).

24. **Docs drift** — `docs/architecture.md:46` ("main-thread queue in the plugin": it runs inline, queues only off-thread), `:140-143` ("anchored bottom-right", "full-screen dim image has raycastTarget on"), `:147` (newest "30/42", code 26/34 and 22/28), `:159-162,168-175` (card "ON TOP of the log", replies "222 px above the bottom": code puts the card above the log, lifts the panel 292 px, replies at 64), `:196` ("clickable hint" removed); `docs/mvi.md:13` (intents lack `SentenceRequested`, `BrowseStarted`, `FollowLatest`, `DismissCard`), `:82-84` (`Render` no longer formats via `StudyFormat`, does not rebuild "only when line/options change").

## Test gaps

- **Plugin view (none tested):** card clamp/overflow, viewport after dismissal, hit regions vs. the mask, wrapping, key gating, drag-select. Extract the pure layout math into Core so it can be unit-tested.
- **Store/reducer:** dismiss while browsing, `FollowLatest` + `CardHeld`, `Options` retention, `CountAppended` after reset, `Dispose`/`Close` with an in-flight explainer and real cancellation, out-of-order completions through a real `post` queue.
- **Parsing/cache:** `notes`/`uses`/`happier`, `"Mr."`, `"3.5"`, `"p.m."`, `SentenceCache` round-trip/corrupt JSON, cache root not an object, concurrent `Set`, tone-only `SentenceExplanation`, `LlmExplanation` non-object JSON, client timeout/cancellation and array-form `content`.

# Code review 3 — Disco Study (HEAD `d6b8dff`, parent `21d66ae`)

Read-only review of the mouse-first controls and the letterboxed-viewport / width-scaler change; the game was not run. Line numbers match `d6b8dff`; while this review ran, commit `868cf1c` landed a one-line follow-up (`HudIconCenterBottom` 43.5 → 40 at `StudyPanelBehaviour.cs:74`), which only shifts the icon and leaves the findings below unchanged.

## Summary

- The width-matched `CanvasScaler` (1785.6 reference, match 0) and the `GameView` rect math are correct: `ix / scale` converts camera pixels to canvas units, and at 2940x1912 / 1600x1200 the panel and HUD constants stay proportional to the game's strip.
- One [High]: when a tall card takes the whole panel (`_cardCoversReplies`), the footer "✦ Next sentence" button stays active **under** the card. It is invisible but still hit-tested, so clicking plain card text near the bottom silently opens/cycles a sentence card.
- Three [Medium]: a viewport change marks the transcript dirty but never re-renders until the next store dispatch; the `_vp*` cache survives `Build()` so a rebuilt `GameView` stays at its default 1785.6x1080; the viewport source prefers an unvalidated `Camera.main` and the HUD-canvas fallback is a no-op for ScreenSpaceOverlay.
- Lower items: the new `×` can collide with a long word heading / base pill, the jump pill overlays the card body in full-panel mode, and there is doc/comment drift (dead `CardMinLogViewport`, old HUD numbers, card-layout paragraph in `docs/architecture.md`).
- No unit-test coverage exists for any of the new layout/input logic; the geometry helpers (`EffectiveRepliesBottom`, full-panel branch) are pure functions that could be extracted and tested.

## Findings

### [High]

1. **Footer sentence button is hidden under a full-panel card but still receives clicks** — `src/DiscoStudy.Plugin/StudyPanelBehaviour.cs:2656-2669` (`ApplyBottomLayout`), `:3016-3031` (hit test), `:2817-2833` (full-panel branch).
   `showBtn` only checks `btnY >= 2f`; it ignores `_cardCoversReplies`. The button (y 30..56 on a 64-unit bottom gap) is created before `_cardRoot` (`:700-707` vs `:738-748`), so the card backdrop and content draw over it. In the full-panel branch the card bottom is `panelHeight - 16 - _cardHeight` (down to 8), so any card taller than `panelHeight - 72` covers the button. On ultrawide (2560x1080 → panel ≈ 461 units) `aboveOnly < 240` for typical reply lists, so most real cards take this path. `UpdatePointerAndKeys` then calls `RequestSentence(state)` on a click that visually landed on card text (or, worse, was aimed at the `next ›` chip after it scrolled away): a word card is replaced by a sentence card, a sentence card cycles. Fix: in `ApplyBottomLayout`, `showBtn = btnY >= 2f && !_cardCoversReplies`; and in the pointer handler also require `!_cardCoversReplies` (or `!_cardVisible || !RectTransformUtility.RectangleContainsScreenPoint(_cardViewportRect, mouse, null)`). While covered, keep cycling available via the in-card chip, and consider pinning that chip outside `_cardContent` (it currently scrolls with the content, `:2110`).

### [Medium]

2. **Viewport / resolution change sets `_transcriptDirty` but never re-renders** — `StudyPanelBehaviour.cs:443-446`, `:267-275`, `:1479-1548`.
   `UpdateGameViewport` resizes `GameView`, so `_panelRect.rect.height` changes immediately, but replies position, viewport offsets, card bounds, pill and footer button are only recomputed in `ApplyBottomLayout` / `RebuildTranscript`, which run from `Render` — driven only by store dispatches. After a fullscreen toggle or Settings resolution change in an idle dialogue the panel keeps the old offsets (replies/footer clipped or floating, card mis-sized) until the next captured line or option change. Fix: record `_viewportChanged = true` in `UpdateGameViewport` and consume it in `Update` right after the `_built` / `_root` / `_store` guards (`Render(_store.State)`), or call `Render` directly there.

3. **`_vp*` cache survives `Build()`; a rebuilt `GameView` keeps the default 1785.6x1080** — `StudyPanelBehaviour.cs:578-586`, `:906`, `:434-437`, `:282-299`.
   On the "UI was lost; rebuilding" path `Build()` destroys the old canvas, creates a new `GameView` sized `(1785.6, 1080)` at `(0, 0)`, then calls `UpdateGameViewport()`. `_vpX/_vpY/_vpW/_vpH` still hold the previous values, the pixel rect matches, and the method returns early — the new view rect is never corrected until the viewport itself changes. On a letterboxed display the panel and HUD button are then shifted/mis-sized (e.g. 1838 px tall view laid out as 1080 units). The cache also omits `scale` (`:434`), so a `CanvasScaler` scale change with an identical pixel rect is ignored. Fix: reset `_vpX = _vpY = _vpW = _vpH = -1` at the start of `Build()` (or store `_vpScale` and include it in the comparison).

4. **Viewport source: `Camera.main` wins unvalidated, HUD-canvas fallback is ineffective for overlay** — `StudyPanelBehaviour.cs:387-423`.
   The HUD canvas rect is only consulted when `Camera.main == null`. Any enabled camera tagged `MainCamera` that is not the letterboxed world camera (a render-to-texture camera gives its target size; another scene camera gives full screen) produces a wrong `GameView`. Conversely, when `Camera.main` is null (loading, menu, world camera untagged) the fallback reads `gameCanvas.pixelRect`, which for a ScreenSpaceOverlay canvas is always the full screen, so the UI returns to the black bars. `HudMenuController.Current` + `GetComponentInParent<Canvas>()` also run on every poll even when the camera already answered. Fix: prefer the active game HUD canvas when it is not overlay (`renderMode != ScreenSpaceOverlay`), then `Camera.main` only if `targetTexture == null` and `pixelRect` lies within `Screen` bounds; move the `HudMenuController` lookup into the fallback branch.

### [Low]

5. **Card `×` overlaps long word headings and the base-form pill** — `StudyPanelBehaviour.cs:882-883` (`×` at x = ContentWidth-26..ContentWidth-2, top 2..26), `:2279-2290`.
   Phrase headings were narrowed to `ContentWidth - 32` and the earlier tag to `ContentWidth - 30`, but the single-word heading is still `headingWidth + 4` with `Overflow`, and the `base:` pill starts at `headingWidth + 8` at the same top row. A long 26-bold word (or a long lemma pill) renders under the button. Fix: wrap the heading at `ContentWidth - 32f` like phrases, or shift the heading row's right edge / skip the pill when it would cross `ContentWidth - 32f`.

6. **Jump pill sits over the card body in full-panel mode** — `StudyPanelBehaviour.cs:2841-2845`.
   With `_cardCoversReplies`, `pillTop = panelHeight - 42` puts the pill directly under the `×`, on top of the card's right side (first content rows, and scrolled text beneath it), and it is drawn above `_cardRoot` because it is created later (`:902`). It is only shown while browsing, but that is exactly when a reader has a card open on an old line. Fix: hide the pill while `_cardVisible && _cardCoversReplies`, or place it inside the card bottom edge above the `▾ more` cue.

### [Nit]

7. **Dead constant and stale comments** — `CardMinLogViewport` (`:56`) is unused after the full-panel branch; the comment at `:63-65` still cites "strip top ~105 units, bottom ~23 units"; `ApplyBottomLayout` has two stacked `<summary>` blocks (`:2624-2633`).

8. **Docs drift** — `docs/architecture.md:238-247` still states `ApplyCardBounds` caps at `… - CardMinLogViewport (72)` and that "the card never covers the replies or the HUD", and that offline cards show "muted chips"; the code now has the `CardFullPanelBelow` path and hides Translate while loading. `UpdateGameViewport`'s own doc (`:359-363`) lists canvas first, code prefers the camera. `architecture.md:158` still says icon centre `43.5`, but `868cf1c` moved it to `40` (`:74`).

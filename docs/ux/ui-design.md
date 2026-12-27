# In-Game Study Panel — UI/UX Design

Design for the runtime Unity UI panel: ScreenSpaceOverlay (sorting 32000), 1920×1080 reference (CanvasScaler 0.5), legacy `Text` with built-in dynamic Arial, no game assets. Values are reference px; a 1470×956 MacBook window scales by ≈0.82. “Russian” below means the configured target language.

## 1. Principles

1. **Flow first.** `H` is a deliberate pause: one key to open, one click to read. Context first, card only after choosing a word.
2. **Two-step disclosure.** Glance = context pane alone. Study = card beside it. In the card: dictionary → simple English → your language on demand.
3. **Never cover the word being studied.** The card sits beside the line, not on it. Hover only highlights; click/Enter commits.
4. **Reading beats decoration.** Hairline rules, one accent per meaning, brand chrome at 16 px instead of the largest element on screen.
5. **Block always, dim once.** Every click while open must hit our raycaster. Dim 50% behind the panes because the panel is modal: it duplicates and covers the game's dialogue, so a half-lit world would invite dead clicks. Never dim more, pulse the scrim, or dim a passive hint; closed means zero footprint.
6. **Every pointer action has a keyboard path**, and no state relies on motion or colour alone.

| Situation | Block pointer | Dim | Why |
|---|---|---|---|
| Closed | No | No | Game owns all input |
| Context open | Yes | 50% | Study mode; clicks must not pick a game reply |
| Card open | Yes | 50% | Same scrim; no second dim pulse |
| Card on hover | — | — | Not used; hover only highlights, never calls the LLM |

Disco's dialogue sits in a dark right-third column with cream serif text and orange replies (sampled ≈`#D8431E`); Settings add a white selected bar and text-size slider. Yomitan and Lookupper feel instant because lookup stays on the text, but their popups occlude neighbours and rely on selectable/OCR text; Yomitan disables Anki export when unavailable, and LingQ imports pages into its reader. We cannot read rendered game text, so we re-present the line as chips in a calm, distinct surface. WCAG 2.2: 4.5:1 contrast, ≥24×24 targets, visible focus, reduced motion.

## 2. Layout

| Option | Strength | Verdict |
|---|---|---|
| Monolith 880×1010 | Word and card together | Hides dialogue before choice; empty card wastes half; fixed boxes overflow dividers |
| Bottom strip | Subtle | Fights game HUD; 3-line lines, 5 replies, a card never fit 250 px |
| Floating card | Spatially attached | Covers neighbours, clips at edges, jumps, too narrow for long target text |
| Collapsible pane | Saves height | Hides context when the card needs it; fiddly accordion state |
| **Split study dock** | **Context where game dialogue was; card beside it; no overlap** | **Chosen: glance 560 px, deep dive two panes** |

### Primary layout: two-step split study dock

`H` opens the **context pane** top-right. Choosing a word opens the **card pane** to its left. Together 1,192 px wide, leaving 720 px of world; context alone leaves 1,336 px clear. **Above the fold, no scroll:** on open, header + up to 3 NPC lines + replies (five 3-line replies fit) + key hints; in the card, headword + WordNet + Simple English + Russian row + actions + status. Overflow scrolls.

```text
  CARD 600 × auto (max 944)                 CONTEXT 560 × auto (max 944)
  x 720–1320, top 24                        x 1336–1896, top 24
┌─────────────────────────────────┐  ┌───────────────────────────────────┐
│ WORD                         ×  │  │ DISCO STUDY              H close  │
│ inordinate                      │  │ KIM KITSURAGI                     │
│ base form: inordinate           │  │ An inordinate amount of time      │
│                                 │  │ passes. It is utterly void of     │
│ WORDNET            dictionary   │  │ struggle. No ex-wives are         │
│ 1. (adj) exceeding reasonable…  │  │ contained within it.              │
│ 2. (adj) not regulated…         │  │ ───────────────────────────────── │
│ ─────────────────────────────── │  │ YOUR REPLIES · 4                  │
│ IN SIMPLE ENGLISH               │  │ 1. "Yes, the police. I'm aware…"  │
│ An extremely large amount of    │  │ 2. "What interviews?"             │
│ time passes. It is completely…  │  │ 3. "I have. Yes."                 │
│ ─────────────────────────────── │  │ 4. "I haven't."                   │
│ IN RUSSIAN             T  show  │  │                                   │
│                                 │  │ ───────────────────────────────── │
│ S Save                  ⌘C Copy │  │ ← → word · Enter look up · H close│
│ ● Model answer                  │  │                                   │
└─────────────────────────────────┘  └───────────────────────────────────┘
      ↑ body scrolls if needed                ↑ replaces game dialogue area
```

| Item | Specification |
|---|---|
| Space | Outer 24; gap 16; padding 28 context / 32 card; scale 4–32; square corners |
| Context pane | 560 wide, content 504; top 24, right 24; hugs content, max 944: header 44 → speaker 22 → line rows 42 → 16 → rule 1 → 16 → label 22 → 8 → replies (38 per text line, 8 between, 30 px number gutter, hanging indent 30) → 12 → key hints 28 → pad 20 |
| Card pane | 600 wide, content 536; height 240–944; 3 px gold left edge; hidden in Idle: header 36 (WORD + 36×36 ×) → headword 44 → base form 28 → 14 → WordNet → 16 → rule → 14 → Simple English → 16 → rule → 14 → Russian row → actions 44 → status 24 |
| Typography | Eyebrows 16/22 bold CAPS (`#63B8B2` sections, `#B4BCC7` brand, `#F2EBDD` speaker); line 30/42 `#F2EBDD`; replies 26/38, numerals `#F27045`; headword 36/44 bold; base form 20/28 `#E8C36A`; body 24/35 `#E8E2D6`; buttons 18/24 bold; hints 16/22; status 17/24 `#B4BCC7` |
| Line length | Line ≈32–34 chars (the 115-char sample wraps to 3 lines at 504 px); replies ≈36–38; card ≈42–45, paragraphs ≤536 px |

- **Replies 1–5:** one list, numbers 1..n, `YOUR REPLIES · n`. Five single-line replies cost 222 px; a 3-line line leaves 617 px, enough for five 3-line replies. Beyond that only the reply list scrolls; header, line and hints stay pinned. No truncation. Zero replies: hide label and space, show “No reply choices on screen.” Zero line: placeholder only.
- **Long lines:** 3 lines = 126 px; grow to 5 lines (210 px), then scroll in the line block; never overlap the divider. **Long words:** shrink an overwide token by 2 px steps to 22 px, then break inside it; same in replies/card.
- **Scripts:** German/Russian use space wrap and wrap labels; CJK breaks between glyphs but font coverage blocks it (§5); RTL later right-aligns target-language paragraphs, chrome stays LTR.

## 3. Interaction design

### One session

1. **Closed.** Zero footprint. First run in dialogue: one-time 16 px click-through hint bottom-right, “H — study words”, gone after first open.
2. **`H` opens context only.** Pane and 50% scrim appear in the same frame, populated; no blank flash. Focus starts on the NPC line's first word, else first reply (2 px cream outline).
3. **Aim.** Hover or `←`/`→` moves focus; it only restyles and never calls the LLM or moves the card.
4. **Choose.** Click or `Enter`: WordNet renders first, then the card appears in the same frame. The word stays active (gold text + 2 px underline); clicking it again or the card's `×` returns to Idle.
5. **Read in order.** WordNet is immediate; Simple English appears when the answer arrives; “In Russian — T to show” stays folded. `T` or click reveals “IN THIS LINE” (`MeaningHere`) and “WHOLE LINE” (`Translation`), remembered for the session.
6. **Next word.** With a card open, `←`/`→` opens the neighbour once the key settles (no request on key-repeat; one in-flight request; stale callbacks dropped via `StudyState.LookupId`). Without a card arrows only move focus. `↑`/`↓` jump between line and replies; wheel or PageUp/PageDown scroll overflowing panes.
7. **Save, copy, settings (P1).** `S` or Save becomes “Saved” with a brief “Saved to vocabulary”. `Cmd/Ctrl+C` copies the card as plain text. Tab visits card controls, Settings, Close, words. Settings opens in the card slot, never a second modal.
8. **Close.** `H`, `Backspace` or context `×` closes all and drops pending answers. Right-click closes card, then panel. Empty-scrim click does nothing.

| Input | Action | Notes |
|---|---|---|
| `H` / `Backspace` | Toggle / close panel | In header and hints |
| `←`/`→`; `↑`/`↓` | Previous/next word; jump line ↔ replies | PageUp/PageDown scroll overflowing panes |
| `Enter` | Look up focused word; activate button | **Verify in-game** that dialogue ignores it under our scrim; else `F` for lookup |
| `T` | Show/hide Russian block | Row also clickable |
| `S` / `R` | Save / retry Error | `S` hidden until storage exists (P1) |
| `Tab` | Cycle card controls, Settings, Close, words | Not every chip |
| `Cmd/Ctrl+C` | Copy active card (P1) | Copy button too |
| `Esc` | **Never handled** | Game pause, as today |

Never bind `Space`, `1–5`, `Q`, `O`, `L`: the game uses them for advance, replies and language.

### Card states

```text
                 word chosen (WordNet rendered first; no empty frame)
  Idle ───────────────────────────────────────────────────────────────┐
    ▲  ├─ LLM not configured ──────────────► Offline                 │
    │  ├─ cache hit ────────────────────────► Cached                  │
    │  └─ configured, miss ─► Loading ──────► Answer                  │
    │                          │  ▲               │                   │
    │                          ▼  │ R / Enter     │ another word      │
    │                         Error                ▼                   │
    └── ×, same word, close, scene change ── any active state ────────┘
```

| State | Card body | Footer / actions |
|---|---|---|
| **Idle** | Pane hidden | Context footer: `← → word · Enter look up · H close` |
| **Offline** | WordNet + “AI lookup isn't set up. Add a key in `BepInEx/config/dev.discostudy.plugin.cfg` to get meaning in this line, Simple English and Russian.” | “Dictionary only · AI not set up”; Settings, Save if available, Copy config path (P1) |
| **Loading** | WordNet + “Writing a simpler version of this line…” + disabled row “Waiting for the answer…” | “Asking the model…”; Save/copy WordNet; pick another word |
| **Answer** | WordNet + Simple English + folded “In Russian — T to show” | “Model answer”; T, S, Copy |
| **Cached** | Same as Answer | “Saved answer · instant”; same actions |
| **Error** | WordNet + “The model didn't answer. Check your connection or API key.” + `R Try again`; exception only in log | “Model didn't answer”; R, Settings |

Missing WordNet shows a dictionary setup line in that block; the LLM still runs. Long card text scrolls while header, headword and footer stay pinned; the card grows downward under 944 px, so its top edge never jumps.

**Focus and input rules.** Scrim and panes have `raycastTarget = true`; only controls react, so clicks never reach the game. `_hovered`, `_focusedChip` and `_activeChip` are view fields: `Render(StudyState)` resets focus and scroll on a new `LookupId`; hover never changes active; click sets active + focus; arrow stepping also changes active. `StudyIntent.Close` bumps `LookupId`; opening never reuses a card. Raw keyboard cannot be blocked at source: until dialogue input can be paused, bind only verified-safe keys; treat `Enter` as conditional.

**Settings exposure.** P0 keeps the config file (`Study.Hotkey`, `Study.TargetLanguage`, `Study.LearnerLevel`, `[Llm]`); placeholders name the language and set-up copy names the config path. P1 adds a “Settings” button in the context header opening a pane in the card slot: Hotkey (capture next key; Backspace cancels, never Esc), Language presets + “custom in config”, Learner level, Text size, “Always show translation”, AI status, “Copy config path”. Apply live to `StudyPanelBehaviour.ToggleKey` and the store's `StudyDependencies.Settings`; persist via `ConfigEntry`s. `ExplanationCache.BuildKey` includes language and model, so no stale cards.

## 4. Visual spec

| Token | Hex | Use | Contrast on `#0E1116` / `#151B22` |
|---|---|---|---|
| Panel / Card | `#0E1116` 98% / `#151B22` | Surfaces | — |
| Hover fill | `#1C2530` | Hovered chip | — |
| Rule | `#2A333D` | 1 px dividers, keycaps | decorative |
| Cream | `#F2EBDD` | Line, replies, headings | 15.9 / 14.6 |
| Body | `#E8E2D6` | Card paragraphs | 14.7 / 13.4 |
| Secondary | `#B4BCC7` | Brand, status | 9.9 / 9.0 |
| Muted | `#8F99A6` | Hints, sub-labels | 6.6 / 6.0 |
| Teal | `#63B8B2` | Section eyebrows, top rule | 8.1 / 7.5 |
| Gold | `#E8C36A` | Active word, keycaps, base form, edge | 11.2 / 10.3 |
| Bright gold | `#FFD978` | Hover/focus text | 13.9 / 12.8 |
| Orange | `#F27045` | Reply numerals, count, Saved | 6.5 / 5.9 |
| Error | `#FF8E7A` | Error status | 8.5 / 7.8 |
| Success | `#8FD1A4` | Saved confirmation | 10.7 / 9.8 |
| Focus ring | `#FFF0C2` | 2 px outline | 16.7 / 15.3 |
| Scrim | `#000000` 50% | Click blocker + dim | — |

All text exceeds 4.5:1 on its surface; focus rings, keycap borders and card edge exceed 3:1. Disabled: secondary at 45% opacity, no hover, reason shown nearby.

| Chip state | Treatment |
|---|---|
| Default | Cream, transparent |
| Hover | Bright gold text + `#1C2530` fill, 4 px horizontal inset |
| Keyboard focus | 2 px `#FFF0C2` outline + bright gold text, visible even with no card |
| Active (card open) | Gold text + 2 px gold underline under the chip, until deselected |
| Active + hover | Underline stays, fill appears |

**Disco flavour, not cosplay.** Charcoal/cream (~90%), teal/gold (~8%), orange only for reply numbers and Saved (~2%): thin teal rule atop context, 3 px gold tab-edge on the card, uppercase eyebrows. Use words and plain keycaps, not icon fonts (`★`, `×`, arrows may be missing in Arial). No game serif, textures, portraits, skulls, or solid orange selected-row fills — that fill means “this reply will be spoken”.

**Motion/no-flash.** Zero entrance animation: populate, then show the pane in one frame. No scrim tween, slide, scale, typewriter or bright pulse. Loading is static; an optional 1.2 s three-dot step is the only motion, off via `Study.ReduceMotion` (P1). Any P2 card fade (≤100 ms) starts from the card colour, never white; reserve one placeholder line to bound the shift.

## 5. Accessibility and robustness

- **Keyboard-only:** `H → arrows → Enter → T → S/Copy → H`, focus always visible. At 1470×956, 42/38 px chips render ≈35/31 CSS px, buttons ≈36 px, × ≈30 px — above AA's 24 px; at 720p buttons drop to 29 px.
- **Screen readers:** Unity UGUI is not exposed to VoiceOver/NVDA; claim no screen-reader support. Alternatives: keyboard parity, Copy card, later Anki export. Do not steal keys used by the game's accessibility mod.
- **Larger text:** `Study.UiScale` (100/115/130%, P1) scales fonts, widths, heights and scroll thresholds; panes clamp to canvas. Below a 1600×900 window, default to 115% (24 px body is only 16 CSS px at 720p).
- **Localization:** strings live in Core resources (decision 9); measure labels, never hard-code widths; buttons grow and wrap. The speaker gets its own ellipsized eyebrow so “ANCIENT REPTILIAN BRAIN” cannot collide with the close hint.
- **Copy/paste:** P1 `CopyActiveCard()` writes headword, base form, WordNet senses, Simple English and target-language lines to `GUIUtility.systemCopyBuffer`.
- **Scripts:** dynamic Arial covers Latin and should cover Cyrillic (test Russian on both OSes); legacy `Text` has no multi-font fallback and CJK often renders as tofu outside the Editor. Wrap-test German compounds; block CJK on a TextMeshPro + OS fallback spike and Arabic/Hebrew on bidi shaping (P2). Never promise untested scripts.
- **Scene reload / resize:** `_root == null` dispatches `StudyIntent.Close` (bumps `LookupId`), rebuilds hidden; never reopen a stale card in a new scene. CanvasScaler handles resolution changes; `UiScale` changes relayout from `StudyState.Line`/`Options`.
- **Controller / Steam Deck (P2):** one ordered focus list; D-pad/stick + A lookup, X save, Y translation, B back (test against game cancel); swap hints to glyphs by last input. At 1280×800 the factor is 0.74 (body ≈18 CSS px), so default 115%; sticks/trackpads keep 24 px AA as the pointer floor.

## 6. Implementation plan

### P0 — next commits (`StudyPanelBehaviour` + Core)

Names follow the MVI working tree (`StudyStore`, `StudyState`, `StudyCard`, `LlmCard`, `StudyFormat`), superseding the old `OnWordClicked`/`ShowExplanation` flow.

| # | Change | Names | Done when |
|---|---|---|---|
| 1 | Measured split layout | Replace the 880×1010 panel and fixed y constants (`PanelWidth`, `PanelHeight`, `LineAreaHeight`, `ReplyAreaHeight`, hard-coded `Build()` offsets) with `BuildContextPane()`, `BuildCardPane()`, `RenderContext(StudyState)`; add `ContextWidth=560`, `CardWidth=600`, `PaneGap=16`, `MaxPaneHeight=944`. Measure rows; hanging indent in `BuildReplies`; shrink/break wide tokens; mask + scroll overflow | 3-line line + 5 long replies never overlap divider or hints; context-only 560 wide; card hidden before selection |
| 2 | Card states + copy | Map `StudyCard` in `Render(StudyState)`: `WordNetStatus` {Found, NotFound, Unavailable} × `LlmCard.Status` {Loading, Success, Cached, NotConfigured, NotInitialised, Error} → Idle/Offline/Loading/Answer/Cached/Error. Split `StudyFormat.Llm` into `SimpleEnglish(card)`, `TargetLanguage(card, language)` and `CopyText(card)`; use the table's copy in `StudyFormat.Llm`/`Status`; view holds `_activeChip`, `_translationRevealed`. `R` re-dispatches `StudyIntent.WordTapped(card.Line, card.Word)` | Every state matches the table; `T` toggles Russian; `R` retries; stale callbacks dropped |
| 3 | Focus + key loop | `_focusedChip` beside `_activeChip`, `_hovered`; handle `←/→`, `↑/↓`, `Enter`, `T`, `R` in `Update()`; `UpdateHoverAndClick()` only hovers/clicks; same-word click or card `×` dispatches a new `StudyIntent.DismissCard`. Draw focus ring, active underline, hover fill; dynamic hints. One in-flight request; neighbour lookup only on settled focus with card open | Keyboard-only session at 1920×1080 and 1470×956; hover never triggers a request |
| 4 | Clean lifecycle | `_root == null` path dispatches `StudyIntent.Close` and rebuilds hidden; `Render` resets focus/scroll on a new `LookupId`; speaker row separate from brand and hint | No stale card in a new scene; long speaker cannot overlap `H close` |

### P1 — usable study loop

- **Save:** Core `VocabularyStore` (SQLite) + `SaveActive()`; `S`/Save, “Saved” state, toast; hide until storage exists.
- **Overflow + scale:** explicit `ScrollRegion` (wheel, PageUp/PageDown), `Study.UiScale`, measured buttons, ellipsized speaker.
- **Settings pane:** card-slot pane; hotkey capture, language presets, level, text scale, translation default, AI status, “Copy config path”; write `ConfigEntry`s, apply live.
- **Copy + discoverability:** `CopyActiveCard()` on `Cmd/Ctrl+C`; one-time hint (`Study.SeenHint`); loading dots off under `Study.ReduceMotion`.
- **Wrap tests:** Core line-breaking with caller-supplied measurer: long Russian/German tokens, 5 long replies, cache-hit switching.

### P2 — platform and language reach

- Controller/Steam Deck focus map and glyph prompts; 16:10 at 1280×800.
- TextMeshPro OS fallback spike for CJK; bidi/RTL for target-language blocks.
- Optional fade, saved-chip markers, review/Anki touchpoints, in-panel history.

### What not to do

- No `Esc`, `Space`, `1–5`, `Q`, `O`, `L`; no `Enter` lookup before checking it cannot advance dialogue.
- No absolute y boxes or fixed areas that paint over dividers or the card; no return to the monolith.
- No card over the line/replies; no LLM call on hover, key-repeat or unsettled focus.
- No full-screen flash, scrim tween, typewriter, pulsing spinner, or nested modals.
- No fake Save/Anki, raw exception text, or “LLM” jargon where “AI lookup” is clearer.
- No game font, art, portraits, or orange selected-reply fill; our rows must not look playable; no per-frame chip rebuild.

## 7. Top five recommendations

1. **Adopt the two-step split study dock** (560 px context top-right; 600 px card left only after choosing a word) — no occlusion, and the default footprint is 29% of screen width.
2. **Replace fixed boxes with measured, scrollable panes** — fixed heights overlap once a line or five replies wrap.
3. **Make selection explicit and mark the active word** — hover only highlights, click/Enter commits, arrows step after a settle delay so browsing never floods the LLM.
4. **Stage the card Dictionary → Simple English → Russian on demand, with a state footer** — a self-test, not three equal text blobs.
5. **Ship P0 (layout, states, keyboard) first; Save, Settings and scaling in P1** — finished feel without fake features.

## Sources

- Disco Elysium screenshots, Game UI Database: <https://www.gameuidatabase.com/gameData.php?id=374> (sampled); Can I Play That: <https://caniplaythat.com/2020/07/27/indie-spotlight-disco-elysium/>.
- Yomitan: <https://yomitan.wiki/getting-started/>; Lookupper: <https://lookupper.com/mac/>; LingQ import behaviour: <https://practy.app/extension-comparison>.
- WCAG 2.2: <https://www.w3.org/WAI/WCAG22/Understanding/target-size-minimum.html>, <https://www.w3.org/WAI/WCAG22/Understanding/contrast-minimum.html>.
- Unity Arial/dynamic font limits: <https://discussions.unity.com/t/how-do-i-use-default-system-font-ugui/877200>.

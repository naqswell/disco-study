# Architecture

## Game facts (verified on macOS, Steam build)

- Disco Elysium: The Final Cut, Unity **2020.3.12f1**, IL2CPP (universal binary:
  native arm64 slice on Apple Silicon, x86_64 on Windows).
- Dialogue runs on **Pixel Crushers Dialogue System** (`DialogueSystem.dll`,
  `PixelCrushers.DialogueSystem`), localised through **I2 Localization**
  (`I2.Loc.LocalizationManager`, `l2Localization.dll` in interop output).
- On the Mac build, the patched BepInEx 6 loader generates 121 interop
  assemblies into `<game>/BepInEx/interop`, including `DialogueSystem.dll`,
  `DialogueSystemSupportI2.dll`, `Assembly-CSharp.dll`, `Unity.TextMeshPro.dll`,
  `UnityEngine.UI.dll`.

## Probe findings (verified in game, conversation 29)

- Disco draws dialogue with its own log view; the stock
  `StandardUISubtitleControls` / `StandardUISubtitlePanel` hooks never fire.
- Working capture seams, both fire once per displayed line:
  - `LogRenderer.DelayedAdd(FinalEntry)` — `entry.spokenLine`,
    `entry.speakerName`, `entry.entry` (`id`, `conversationID`);
  - `DialogueSystemController.OnDialogueEntrySpoken(Subtitle)` — `Subtitle`
    with `formattedText.text`, `speakerInfo.Name`, `dialogueEntry.id` /
    `conversationID`.
  The first call for a conversation can be an empty root entry; skip lines with
  no text.
- `I2.Loc.LocalizationManager.GetTranslation(string, ...)` is reachable but only
  sees UI terms at startup, not dialogue lines.

## Components

```
src/DiscoStudy.Core        game-free .NET library (netstandard2.1)
src/DiscoStudy.Plugin      BepInEx 6 IL2CPP plugin (net6.0), references interop DLLs
tools/                     Python: WordNet builder, Wiktionary pack builder, anki helpers
scripts/                   install-macos.sh, build-apple-ai.sh, macos/* (Windows installer not built yet)
```

### Core

Pure logic with no game references so it builds and is unit-tested in CI:

- MVI layer (`Mvi/Store.cs`) — generic `Store<TState, TIntent, TAction, TMsg, TLabel>`,
  `Reducer<TState, TMsg>`, `IStoreContext<TState, TMsg, TAction, TLabel>`, `IStore`: unidirectional
  data flow following MVIKotlin 4.x — Intent → Executor → Message → Reducer → State, Executor →
  Label → side effect, Executor → Forward(Action) → Executor; synchronous re-entrant state
  transitions under a lock, FIFO observer/label notifications with observer snapshots, pure
  reducers, one-off labels, `Synchronized` for atomic async side effects and an injectable
  callback scheduler (immediate in tests, main-thread queue in the plugin). See [docs/mvi.md](mvi.md).
- `StudyStore` (`StudyStore.cs`, `StudyReducer.cs`, `StudyState.cs`, `StudyFormat.cs`) — the
  study panel model and business logic: intents (`Open`, `Close`, `WordTapped`, `SentenceRequested`,
  `ParagraphRequested`, `RepliesGroupRequested`, `RevealNext`, `TranslateTapped`,
  `ExplainGrammarTapped`, `SaveCard`, `DismissCard`, `BrowseStarted`, `FollowLatest`), messages
  (`CardShown`, `CardRevealed`, `CardSaved`, `LlmUpdated`, `DictionaryUpdated`, `SentenceUpdated`,
  `ParagraphUpdated`, `RepliesUpdated`, `TranslationUpdated`, `HintShown`, `NoticeShown`, …), pure
  reducer, immutable `StudyState` (open flag, line, reply options, card, lookup generation,
  transcript scroll flags, top-row notice, translation streak), dictionary/WordNet/LLM/cache
  orchestration, and log labels. `SentenceEligibility` is the pure filter for sentence-card requests.
  `IExplainer` is the thin seam over `OpenAiCompatibleClient`; `StudyDependencies` carries the
  dictionaries, language packs, free web dictionary/translator, settings, cache, explainer,
  config path and `WordStore` from the plugin.
- `WordStore` + `AnkiExporter` — saved word/phrase and sentence-card lists (explicit Save only)
  and cloze note building for both (`DiscoStudy Sentence Cloze`, `DiscoStudy Sentence`). See
  "Save + Anki export" below. `AnkiConnectClient` is the optional push to a running Anki desktop
  app (`[Anki] ConnectUrl` empty by default = off): `createDeck`, `modelNames` / `createModel`
  (same fields, template and CSS as the exporter) and `addNote`, with duplicate notes reported as
  already in Anki. Readiness is serialised and cached per client; a concurrent "already exists"
  model error counts as ready. The store syncs the row asynchronously and only logs the result (a
  failed sync never blocks or undoes the local save). A card saved while the AI answer is still
  loading is synced when that answer lands and fills the row (or on failure with what was saved).
  A successful add stores the Anki note id on the row (`words.json` field `ankiNoteId`); later
  reveals and translations of that saved card (or a duplicate save in a later session, or a retry
  after the note was deleted in Anki, which clears the id) are sent as `updateNoteFields` for
  that note instead of adding it again. One worker per row coalesces requests that arrive while
  a call is in flight into one follow-up pass with the latest row data.
- `DialogueTokenizer` — splits a dialogue line into word / whitespace /
  punctuation tokens with spans into the original string (used to render
  tappable words).
- `WordNetDictionary` + `WordForms` — offline English dictionary lookup with morphology;
  `WordNetSense` carries optional target-language `Translations` (packs and the free web
  dictionary fill it; WordNet leaves it empty).
- `LanguagePack` + `LanguagePackLibrary` — offline free dictionary packs built from
  Wiktionary/Kaikki JSONL by `tools/packs/build_pack.py` and loaded from
  `BepInEx/plugins/DiscoStudy/data/language-packs/` (`*.tsv`, `*.tsv.gz`). Each pack has a
  metadata header (`learn=`, `learnName=`, `target=`, `targetName=`, `name=`, `source=`,
  `license=`, `attribution=`) and rows `lemma<TAB>pos<TAB>gloss<TAB>translations<TAB>synonyms`
  (`|`-separated values; `pos=x` rows map inflected forms to base lemmas). No native SQLite:
  packs stay plain text/gzip so the IL2CPP plugin needs no native library on macOS/Windows.
- `FreeWebTranslator` — implements both `ITranslator` (keyless line/sentence translation,
  `dt=t`) and `IDictionaryLookup` (keyless bilingual dictionary via `dt=bd`, part of speech +
  target-language words); `PartsOfSpeech`/`LanguageCodes` normalise POS codes and language
  names/codes for packs and the web services.
- `StudyPrompts`, `LlmExplanation`, `OpenAiCompatibleClient`, `AppleIntelligenceClient`
  (both implement `IExplainer`, including the paragraph/replies-group methods whose interface
  defaults throw for test fakes), `LlmRouter` (forwards to Apple or OpenAI per live
  `LlmSettings.ResolvedProvider`), `StudySettingsOptions` (preset languages/levels/providers/
  models/endpoints for the settings UI), `ParagraphBuilder` / `ParagraphExplanation` /
  `RepliesGroupExplanation` (beat snapshot + response parsing/validation),
  `IAppleIntelligenceRunner` / `ProcessAppleIntelligenceRunner`,
  `ExplanationCache` / `SentenceCache` / `ParagraphCache` / `RepliesGroupCache` — prompt building, response parsing (JSON must be an object;
  arrays/primitives are rejected rather than echoed as text), Apple helper bridge, HTTP client,
  disk cache (unique temp file, atomic replace/move overwrite). `StudyStore` keeps one cancellable
  request in flight: a new card/tap, dismissal, close or dispose cancels the pending LLM or
  keyless translation call (the HTTP request/helper process stops and its answer is not cached).
- Word lookup chain (`ExecuteWordTapped`): installed `LanguagePackLibrary.Find(learn, target,
  word)` first (no LLM/label "Language pack …"), then WordNet when learning English (pack miss
  falls back to WordNet), then the keyless `IDictionaryLookup` (`FreeWebTranslator.LookupAsync`)
  asynchronously when neither has the word and it is not a skipped capitalised English name:
  the card opens at `WordNetStatus.Loading` ("Looking up the free dictionary…") and a
  `DictionaryUpdated` message fills senses in place (cancellation/error clears Loading or sets
  `NotFound`). No dictionary step ever calls the LLM; the optional AI ladder is separate.

### Plugin

Thin shell around the game. Compiled locally on each platform against interop
assemblies generated from the user's own game folder; never built in CI.

- Capture: Harmony patches on the dialogue / localisation text path (probe
  first: log line + speaker + entry id).
- UI: Unity UGUI canvas created at runtime; tappable words + lookup card. The view
  (`StudyPanelBehaviour`) is thin: it dispatches intents, renders `StudyState` and logs
  labels.
- Lookup: Core library (`StudyStore`); Apple Intelligence through the bundled Swift helper on
  supported Macs, or an optional OpenAI-compatible endpoint over HTTPS with the user's own key.

## MVI architecture

The study panel follows MVI in the spirit of
[MVIKotlin](https://github.com/arkivanov/MVIKotlin); the concept-by-concept mapping is in
[docs/mvi.md](mvi.md). Data flows one way:

```
StudyPanelBehaviour (view)
  -- Dispatch(StudyIntent) -->  StudyStore (executor)
                                   |  side effects: WordNet, cache, async LLM, saved rows
                                   |-- Send(StudyMsg)      --> StudyReducer (pure) --> new StudyState --> Observe(state) -> view
                                   |-- Publish(StudyLabel) --> ObserveLabels(StudyLabel) -> side effect (log / UI)
                                   +-- Forward(StudyAction) --> executor action handler (channel exists; study store uses none)
```

- All state and panel logic live in Core (`StudyStore`, `StudyReducer`, `StudyState`,
  `StudyFormat`) and are unit-tested with a fake `IExplainer` and a temp-directory
  `ExplanationCache`.
- Async LLM/sentence/translation results re-enter the executor from a background thread: they
  cache the answer unconditionally, then inside `context.Synchronized` check the current
  lookup/open/card scope, publish the success label / update a saved row and send their message
  atomically (a late success for an older lookup is skipped; failure labels are diagnostics and
  still logged). `StudyState.LookupId` is bumped on open, close, word tap, sentence request and
  dismissal; the reducer ignores stale messages. Messages go only to the reducer; actions only to
  the executor's action handler; labels only to label observers.
- The store queues state/label notifications with observer snapshots and calls observers through
  a single `post` drain. The plugin's `Post` runs the drain inline on the Unity main thread
  (same-frame UI updates for input) and queues it for the next `Update` when posted from a
  background thread; re-entrant dispatch/publish from an observer is appended after the current
  notification, and an observer exception is logged via the store's error handler without
  aborting the remaining observers or the executor.

## macOS native modding

Upstream BepInEx does not support IL2CPP on macOS. We reuse the MIT-licensed
patched loader from NonVisualCalculus:

- `BepInEx-Unity.IL2CPP-macos-arm64-nvc.zip` (BepInEx 6 + Il2CppInterop +
  HarmonyX + Dobby + UnityDoorstop + .NET 6.0.36 osx-arm64 runtime).
- A launcher app bundle passed as the Steam launch option starts the game's
  arm64 slice with `DOORSTOP_*` / `DYLD_*` set, then waits for the game to exit.
- The loader zip is fetched or bundled at install time with its license notices;
  it is not source in this repository.

## Data flow

```
game shows dialogue line
  -> Hook (Dialogue System state -> DialogueCapture)
  -> Study panel view (tokens from Core)
  -> Dispatch(StudyIntent.WordTapped)
       -> StudyStore: free offline pack (Wiktionary learned→target, then WordNet for English)
          -> async keyless free web dictionary if neither has the word
       -> StudyStore: optional LLM (meaning in context, rephrase, translation) [cached]
       -> keyless free web translator on the card's Translate button (no LLM needed)
  -> Dispatch(StudyIntent.SaveCard)  [Save chip on the card or Ctrl/Cmd+S; never on tap]
       -> WordStore: words.json (words dedupe line+word, sentences dedupe line+sentence; no caps:
          every saved card is exported)
  -> tools/anki/export_anki.py words.json -> disco-study.apkg / disco-study.csv (Anki cloze notes)
```

## Privacy and content rules

- No game text, extracted dialogue, generated packs, caches, saves or interop
  assemblies in git; all generated locally.
- LLM calls are optional: on supported Macs they go to Apple's on-device Foundation Models
  (through the local helper), otherwise only to the endpoint the user configured with their own
  key (or a local Ollama server). No telemetry.

## Study panel (in-game, macOS verified)

- Injected MonoBehaviour `StudyPanelBehaviour` (ClassInjector) is a thin view over `StudyStore`:
  it builds the UI once, maps input in `Update` to `StudyIntent`s (`Open`, `Close`,
  `WordTapped`), renders state changes and logs labels. Plugin.Load wires `StudyDependencies`
  (dictionary, settings, cache, `OpenAiCompatibleClient` as `IExplainer`, config path).
- **Mouse first, hotkeys are shortcuts only.** Every function has a visible clickable control:
  panel toggle = HUD book button; word card = click a word; phrase card = drag across words;
  sentence card = click the speaker name inside a spoken log entry (e.g. `KIM KITSURAGI` /
  `YOU`, hover highlight, anchored under that entry) or the reply number next to a reply option
  (`1.`, `2.`, …; white, no background, hover gold; no extra rows). There is no star chip or
  top-row hint; the top row only shows a temporary refusal notice (gold). The card opens with the
  full explanation at once (gist, breakdown, notice/grammar/tone, translation; one LLM call or
  cached); cycling a multi-sentence line uses the card's `next › i / n` chip, the speaker/reply
  trigger again, or `S`. Word/phrase cards keep the gold primary reveal chip (`✦ Show me more
  →` → `Meaning in <language> ›` → `Translate to <language>`); keyless `Translate to
  <language>` remains the offline fallback; save a word/phrase or sentence card = the card's
  `Save` chip (becomes muted `✓ Saved`); scroll = wheel anywhere over the panel (step matched to
  the game's original log) + the scrollbar; jump to latest = the pill; close the card = the card's
  `×` button (top-right) or click the active word again; close the panel = HUD button.
  Hotkeys `H`, `Backspace`, `S` (sentence card for the focused/newest line), `E` (next word
  reveal step; retry a failed sentence call), `T` (word translation step), `Ctrl/Cmd+S` (save
  any open card; never falls through to `S`), arrows/PgUp/PgDn/Home/End mirror the same actions;
  Esc, digits, `Q`, `O`, `L` are never intercepted.
- The panel is a runtime Unity UI canvas (`ScreenSpaceOverlay`, sortingOrder 32000). CanvasScaler
  uses `ScaleWithScreenSize`, reference width 1785.6, `matchWidthOrHeight = 0` (width) - the same
  scaling rule as the game's own HUD canvas (reference 1920x1200, match width; measured from
  `Canvas.pixelRect`/`CanvasScaler`), at a constant 1.0754 ratio so every panel and HUD constant
  keeps its proportion to the game's HUD on any resolution / aspect ratio.
- **GameView rect** (`UpdateGameViewport`, polled every 10 frames): the game letterboxes the
  picture on unsupported aspect ratios (e.g. 1600x1200 4:3 -> camera pixelRect 1600x1000 at
  y=100; native 2940x1912 -> main camera 2940x1838 at y=37). A `GameView` RectTransform is kept
  equal to the main camera's `pixelRect` in canvas units and all UI lives inside it: the panel,
  the HUD strip piece follow the letterboxed view instead of drawing into
  the black bars. HUD strip constants are relative to the view: strip `0..82` units above the
  view bottom, piece `-800..-700` from the view right edge, icon centre `-739` / `40`, 60-unit
  book glyph, 16-unit underline. The viewport source is the validated `Camera.main` pixelRect
  (enabled, no target texture, on-screen, >= 25% of the screen), falling back to the game HUD
  canvas pixelRect only when it is not a ScreenSpaceOverlay canvas, then the full screen; the
  pixel/scale cache resets in `Build()` and a viewport change sets `_viewportChanged`, which makes
  `Update` re-render the open panel. `UpdateGameViewport` logs `Game viewport: ...` on change.
- **Chat transcript in the left dock** (`docs/ux/chat-history-panel.md`): the panel is a
  full-height near-black strip flush with the left screen edge, laid out like the game's own
  dialogue log: each entry reads inline as `SPEAKER — "line"` (bold caps speaker prefix), past
  entries are dim grey, the newest entry is bright white and larger (24/32 vs history 22/28),
  the player's replies are the numbered orange list under the log (22/30; each reply's number is
  white in the marker column, followed by a white `- ` dash, and reply text hangs at 54 from the content column,
  with 2-digit numbers pushing their first and wrapped lines right together), and
  a subtle scroll indicator (2-unit track + 10-unit round knob) sits in the panel's right margin
  outside the text whenever the log has entries — at the top when everything fits, moving down as
  the reader scrolls. There is no title, no section labels and no on-panel hints or status lines
  (hiding is `H` / the HUD book button). The lookup card is an inline block in the transcript
  under the entry it explains (see "Card layout" below). Chips inside every entry stay tappable:
  hover shows an 8% white fill, a drag range a 16% gold fill, and the word/phrase a card explains
  gold text plus a 2-unit gold underline; a phrase drag needs 4 units of pointer travel first.
  Panel geometry follows the game's log (2940x1912, 1 ref unit = 1.6465 px): strip 520 wide flush
  left, text inset 55, content column 410, replies inset +13, current line 24/32 pure white,
  history 22/28, replies 22/30, entry gap 12, RepliesGap 2 (tight under the newest line), hanging
  indents 20 / 54; colours sampled there too (panel #0E0E0E, current line / numerals white,
  history grey, reply text #94341A). Panel background: a calmer procedural painted texture
  generated in code (512x1024: mottled dark clouds, diagonal brush streaks, vignette, sparse low
  dust/snow flecks, subtler worn outline, smaller cut corners, 3 faint scratches and a quiet chalk
  sketch) with decorative left-edge tick marks (x=6, 10 wide, alpha 0.10, spacing 52) and a
  rotated vertical margin label (11 pt, alpha 0.45, x=-14). Auto-visibility: the panel opens by
  itself only while a conversation is active (`DialogueManager.isConversationActive`, not paused)
  and no game menu / other bottom HUD view is open; it hides when dialogue ends, when the pause
  menu or another page opens (`PagesSystem.PageStack` current content other than `HUDPage` /
  `DialoguePage`), or when another bottom HUD item is selected (`HudMenuController._selectedView`
  non-null: character sheet, inventory, journal, thought cabinet). `H` and the HUD book button
  still open/hide it manually in the world. Sizes are measured top-down each render. Fonts: the game's
  log uses a serif face, but OS fonts cannot be created in this IL2CPP interop build (both
  `Font.Internal_CreateDynamicFont` and `Internal_CreateFontFromPath` yield fonts with no glyphs),
  so the built-in dynamic font is used with the game's sizes, weights and colours.
  - `DialogueTranscript` (Core) is the append-only history: per-conversation reset, dedupe of
    the two capture hooks (blank ignored; same key as last entry + same text duplicate; same
    key + different text updates in place; same key among last 2 duplicate; same key further
    back appends), `You` lines close a beat, cap 60 entries in RAM. It is engine-free and
    unit-tested; `DialogueCapture` wraps it with the poll for reply options.
  - `StudyState` adds `Transcript`, `Follow`, `CardHeld`, `Unseen`, `CardAnchorSeq`;
    intents `BrowseStarted`, `FollowLatest`, `DismissCard`; `WordTapped` carries `anchorSeq`.
  - A new spoken line never clears the open card or bumps `LookupId` (the card belongs to its
    entry and shows `FROM AN EARLIER LINE` once its entry is not the newest); `CaptureChanged`
    updates `Line`/`Options`/`Transcript` in place, resets `Unseen` while following and counts
    appended entries while browsing.
  - View: transcript viewport with `RectMask2D`; only entries intersecting the viewport (+40 px
    buffer) are built; heights are measured from cached token widths. Wheel over the viewport
    (same step as the game's original log: ~9.1 canvas units / ~15 screen px at 2940x1912 per
    notch; `WheelScrollPerNotch`) and Up/Down/PgUp/PgDn/Home/End (while the pointer is over the panel or a
    card is open) scroll; scrolling up dispatches `BrowseStarted`, reaching the bottom or the
    `↓ n new lines` / `↓ Jump to latest` pill or `End` dispatches `FollowLatest`. Opening a card
    holds the view (`CardHeld`); clicking the same word again, Backspace or hiding closes it.
    Hiding (`H`, Backspace with no card, HUD button, clickable hint) keeps the transcript;
    scene teardown resets it. The built entry views are kept across wheel steps that leave the
    layout and the visible window unchanged (only the content offset moves); a short transcript
  starts at the top of the viewport instead of being bottom-aligned (no empty upper-left block in
  the panel); when the window does
    change, entry labels and fill/underline/anchor images are recycled from pools (deactivated
    instead of destroyed, re-acquired with reset properties) rather than recreated. Not yet
    implemented from the doc: draggable scrollbar, hover-hold, `LATEST` tag.
- HUD entry points: `StudyHudButtons` mimics the game's own bottom-right HUD strip. A procedural
  strip piece (`BuildHudStripSprite`, 348x135: near-black translucent fill sampled from the game
  strip, slightly rising ragged top edge, lighter top/bottom rims, faint noise and scratches)
  extends the game's strip to the left (211x82 units anchored at `-HudStripRight/-HudStripBottom`,
  right offsets 700..911 from the view's right edge, overlapping the game's strip left edge at
  ~715 units from the right). It holds two line-art icons at the game's ~111-unit icon pitch, in
  the same warm grey as the game's icons (149,139,127): the open book
  (`BuildBookIconSprite`, 144 px alpha mask from signed distances to strokes, 60-unit glyph,
  centre `-HudIconCenterRight/-HudIconCenterBottom = 739/40`) and the settings sliders
  (`BuildSettingsIconSprite`: three slider lines with outlined knobs, centre
  `-HudSettingsCenterRight = 850/40`, slot right offsets 800..911). The extension strip itself
  matches the game's dockbar background (`HudStripTop = 90` units, texture 348x148): dark cool
  blue-grey interior (~17,19,24) with a thick cool-grey top border band (~52,55,64) matching the
  original strip's border, so the piece joins the game's dockbar seamlessly. No per-icon boxes:
  both icons are bare line-art glyphs like the game's own HUD items. Hover brightens an icon; the
  book turns gold with a gold underline while the study panel is open, the sliders while the
  settings dialog is open. Visibility follows the game's HUD strip: `IsGameHudMenuVisible()`
  checks `HudMenuController.Current != null && activeInHierarchy && canvasGroup.alpha > 0.05`
  (`HudMenuController` stays active for the strip in the character-sheet views while
  `HudController` goes inactive), polled every 10 frames in `UpdateHudVisibility()`; both icons
  are hidden in the main menu, loading screens, pause menu and other pages that hide the strip,
  and show again in the world, in dialogue and in the character sheet. Clicking the book toggles
  the study panel, the sliders toggle the settings dialog. Each icon has a hover tooltip above
  the strip (`Study words · H — click a word, drag for a phrase` /
  `Settings · language, AI model, Anki`), hidden when the HUD strip hides.
- **In-game settings overlay** (`StudyPanelBehaviour.Settings.cs`, `SettingsController.cs`,
  `StudySettingsOptions`, `LlmRouter`): the sliders HUD icon opens a centered dialog inside
  GameView (840-wide panel, top margin 24, height = view height - 24 - `SettingsDockbarReserve`
  (112 units = `HudStripTop + 22`), so it fits 4:3/21:9 and **never overlaps the bottom HUD
  dockbar/buttons**; the full-view dim overlay covers the whole screen uniformly; content sits
  in a masked scroll viewport with the scrollbar in the panel's right margin, wheel/arrow keys
  scroll when content exceeds the height). While the dialog is open the HUD buttons stay live
  under the dim: sliders closes it, the book closes it and toggles the study panel. The
  `CameraScrollGuard` Harmony prefix on `FortressOccident.CameraController.Update/LateUpdate`
  skips the game camera update on frames where the wheel is consumed by our Settings dialog or
  the study panel, so scrolling our UI never zooms the game view (normal camera zoom elsewhere).
  It shows a live AI status line and:
  explanation language (`TargetLanguage`), language being learned (`LearnLanguage`), learner
  level, AI provider (Auto / Apple Intelligence / OpenAI-compatible), model presets that follow
  the chosen endpoint (`StudySettingsOptions.ModelPresetsFor`: api.openai.com → gpt-4o-mini,
  gpt-4o, gpt-4.1-mini, gpt-4.1, o4-mini; Alibaba Token Plan → qwen3.8-flash, qwen3.8-max,
  qwen3.7-plus, qwen3.7-max, deepseek-v4.1-flash, deepseek-v4.1-flash-1214, deepseek-v4-pro,
  glm-5.4; local endpoints → llama3.2:3b, llama3.1:8b, qwen2.5:7b, mistral; other/custom endpoints
  → all common presets; Edit… still accepts any model id), endpoint presets (OpenAI, Alibaba
  Token Plan `https://token-plan.ap-southeast-1.maas.aliyuncs.com/compatible-mode/v1`,
  OpenRouter, Ollama, LM Studio), API key (masked, with Edit/Clear), the study
  toggle (Translate only replies), and AnkiConnect URL (Off / Local / custom).
  Every control is mouse-clickable; each section has an Edit… chip opening a modal on-screen
  keyboard (rows for digits, letters, Shift, symbols `. - _ : / @`, Space, Del, Clear, Paste from
  clipboard, Cancel, Done) so typing a model name, endpoint, API key, custom language or Anki
  URL never touches the game's keyboard shortcuts. Clicking a chip/toggle or Done applies the
  change immediately: `SettingsController` updates the shared mutable `LlmSettings` and
  `StudyDependencies.TranslateOnlyReplies/AnkiConnect`, writes the BepInEx
  `ConfigEntry` values and saves the config file; the open card is rebuilt so language labels and
  Translate chips follow. Both LLM clients are created once at load; Core `LlmRouter` routes each
  request to Apple Intelligence or the OpenAI-compatible client from the live
  `LlmSettings.ResolvedProvider` (the Apple helper is probed whenever it exists on macOS so the
  UI can switch to it). Cache keys already include target/learn language, level, prompt version
  and active model, so no stale answers are served after a change. The dialog closes via its `×`
  button and auto-closes when a game menu / other HUD view opens.
- **Attempt-first, gated word card** (`StudyStore.ExecuteWordTapped` / `ExecuteReveal`):
  - Tapping a word makes **0 LLM calls**. The card opens at `RevealDepth = 1` (WordNet senses,
    lemma, POS, synonyms) plus the attempt line "What does it mean here? Make a guess, then
    reveal." A cached answer is attached (`LlmCard.Cached`) but hidden, so cached cards also
    open at rung 1 and reveal without a call.
  - `StudyIntent.RevealNext` (gold chip / `E` / `T` at the translation step) walks the ladder:
    rung 1 → 2 displays the simpler rephrase in the learned language and is the **first LLM call** (prompt v6;
    `StudyPrompts.System`/`User` carry the level guide and mark reply-option lines);
    rung 2 → 3 reveals `MEANING IN <LANG>` (word_meaning); rung 3 → 4 reveals `TRANSLATION ·
    <LANG>` (translation). Rungs 3–4 come from the same answer: no further call. Every step
    is a clickable primary chip; `E` mirrors it.
  - Offline / not configured / not initialised: rung 1 shows the senses, a short note ("AI
    explanation is off — add Llm.ApiKey in …") and the keyless `Translate to <language>` chip
    (`StudyIntent.TranslateTapped`); a successful keyless translation also reveals rung 4 and
    counts. A second tap while a keyless translation loads is ignored.
  - **Name skip**: a capitalised single word with no WordNet entry (`NameSkip`, e.g. city or
    made-up names) shows "Name or made-up word — skip", skips the dictionary and never calls
    the AI (`RevealNext` is a silent no-op). `LlmExplanation.IsName` (`is_name` in the JSON,
    persisted and read back by `ExplanationCache`) is handled the same way when the model flags
    a name at rung 2: the card shows only the skip note and no further rung chips unlock.
  - **Translation is counted**: `StudyState.TranslationStreak` increments each time a card
    reaches its translation (AI reveal, keyless success, sentence or word); a card replaced or
    dismissed before its translation resets it; translated cards keep it across dismissal, and
    the streak also survives closing/reopening the panel (pause menu, `H`); a second keyless
    translate tap after success does not increment again. At streak ≥ 3 the card shows one line
    of advice ("Three translations in a row — try guessing from the simpler version first next
    time."), never a block — the 4th translation still reveals. `Save` snapshots only what was
    revealed (`SavedWordRequest.FromCard`: rung 2 adds rephrase, rung 3 meaning, rung 4
    translation); a saved row keeps in step with later reveals (`UpdateSavedRow` on
    `LlmUpdated`/`CardRevealed`/`TranslationUpdated` writes only the revealed fields, never
    hidden cached/AI ones). An AI error at rung 2 keeps the card at depth 2 with a gold
    `✦ Try again` chip (plus the keyless Translate fallback) and `RevealNext` re-issues the call.
- **Sentence card** (`SentenceEligibility`, `SentenceSplitter`, `SentenceRequested`):
  - Eligibility filter in Core: < 4 word tokens or < 3 content words, interjections/fillers
    ("Yes?", "Huh.", "One moment.", "Oh, I don't know."), onomatopoeia / stage directions
    (`*burp*`, `(He laughs.)`) → inert, reason `Too short — tap a word`; `I don’t know.` (curly
    apostrophe) is refused like `I don't know.`; a skill-voice speaker (the 24 skills, including
    Visual Calculus and Endurance) with < 10 words → `Short skill line — tap a word`. Ineligible
    requests open no card, make no call and show the reason on the top row next to the `✦` star
    (`StudyState.Notice`, gold; cleared by the next card/reveal/open/close or a new spoken
    line). A multi-sentence line only offers/cycles its eligible sentences; the
    sentence before the chosen one in the original split is stored on the card
    (`StudyCard.SentenceContext`) and passed as `Context (do not explain)` (so repeated identical
    sentences still get their own context). Re-requesting the only eligible sentence of the open
    card is a no-op: its reveal progress is kept.
  - **Entry points (no extra chrome):** spoken entries have a clickable speaker prefix
    (`_transcriptSentenceButtons`, hit-tested in `UpdateTranscriptSentenceButtons`), dispatching
    `SentenceRequested(entry.Line, entry.Seq)` so the card anchors under that entry; multi-sentence
    lines cycle on repeated clicks. Reply options keep a white, backgroundless clickable number
    (`1.`, `2.`, …; `_replySentenceButtons`, `UpdateReplyButtons`), dispatching
    `SentenceRequested(line, anchorSeq: null, replyOption: true)`; the card carries the gold
    `REPLY OPTION — not chosen yet` tag. The top-right star and hover hint are gone; the top row
    only shows `StudyState.Notice` (gold) when a request is refused. `S` (focused/newest line)
    remains a shortcut.
  - **Simple English at once, translation on demand:** `ExecuteSentenceRequested` opens the
    card at `RevealDepth = 2` and starts the single LLM call immediately when configured (no
    cached answer, no `Show meaning`/`What to notice` ladder). The explanation is in simpler
    `<LearnLanguage>` at the learner level — GIST, BREAKDOWN, WHAT TO NOTICE, GRAMMAR, TONE — and appears as soon
    as the answer lands; translation stays hidden. Cached answers open the same way with no call.
    Pressing the `Translate to <language>` button (`RevealNext`) reveals the already-fetched AI
    translation at `RevealDepth = 3` without a new call (or calls the keyless translator if no AI
    translation exists). Offline / not configured shows the AI-off note plus the keyless
    `Translate to <language>` chip; an AI error shows `✦ Try again` (`RevealNext` re-issues the
    call) plus the keyless fallback. With `[Study] TranslateOnlyReplies = true` (default false)
    sentence cards that are not the player's reply options show no Translate button and never
    reveal or fetch a translation (`RevealNext` / `TranslateTapped` are no-ops for them; word
    cards keep their full ladder and translation). Sentence cards do not count toward or reset
    the word-card translation streak/advice. Saved sentences snapshot the full English
    explanation as soon as it is present (depth 2), and add the translation only when the button
    reveals it (depth 3); a save while loading waits for `SentenceUpdated` and fills the English
    fields.
  - `SentenceExplanation` (prompt v6) carries `Chunks` as `{text, plain}` `SentenceChunk`s:
    `text` must match whole words of the sentence (letters/digits/apostrophes are word chars;
    whitespace normalised, case-insensitive) or the chunk is dropped (invented words never
    reach the card); the sentence's own slice (original casing and punctuation) is kept so the
    card always quotes it verbatim; at most 4 chunks; string items are ignored. `SentenceCache`
    stores/reads `chunks: [{text, plain}]` (older prompt keys are not read: `StudyPrompts.Version =
    "6"`). The client passes the sentence to `FromModelContent(content, sentence)` so
    validation happens at the source.
- **Paragraph card** (`ParagraphRequested`, `ParagraphBuilder`): opened by clicking the **em dash
  after a speaker name** in the transcript (e.g. `KIM KITSURAGI — `; mouse-only, no new chrome;
  the speaker name still opens the sentence card, the reply number still opens that reply's
  sentence card, the reply dash opens the replies group). The paragraph is the beat ending at the
  clicked entry: the entry + earlier non-`You` entries of the same conversation up to 5 entries /
  120 words (trimmed from the top, never dropping the target; a beat after a player's `You` line
  is just the new entry). Beats under 25 words are refused with the gold notice
  `Beat too short — tap a word` (no card, no call). Sentences are split with `SentenceSplitter`
  and numbered 1..N across the beat; `ParagraphId` is the member entry keys joined with `-`
  (never text). One LLM call (or `ParagraphCache`, directory `paragraph-cache/`) returns gist,
  situation, 2-4 verbatim chunks, 1-3 candidate sentence numbers with a reason, notice and
  per-sentence translations (`ParagraphExplanation.FromModelContent` validates chunks against the
  paragraph text, candidate indices 1..N, translations capped at the sentence count; non-object
  JSON rejected). The card opens at RevealDepth 1 with GIST, SITUATION, USEFUL CHUNKS, CLOSER
  LOOK, WHAT TO NOTICE; useful chunks are clickable rows that open a word/phrase card for that
  chunk on the entry it came from; closer-look rows are clickable and open the sentence card for
  that exact sentence (`SentenceRequested(..., sentenceIndex)` picks it among the line's eligible
  sentences). The `Translate to <lang>` button (RevealNext) reveals the already-fetched
  per-sentence translations at depth 2 (FinalDepth 2), or falls back to the keyless translator on
  the joined paragraph text; with `TranslateOnlyReplies` on paragraph cards are not translatable.
  AI error shows `✦ Try again` (RevealNext retries the paragraph call); offline shows the AI-off
  note + keyless Translate chip. Paragraph cards are lookup-only: no Save chip, `SaveCard` is a
  no-op; they do not count toward the word translation streak. Live-verified with Apple
  Intelligence (on a line the on-device model refused, error card shown) and a mock OpenAI server
  (full card, translation, cached reopen, chunk and closer-look drill-downs).
- **Replies-group card** (`RepliesGroupRequested`): opened by clicking the **dash `-` after a
  reply number** in the replies list (white like the numbers, hover gold; the number starts that
  reply's sentence card). With no reply options it shows the notice `No reply choices on screen`.
  One LLM call (or `RepliesGroupCache`, directory `replies-cache/`) receives the numbered reply
  texts and returns per-option plain meaning + tone, a `difference` line and a `notice`; the
  prompt forbids recommending an option, picking a best reply or predicting consequences.
  `RepliesGroupExplanation.FromModelContent` validates option numbers 1..N, drops duplicates/out
  of range entries and keeps model order for candidates; the card shows each original option
  with its plain meaning and tone then HOW THEY DIFFER / WHAT TO NOTICE. No translation, no
  reveal ladder, no Save chip, `SaveCard` is a no-op; `RevealNext` retries a failed call. `R`/`P`
  keyboard keys are not added (the game's own bindings stay untouched; the dashes are the mouse
  controls).
- Card layout (inline card, chat-flow): the card is a block INSIDE the transcript content
  (`_cardRoot` is a child of `_contentRect`, and doubles as `_cardContent`): `RebuildTranscript`
  inserts it directly below the entry it explains - anchored by `CardAnchorSeq` (the clicked
  entry), else the entry with the same line, else after the last entry (reply-option cards,
  newest-line cards, stale anchors) - with `CardInlineTopGap` 16 / `CardInlineBottomGap` 18
  around a 410-wide block whose backdrop overhangs 14/10/14/9. A gold vertical bar marks the
  owning entry. New lines append after the card, so it stays glued to its line; there is one
  scroll for everything (wheel anywhere over the panel / arrows / Page keys scroll the log,
  including the card; `_pendingCardScroll` brings a freshly opened card into view: line + card
  pinned to the bottom if they fit, else the card top just under the top edge; opening from a
  scrolled-up line keeps the view). The card root holds: a dark rounded backdrop
  (`(0.040,0.045,0.055)` @ 0.62), the content children (heading, quote, AI block, dictionary,
  synonyms, action chips, sentence counter chip), and a persistent `×` close button kept as the
  last sibling (top-right, outside the text flow). There is no separate card viewport, height
  cap, inner scrollbar, fade or `▾ more` cue any more. Long cards simply extend the transcript.
  Card buttons (close, action chips, `next › i / n`) are hit-tested only inside the transcript
  viewport (`UpdateCardButtons(mouse, overViewport)`). The `FROM AN EARLIER LINE` tag is no
  longer rendered. `IsChipInCardSpan` keeps the looked-up word or phrase chips gold (transcript
  and reply options). Headings keep clear of the `×`: multi-word phrases wrap at 24 bold to
  `ContentWidth - 32` with a two-line cap (shrink to 20, then ellipsis) and skip the word-level
  DICTIONARY / SYNONYMS block; a single word wider
  than `ContentWidth - 32` wraps the same way and the `base:` pill is dropped if it would cross.
  Card text measuring includes the font style in the width cache key. Card type scale (from the
  UI review polish): section labels 13 in `(0.72, 0.75, 0.78)`, gloss 17/24 with 3 senses
  (`StudyFormat.MaxSensesShown = 3`, `ClipWords` cuts at a word boundary with an ellipsis),
  POS pills 13 in 24-high pills at column x=78, body 16/22, hints 15/21, quote 17/24, GIST 20/28,
  the `Sentence` heading 26, reply-option tag 12, action/reveal chips 14 in 30-high chips,
  synonyms 15 in 26-high pills (clamped to the column width and ellipsized), phrase headings 24
  capped at two lines (shrink to 20, then ellipsis), section label→body gap 22. The offline
  caption is `AI explanation is off — add Llm.ApiKey in the plugin config.` Deliberately not
  done from ui-review-2 P1: any in-panel keyboard-hint text (`S · sentence`, `S · next`; the
  "no chrome text" rule), a card/log divider element (none exists), the 18 pt tooltip (15 pt in
  a 30-high pill is used), and wider paragraph gaps everywhere. The jump pill lives
  on the panel bottom-right just above the replies block and never shows over an open card just
  because the log can scroll (it appears with unseen lines or when no card is open).
  `EffectiveRepliesBottom(panelHeight)` keeps the 64-unit gap under the replies but shrinks it on
  short panels so replies cannot run off the top.
- Phrase card by drag: chips carry their token span in the line text. Pressing on a word and
  dragging to another word of the same line highlights the range; releasing opens the word-card
  prompt with the selected phrase as the target (WordNet has no entry, the LLM prompt accepts a
  phrase). Releasing on the same word is a normal click; dragging off the words cancels.
- Prompts v6 (`StudyPrompts`, `Version = "6"`): the word prompt asks for
  `{is_name, word_meaning (<= 2 short sentences / max 25 words, meaning in this line first),
  rephrase, translation}` and the sentence prompt for `{gist, chunks[{text, plain}], grammar,
  notice, tone, translation}`; the explanation (word_meaning, rephrase, sentence gist/chunks/
  grammar/notice/tone) is in the language being learned (`Study.LearnLanguage`, default English)
  at the learner level, and only `translation` is in the target/explanation language
  (`Study.TargetLanguage`). Both carry a `LevelGuide` chosen by `LearnerLevel`
  (`IsSimpleLevel`: A2–B1/unknown → top-2,000 words, ≤ 15 words per sentence, no grammar terms;
  B2+ → idiom/nuance allowed, structures may be named) instead of a hard-coded "simple B1".
  `OpenAiCompatibleClient` sends `max_tokens` 400 (word) / 560 (sentence) / 520 (paragraph) /
  400 (replies group); `AppleIntelligenceClient` uses the same prompts and limits through
  Foundation Models structured generation (`@Generable` word/sentence/paragraph/replies schemas in
  the helper, returned as the same JSON shapes; kinds `word`, `sentence`, `paragraph`, `replies`).
  Prompt `Version` stays `"6"` (existing word/sentence prompts unchanged; paragraph/replies use
  their own cache directories/keys built with the same version). Both cache keys include
  the normalized level, `StudyPrompts.Version`, the language being learned and the active
  model key (`apple-intelligence` for the on-device model, else `Llm.Model`), so Apple, cloud
  and different-learned-language answers never collide. No JSON response-format flag is sent to HTTP endpoints (some OpenAI-compatible
  servers reject it); parsing stays tolerant of code fences.
- Translation and grammar intents: `StudyIntent.TranslateTapped` uses `ITranslator`
  (`FreeWebTranslator`: keyless Google Translate web endpoint with `client=dict-chrome-ex`,
  since `client=gtx` answers 429 to .NET's HttpClient; nested or flat JSON responses; the same
  class implements `IDictionaryLookup` with `dt=bd` for the free web dictionary fallback),
  translates the card's line or sentence with surrounding quotes trimmed, and reports
  `StudyMsg.TranslationUpdated` (loading / answer / error) under `TRANSLATION · <LANG>`;
  reducer success also sets `RevealDepth` to the final step so the reveal is counted.
  `ExplainGrammarTapped` (kept in Core for API compatibility/tests; the panel has no visible
  chip for it since the sentence card has its own controls) on a word/phrase card opens the
  sentence card for the sentence of its line that contains the word/phrase (first eligible
  sentence when none does) and starts its LLM call immediately; on an offline sentence card
  it shows a hint (`StudyMsg.HintShown`). The jump pill is a rounded chip shown only when there are
  unseen lines or the log overflows.
- **Save + Anki export** (word/phrase and sentence cards): tapping a word or opening a card
  never writes anything. `StudyIntent.SaveCard` (the card's `Save` chip, or `Ctrl/Cmd+S` while
  any card is open; plain `S` stays the sentence card) snapshots what the card shows right then
  into `WordStore`: `BepInEx/plugins/DiscoStudy/words.json` (one small JSON file beside
  `cache/`; chosen over SQLite so the IL2CPP plugin has no native dependency on macOS or
  Windows and the Python exporter can read it directly). The file has `words` and `sentences`
  lists sharing one id counter:
  - **Word row fields:** `word`, `lemma`, `line`, `speaker`, `entryKey`
    (`conversationId:entryId`), `gloss` (up to 3 WordNet senses shown, "(pos) gloss" per line),
    `meaning` / `rephrase` / `translation` (AI fields if the AI block had answered; a keyless
    `Translate` answer is kept as `translation`), `language`, `savedAtUtc`, `status` (free-form
    `saved`; legacy files may say `learning`/`tray`, kept verbatim and ignored by the exporter).
    `SavedWordRequest.FromCard` builds the snapshot; `StudyFormat.SavedGloss` the gloss.
  - **Sentence row fields:** `sentence`, `speaker`, `line`, `entryKey`, `keyChunk` (first
    revealed chunk; empty falls back to the whole sentence cloze), `gist`, `chunks` (`text` +
    `plain` pairs, up to `SentenceExplanation.MaxChunks`), `notice` / `grammar` / `tone`,
    `translation`, `language`, `savedAtUtc`, `status`. `SavedSentenceRequest.FromCard` snapshots
    only revealed steps: step 1 gist + chunks + key chunk, step 2 notice/grammar/tone, step 3 (or
    a keyless translation) translation.
  Dedupe is `entryKey` + normalised unit (`WordStore.NormalizeWord`: trimmed, length-preserving
  simple lowercase per char, same rule in the Python exporter): saving the same word in the same
  line again (or the same sentence in the same line) is `Duplicate` ("Already saved — not added
  again."), while another line is a new row. There are **no session caps, trays, schedules or
  learning statuses** in the mod: it only mines cards (lookup + explicit Save) and every saved
  card is exported; how cards are learned is left to the reader (Anki deck options, scheduling,
  or anything else). Saving always keeps the panel open: the `Save` chip turns green
  `✓ Saved` and a green banner under the header shows `Saved ✓ — word #N in your card list.`
  (duplicate: gold `Already saved — not added again.`; failure: red note); a save made while
  the free dictionary or AI reply is still loading also keeps it open: when
  `LlmUpdated(Success)` lands for a saved word, `WordStore.UpdateAnswers` fills meaning /
  rephrase / translation; when `SentenceUpdated(Success)` lands for a saved sentence,
  `UpdateSentenceAnswers` fills the revealed gist/chunks/key chunk. Later reveals of a saved
  card update its row too (`UpdateSavedCard` on `CardRevealed` / `TranslationUpdated`), always
  only revealed fields. `StudyCard.Saved` / `SaveNote` carry that state and survive every card
  update (`WithLlm`, `WithTranslation`, `WithHint`, …); reopening a saved word or sentence card
  shows `✓ Saved` (`WordStore.Contains` / `ContainsSentence`). An empty stored status defaults
  to `saved`; any legacy status is kept verbatim and still exported. `WordStore` writes
  atomically (temp + replace), rolls back memory on any write failure and moves an unreadable
  file aside to a unique `words.json.corrupt-<time>-<rand>` (if that move fails, the next save
  copies the old bytes to such a backup before replacing it; a failed copy aborts the save).
  `AnkiExporter` (Core, mirrored by `tools/anki/export_anki.py`, pinned by Core tests and
  `tools/anki/test_export_anki.py`, cross-checked on a shared fixture) builds one note per
  saved row:
  - **Word notes** (note type `DiscoStudy Sentence Cloze`), deduped on line + word: front =
    speaker + the original line with exactly one `{{c1::…}}` around the first whole-word,
    case-insensitive match (HTML-escaped; appended cloze fallback if the word is not in the
    line); back = meaning in the target language, else the WordNet gloss, then `Simpler version`
    rephrase, then `Translation · <lang>`; tags `disco-study lang::<slug>`.
  - **Sentence notes** (note type `DiscoStudy Sentence`), deduped on line + sentence: front =
    speaker + the sentence with one `{{c1::…}}` around the key chunk (whole sentence if no
    chunk was revealed); back = `Gist`, `Breakdown` chunks (`“text” — plain`), `What to notice`,
    `Grammar`, `Tone`, `Translation · <lang>`; tags `disco-study lang::<slug>`.
  The exporter writes `disco-study.apkg` (legacy schema-11 package; both cloze models in deck
  `Disco Study`; GUID = hash(line key + normalized word/sentence)) plus a CSV fallback
  (`#columns:Text,Back Extra,Tags` header line); verified by importing into Anki's backend.
- Player's own text: the panel also shows **YOUR REPLIES** — the current reply options from
  `DialogueManager.currentConversationState.pcResponses` (polled every 10 frames, stored in
  `DialogueCapture.Options`). Each option is rendered as a tappable line whose line identity is
  the destination entry (e.g. `29:582`, speaker `You`), so the card context and the cache key are
  per option. Replies that share a destination entry (or have none) would collide on that key:
  `ReplyOptionIdentity.AssignLines` keeps the first option's destination id and gives later
  duplicates a unique negative synthetic id in the same conversation. Spoken player lines and skill-voice lines also arrive through the same
  subtitle/entry hooks as NPC lines.
- Clicking a word chip (main line or reply option) dispatches `StudyIntent.WordTapped`; the
  store computes WordNet senses (lemma via `WordForms` candidates + exception lists), then
  drives the LLM card state (`Loading` / `Success` / `Cached` / `NotConfigured` /
  `NotInitialised` / `Error`) and caches answers in
  `BepInEx/plugins/DiscoStudy/cache/<sha256>.json`. `StudyFormat` turns the card state into the
  exact card strings.
- Fonts: `Font.CreateDynamicFontFromOSFont` currently throws inside Il2CppInterop
  (`Font..ctor(Il2CppStringArray, Int32)` not found), so the built-in dynamic Arial is used.
- The game destroys our canvas on scene load even with `DontDestroyOnLoad`; the panel detects
  `_root == null` in `Update`, rebuilds itself and re-renders the current store state.
- WordNet data: `BepInEx/plugins/DiscoStudy/data/wordnet-en.tsv`, built locally with
  `tools/wordnet/build_wordnet.py` from the WordNet 3.1 dict (207k senses, 148k lemmas, ~250 ms load).
- **Apple Intelligence (macOS default when available):** `[Llm] Provider` selects the LLM:
  `auto` (default) uses Apple Intelligence when available on this Mac, else the OpenAI-compatible
  endpoint when `ApiKey` is set, else offline WordNet only; `apple` forces Apple Intelligence
  (offline if unavailable); `openai` forces the HTTP endpoint. At load the plugin probes
  `BepInEx/plugins/DiscoStudy/DiscoStudyAppleAI` (`--probe`, 8s timeout) if it is running on
  macOS; `SystemLanguageModel.default.availability == .available` means Apple Intelligence is
  on. The helper is built from `tools/apple-intelligence/DiscoStudyAppleAI.swift` by
  `scripts/build-apple-ai.sh` (arm64, min macOS 26.0; `install-macos.sh` builds/copies it).
  `ProcessAppleIntelligenceRunner` runs one helper process per completion (JSON on stdin/stdout,
  request timeout = 40s, killed on timeout/cancel); `AppleIntelligenceClient` implements
  `IExplainer` with the same prompts, and the helper uses `LanguageModelSession` + `@Generable`
  schemas for valid word/sentence fields. Failures surface as ordinary card errors (`Try again` /
  keyless Translate). `LlmSettings.AppleIntelligenceAvailable` is set by the probe;
  `ResolvedProvider` (Auto/Apple/OpenAI → Apple/OpenAI/None) drives `IsConfigured` and
  `ActiveModel`. On older macOS or a missing helper, probing simply fails and `auto` falls back
  without affecting the game.
- LLM settings live in `BepInEx/config/dev.discostudy.plugin.cfg` under `[Llm]`
  (`Provider`, `BaseUrl`, `ApiKey`, `Model`), `[Study]` (`Hotkey`, `LearnLanguage`,
  `TargetLanguage`, `LearnerLevel`, `TranslateOnlyReplies`) and `[Anki]`
  (`ConnectUrl`, empty = off; e.g. `http://127.0.0.1:8765` pushes each save to AnkiConnect).
  Except `Hotkey`/`Docked`, these are also editable live in the in-game settings overlay, which
  writes them back to the same config file (`SettingsController`). **`LearnLanguage` is the language being
  learned** (default English; game dialogue/source and `word_meaning`/rephrase/sentence
  explanation are in it); **`TargetLanguage` is the explanation/translation language**. WordNet
  and the capitalised-name skip heuristic apply only when `LearnLanguage` is English; other
  languages use installed language packs for their pair, and fall back to the keyless free web
  dictionary + translator (or the optional LLM) when no pack has the word. The keyless
  translator and free dictionary use `LearnLanguage` as source and `TargetLanguage` as target
  (including translation into English). Language packs in `data/language-packs/` are loaded at
  plugin startup and listed in Settings.
- Saved words and sentences live in `BepInEx/plugins/DiscoStudy/words.json` (explicit Save
  only; the game's text stays local and is never committed). Export:
  `python3 tools/anki/export_anki.py <path/to/words.json> --out <folder>`.

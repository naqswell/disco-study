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
tools/                     Python: pack-builder, easy-english generator, anki helpers
scripts/                   install-macos.sh, install-windows.ps1
```

### Core

Pure logic with no game references so it builds and is unit-tested in CI:

- MVI layer (`Mvi/Store.cs`) — generic `Store<TState, TIntent, TAction, TLabel>`,
  `Reducer<TState, TAction>`, `IStoreContext`, `IStore`: unidirectional data flow with a
  thread-safe `Dispatch`, pure reducers, executor callbacks for side effects, one-off labels
  and an injectable callback scheduler (immediate in tests, main-thread queue in the plugin).
  See [docs/mvi.md](mvi.md).
- `StudyStore` (`StudyStore.cs`, `StudyReducer.cs`, `StudyState.cs`, `StudyFormat.cs`) — the
  study panel model and business logic: intents (`Open`, `Close`, `WordTapped`, `SentenceRequested`,
  `TranslateTapped`, `ExplainGrammarTapped`, `SaveCard`, `DismissCard`, `BrowseStarted`,
  `FollowLatest`), actions, pure reducer, immutable `StudyState` (open flag, line, reply options,
  card, lookup generation, transcript scroll flags), WordNet/LLM/cache orchestration, and log
  labels. `IExplainer` is the thin seam over `OpenAiCompatibleClient`; `StudyDependencies` carries
  the dictionary, settings, cache, explainer, translator, config path, `WordStore` and
  `CloseAfterSave` from the plugin.
- `WordStore` + `AnkiExporter` — saved-word list (explicit Save only) and sentence-cloze note
  building. See "Save + Anki export" below.
- `DialogueTokenizer` — splits a dialogue line into word / whitespace /
  punctuation tokens with spans into the original string (used to render
  tappable words).
- `WordNetDictionary` + `WordForms` — offline dictionary lookup with morphology.
- `StudyPrompts`, `LlmExplanation`, `OpenAiCompatibleClient` (implements `IExplainer`),
  `ExplanationCache` — prompt building, response parsing, HTTP client, disk cache.
- Lookup, language packs (later steps).

### Plugin

Thin shell around the game. Compiled locally on each platform against interop
assemblies generated from the user's own game folder; never built in CI.

- Capture: Harmony patches on the dialogue / localisation text path (probe
  first: log line + speaker + entry id).
- UI: Unity UGUI canvas created at runtime; tappable words + lookup card. The view
  (`StudyPanelBehaviour`) is thin: it dispatches intents, renders `StudyState` and logs
  labels.
- Lookup: Core library (`StudyStore`); optional LLM over HTTPS with the user's own key.

## MVI architecture

The study panel follows MVI in the spirit of
[MVIKotlin](https://github.com/arkivanov/MVIKotlin); the concept-by-concept mapping is in
[docs/mvi.md](mvi.md). Data flows one way:

```
StudyPanelBehaviour (view)
  -- Dispatch(StudyIntent) -->  StudyStore
                                   |  executeIntent: side effects, WordNet, cache, async LLM
                                   v  Send(StudyAction)
                                StudyReducer (pure) --> new StudyState
                                   |
                                   +--> Observe(state)            -> view renders
                                   +--> ObserveLabels(StudyLabel) -> view logs
```

- All state and panel logic live in Core (`StudyStore`, `StudyReducer`, `StudyState`,
  `StudyFormat`) and are unit-tested with a fake `IExplainer` and a temp-directory
  `ExplanationCache`.
- Async LLM results re-enter the store as actions from a background thread
  (`context.Send`); `StudyState.LookupId` is bumped on open, close and every word tap, so a
  late answer for an older lookup is ignored by the reducer and produces no log label.
- The store calls observers through a `post` callback. The plugin's `Post` runs callbacks
  inline on the Unity main thread (same-frame UI updates for input) and queues callbacks
  posted from background threads for the next `Update`.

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
       -> StudyStore: offline pack (WordNet definitions + Wiktionary EN->XX)
       -> StudyStore: LLM (meaning in context, rephrase, translation)  [cached by line+word]
  -> Dispatch(StudyIntent.SaveCard)  [Save chip on the card or Ctrl/Cmd+S; never on tap]
       -> WordStore: words.json (dedupe line+word, session caps 8 soft / 12 hard, tray)
  -> tools/anki/export_anki.py words.json -> disco-study.apkg / disco-study.csv (Anki sentence cloze)
```

## Privacy and content rules

- No game text, extracted dialogue, generated packs, caches, saves or interop
  assemblies in git; all generated locally.
- LLM calls are optional and go only to the endpoint the user configured with
  their own key (or a local Ollama server). No telemetry.

## Study panel (in-game, macOS verified)

- Injected MonoBehaviour `StudyPanelBehaviour` (ClassInjector) is a thin view over `StudyStore`:
  it builds the UI once, maps input in `Update` to `StudyIntent`s (`Open`, `Close`,
  `WordTapped`), renders state changes and logs labels. Plugin.Load wires `StudyDependencies`
  (dictionary, settings, cache, `OpenAiCompatibleClient` as `IExplainer`, config path).
- **Mouse first, hotkeys are shortcuts only.** Every function has a visible clickable control:
  panel toggle = HUD book button; word card = click a word; phrase card = drag across words;
  sentence card = the footer `✦ Sentence card` button (opens the sentence card for the focused
  card's line / newest line, label becomes `✦ Next sentence 2/3 ›` while a multi-sentence card is
  open); cycle sentences = the card's `next › 1 / 2` chip (also the footer button); translation =
  the `Translate to <language>` chip; save a word/phrase card = the card's `Save` chip (gold,
  top-right of the AI header row; becomes a muted `✓ Saved` once in the word list); scroll =
  wheel anywhere over the panel + the scrollbar; jump to latest = the pill; close the card = the
  card's `×` button (top-right) or click the active word again; close the panel = HUD button.
  Hotkeys `H`, `Backspace`, `S`, `T`, `Ctrl/Cmd+S` (save an open word/phrase card; with any
  other card or none it does nothing and never falls through to `S`), arrows/PgUp/PgDn/Home/End
  mirror the same actions; Esc, digits, `Q`, `O`, `L` are never intercepted.
- The panel is a runtime Unity UI canvas (`ScreenSpaceOverlay`, sortingOrder 32000). CanvasScaler
  uses `ScaleWithScreenSize`, reference width 1785.6, `matchWidthOrHeight = 0` (width) - the same
  scaling rule as the game's own HUD canvas (reference 1920x1200, match width; measured from
  `Canvas.pixelRect`/`CanvasScaler`), at a constant 1.0754 ratio so every panel and HUD constant
  keeps its proportion to the game's HUD on any resolution / aspect ratio.
- **GameView rect** (`UpdateGameViewport`, polled every 10 frames): the game letterboxes the
  picture on unsupported aspect ratios (e.g. 1600x1200 4:3 -> camera pixelRect 1600x1000 at
  y=100; native 2940x1912 -> main camera 2940x1838 at y=37). A `GameView` RectTransform is kept
  equal to the main camera's `pixelRect` in canvas units and all UI lives inside it: the panel,
  the HUD strip piece and the footer button follow the letterboxed view instead of drawing into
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
  entries are dim grey, the newest entry is bright and larger (30/42 vs 26/36), the player's
  replies are the numbered orange list under the log, and a thin scroll-track + thumb sits on
  the log's right edge. There is no title, no section labels and no on-panel hints or status lines
  (hiding is `H` / the HUD book button). The lookup card opens as a compact block under the replies. Chips inside
  every entry stay tappable (gold when active). Panel background: a procedural painted texture
  generated in code (mottled dark clouds, diagonal brush streaks, vignette, faint dust/snow
  flecks, translucency in alpha) with decorative left-edge tick marks and a rotated vertical
  margin label, plus the game's right-edge trim. Auto-visibility: the panel opens by itself
  only while a conversation is active (`DialogueManager.isConversationActive`, not paused) and
  hides on the main menu, pause, world view or when dialogue ends; `H` and the HUD book button
  still open/hide it manually anywhere. The strip is translucent like the game's panel:
  rgba(9,9,10) at 78% opacity, so the world and snow show through faintly. The lookup card
  appears ON TOP of the log (definition header over the dialogue): word, WordNet senses
  (clipped: 110 chars per gloss, 3 synonyms), then the LLM help text, followed by a divider and
  the log below; the log viewport starts under the card and the newest line stays visible above
  the replies. Sizes are measured top-down each render, so a sense-heavy word like "think"
  (14 senses) can never overlap the LLM text. The jump pill sits at the transcript's top-right. Measurements
  are taken from the game's log
  (2940x1912 screenshot, 1 ref unit = 1.6465 px): strip 490 px wide and flush left, text inset
  26 px, replies inset +14 px, history 22/28, current line 26/34, reply 23/30, entry gap 12,
  hanging indent 20; colours sampled there too (panel #0E0E0E, current line / numerals
  #F5F4F1, history grey, reply text #94341A). With no card open the replies sit 222 px above
  the bottom of the strip — the same bottom gap the game's log keeps above its HUD buttons —
  so both logs line up horizontally. The log is bottom-aligned right above the replies
  (empty space stays at the top),
  wrapped lines hang-indent 24 px, replies use `1. - "…"` with hanging indent and their block
  height is measured from the wrapped options, which resizes the transcript viewport. Opening a
  card moves the replies and the transcript above it, and the divider shows only while a card is
  open. Fonts: the game's log uses a serif face, but OS fonts cannot be created in this
  IL2CPP interop build (both `Font.Internal_CreateDynamicFont` and `Internal_CreateFontFromPath`
  yield fonts with no glyphs), so the built-in dynamic font is used with the game's sizes,
  weights and colours.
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
    (3 lines/notch) and Up/Down/PgUp/PgDn/Home/End (while the pointer is over the panel or a
    card is open) scroll; scrolling up dispatches `BrowseStarted`, reaching the bottom or the
    `↓ n new lines` / `↓ Jump to latest` pill or `End` dispatches `FollowLatest`. Opening a card
    holds the view (`CardHeld`); clicking the same word again, Backspace or hiding closes it.
    Hiding (`H`, Backspace with no card, HUD button, clickable hint) keeps the transcript;
    scene teardown resets it. Not yet implemented from the doc: object pooling (window is rebuilt
    on change), draggable scrollbar, hover-hold, `LATEST` tag.
- HUD entry point: `StudyHudButton` mimics the game's own bottom-right HUD strip. A procedural
  strip piece (`BuildHudStripSprite`, 165x135: near-black translucent fill sampled from the game
  strip, slightly rising ragged top edge, lighter top/bottom rims, faint noise and scratches)
  extends the game's strip to the left (100x82 units, anchored `-HudStripRight/-HudStripBottom`,
  overlapping the game's strip left edge at ~715 units from the right). On it sits a line-art open
  book glyph (`BuildBookIconSprite`, 144 px alpha mask from signed distances to strokes, 44 units)
  in the same warm grey as the game's icons (149,139,127), on the game's icon pitch (~111 units
  left of the first game icon at `-HudIconCenterRight/-HudIconCenterBottom = 739/66.5`). Hover
  brightens the icon; while the panel is open the icon turns gold with a short gold underline.
  Visibility follows the game's HUD strip: `IsGameHudMenuVisible()` checks
  `HudMenuController.Current != null && activeInHierarchy && canvasGroup.alpha > 0.05`
  (`HudMenuController` stays active for the strip in the character-sheet views while
  `HudController` goes inactive), polled every 10 frames in `UpdateHudVisibility()`; the button is
  hidden in the main menu, loading screens, pause menu and other pages that hide the strip, and
  shows again in the world, in dialogue and in the character sheet. Clicking toggles the panel.
- Sentence card (S key, pointer over the panel or a card open): `SentenceSplitter` splits the
  focused card's line (or the newest line) into sentences; pressing S again cycles them.
  `StudyIntent.SentenceRequested` builds a `StudyCard` with `Scope = Sentence` (same card slot,
  `LookupId` invalidation); `IExplainer.ExplainSentenceAsync` returns a `SentenceExplanation`
  (gist, clauses, tone, grammar, notice, translation) parsed from JSON and cached in
  `SentenceCache`; `StudyAction.SentenceUpdated` applies the result. The card renders the
  sentence in a blue-bar quote and, when the LLM is configured, GIST / CLAUSES / GRAMMAR /
  WHAT TO NOTICE / TONE / TRANSLATION sections with the same chips as the word card; offline it
  shows the muted chips + config hint. Phrase cards still route through the word-card prompt.
- Card layout (inline card, chat-flow): the card is a block INSIDE the transcript content
  (`_cardRoot` is a child of `_contentRect`, and doubles as `_cardContent`): `RebuildTranscript`
  inserts it directly below the entry it explains - anchored by `CardAnchorSeq` (the clicked
  entry), else the entry with the same line, else after the last entry (reply-option cards,
  newest-line cards, stale anchors) - with `CardInlineTopGap` 16 / `CardInlineBottomGap` 18
  around a 490-wide block whose backdrop overhangs 14/10/14/9. A gold vertical bar marks the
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
  and reply options). Headings keep clear of the `×`: multi-word phrases wrap at 22 bold to
  `ContentWidth - 32` and skip the word-level DICTIONARY / SYNONYMS block; a single word wider
  than `ContentWidth - 32` wraps the same way and the `base:` pill is dropped if it would cross.
  Card text measuring includes the font style in the width cache key. The jump pill lives on the
  panel bottom-right just above the replies block and never shows over an open card just because
  the log can scroll (it appears with unseen lines or when no card is open).
  `EffectiveRepliesBottom(panelHeight)` keeps the 64-unit gap under the replies but shrinks it on
  short panels so replies cannot run off the top.
- Phrase card by drag: chips carry their token span in the line text. Pressing on a word and
  dragging to another word of the same line highlights the range; releasing opens the word-card
  prompt with the selected phrase as the target (WordNet has no entry, the LLM prompt accepts a
  phrase). Releasing on the same word is a normal click; dragging off the words cancels.
- Prompt sizes: v3 prompts ask for compact answers (word: word_meaning <= 25 words, one-sentence
  rephrase and translation; sentence: gist <= 30 words, 2-4 short verbatim chunks, one-line
  tone/grammar/notice, <= 2-sentence translation) and the client sends `max_tokens` (400 word /
  560 sentence). Both cache keys include the normalized learner level and `StudyPrompts.Version`.
  Offline cards show only the keyless `Translate to <language>` action chip (hidden while a
  translation is loading; a second tap while loading is ignored) and a short note instead of
  `Explain grammar`.
- Translation and grammar chips: `StudyIntent.TranslateTapped` / `ExplainGrammarTapped` (the
  card's `Translate to <language>` / `Explain grammar` action chips, or the `T` key). Translation
  uses `ITranslator` (`FreeWebTranslator`: keyless Google Translate web endpoint with
  `client=dict-chrome-ex`, since `client=gtx` answers 429 to .NET's HttpClient; nested or flat JSON
  responses), translates the card's line or sentence with surrounding quotes trimmed, and reports
  `StudyAction.TranslationUpdated` (loading / answer / error) shown under `TRANSLATION · <LANG>`.
  `Explain grammar` on a word/phrase card opens the sentence card for its line; on an offline
  sentence card it shows a hint (`StudyAction.HintShown`). The jump pill is a rounded chip shown
  only when there are unseen lines or the log overflows.
- **Save + Anki export** (word and phrase cards; sentence-card saving is not wired yet):
  tapping a word or opening a card never writes anything. `StudyIntent.SaveCard` (the card's
  `Save` chip, or `Ctrl/Cmd+S` while a word-scope card is open; plain `S` stays the sentence
  card) snapshots what the card shows right then into `WordStore`:
  `BepInEx/plugins/DiscoStudy/words.json` (one small JSON file beside `cache/`; chosen over
  SQLite so the IL2CPP plugin has no native dependency on macOS or Windows and the Python
  exporter can read it directly). Row fields: `word`, `lemma`, `line`, `speaker`, `entryKey`
  (`conversationId:entryId`), `gloss` (up to 2 WordNet senses shown, "(pos) gloss" per line),
  `meaning` / `rephrase` / `translation` (AI fields if the AI block had answered; a keyless
  `Translate` answer is kept as `translation`), `language`, `savedAtUtc`, `status` (`learning` |
  `tray`). `SavedWordRequest.FromCard` builds the snapshot; `StudyFormat.SavedGloss` the gloss.
  Dedupe is `entryKey` + normalised word (`WordStore.NormalizeWord`: trimmed, length-preserving
  simple lowercase per char, same rule in the Python exporter): saving the same word in the
  same line again is `Duplicate` ("Already saved — not added again."), the same word in another
  line is a new row. Session = a block of play; a 20-minute gap since the last save starts a new
  one; a game restart inside the window continues the session (on load `WordStore` restores the
  last save time and the deck / tray counts of the trailing block of saves). Saves 1–8 go to the
  deck (`learning`); saves 9–12 go to the recap tray (`tray`, kept only if kept at the recap,
  excluded from the Anki export); the 13th is refused (`SessionFull`, note on the card).
  With `[Study] CloseAfterSave` (default true) a clean deck save hides the panel right away
  (`PanelClosed`); tray / duplicate / full outcomes keep it open and show the note under the AI
  header, and a save made while the AI reply is still loading also keeps it open: when
  `LlmUpdated(Success)` lands for the saved card, `WordStore.UpdateAnswers` fills the row's
  meaning / rephrase / translation. `StudyCard.Saved` / `SaveNote` carry that state and survive
  every card update (`WithLlm`, `WithTranslation`, `WithHint`, …); reopening the card for a
  saved word shows `✓ Saved` (looked up via `WordStore.Contains`). Only an empty status defaults
  to `learning`; any other stored status is kept verbatim and never exported. `WordStore` writes
  atomically (temp + replace), rolls back memory on any write failure and moves an unreadable
  file aside to a unique `words.json.corrupt-<time>-<rand>` (if that move fails, the next save
  copies the old bytes to such a backup before replacing it; a failed copy aborts the save).
  `AnkiExporter` (Core, mirrored by `tools/anki/export_anki.py`, pinned by Core tests and
  `tools/anki/test_export_anki.py`, cross-checked on a shared fixture) builds
  one note per `learning` row, deduped on line + word: front = speaker + the original line with
  exactly one `{{c1::…}}` around the first whole-word, case-insensitive match (HTML-escaped;
  appended cloze fallback if the word is not in the line); back = meaning in the target
  language, else the WordNet gloss, then `Plain English` rephrase, then `Translation · <lang>`;
  tags `disco-study lang::<slug>`. The exporter writes `disco-study.apkg` (legacy schema-11
  package: note type `DiscoStudy Sentence Cloze`, cloze model, deck `Disco Study`) plus a CSV
  fallback (`#columns:Text,Back Extra,Tags` header line); verified by importing into Anki's
  backend (cloze renders `[...]`, re-import dedupes by GUID = hash(entryKey + word)).
- Player's own text: the panel also shows **YOUR REPLIES** — the current reply options from
  `DialogueManager.currentConversationState.pcResponses` (polled every 10 frames, stored in
  `DialogueCapture.Options`). Each option is rendered as a tappable line whose line identity is
  the destination entry (e.g. `29:582`, speaker `You`), so the card context and the cache key are
  per option. Spoken player lines and skill-voice lines also arrive through the same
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
- LLM settings live in `BepInEx/config/dev.discostudy.plugin.cfg` under `[Llm]`
  (`BaseUrl`, `ApiKey`, `Model`) and `[Study]` (`Hotkey`, `TargetLanguage`, `LearnerLevel`,
  `CloseAfterSave`).
- Saved words live in `BepInEx/plugins/DiscoStudy/words.json` (explicit Save only; the game's
  text stays local and is never committed). Export:
  `python3 tools/anki/export_anki.py <path/to/words.json> --out <folder>`.

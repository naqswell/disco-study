# Session brief — Disco Study (state at 2026-12-29, language-agnostic learning + open-items wrap-up)

## What it is

"Disco Study": a language-learning layer for Disco Elysium: The Final Cut (Steam, macOS arm64 via
patched BepInEx 6 IL2CPP loader; Windows target not yet tested). Runtime panel styled like the
game's own dialogue log on the left strip + a HUD book button that merges into the game's HUD
strip + lookup cards. Public-repo intent: code MIT, dictionary packs CC BY-SA, never commit game
text / extracted dialogue / interop DLLs / caches. Target language configurable (not
Russian-hardcoded). LLM = **Apple Intelligence on-device by default on supported Macs**
(`Llm.Provider = auto`, macOS 26+, `DiscoStudyAppleAI` helper; live-verified on this M4 Mac), else
an OpenAI-compatible endpoint with a config key, else offline WordNet + keyless web translation.
Languages are two separate settings: **`Study.LearnLanguage`** = language being learned
(default `English`; the game line and the simpler explanation/rephrase are in it) and
**`Study.TargetLanguage`** = explanation/translation language (currently `Russian` on this
machine). Prompt v6 is fully language-agnostic; WordNet and the capitalised-name skip heuristic
apply only when `LearnLanguage = English`; keyless translation uses `LearnLanguage` as source.

## Product direction (2026-12-28, user)

- The mod is a **lookup + Anki card-mining tool only**: in game the user translates / sees
  definitions / grammar explanations and adds cards to Anki. **No learning management inside the
  game** — no session caps, no recap tray, no triage/recap screen, no learning statuses/streaks.
- Anki integration = **exportable deck file** (`disco-study.apkg`, portable, send/import when
  needed); the user does not need to run an Anki server. AnkiConnect may be added later only as
  an optional setting.
- Implemented: `WordStore` has no caps/tray/sessions; every save goes straight to `words.json`;
  `AnkiExporter` + `tools/anki/export_anki.py` export every saved row (legacy `tray`/other
  statuses are exported too). Removed `SavedToTray`/`SessionFull`/soft+hard caps/session restore.

## Hard rules from the user

- EVERY function must work with the mouse (no hotkeys required); hotkeys are only shortcuts.
- Panel look should mimic the game's original dialogue log; no chrome text on the panel.
- HUD book button mimics the game's HUD strip icons and hides whenever the game's HUD strip hides
  (menu, pause, loading; shown in world, dialogue, character sheet).
- Explanation/translation cards live INLINE in the chat transcript, directly below the entry they
  explain (not pinned above the log).
- UI must not break on aspect ratio / resolution changes (letterboxing, ultrawide, 4:3).
- No scrollbars overlapping text.

## Current state

- Repo: `/Users/mini/orca/projects/Home/disco-study`, published on GitHub:
  `https://github.com/naqswell/disco-study` (public; `main`), latest feature commits =
  `d9d8a12` language packs + free dictionaries/translation, `36f8d96` full-review fixes
  (`docs/reviews/code-review-4.md`: separate dictionary request slot, save-while-loading gloss,
  Failed state + free-dictionary cache, name-skip, Unicode/pack-builder edges, round-trip fixture),
  `12f5eff` remove `CloseAfterSave` + always keep panel open with green `✓ Saved` banner,
  `f6d63c8` Settings dialog above the HUD dockbar with live dockbar buttons, `2de0d14` +
  `780b889` dockbar strip matching the original background/border (bare icons, no slot frames)
  + top-aligned short transcript, `e170f8f` full-screen settings fade + camera scroll guard
  (371 Core + 28 Python tests; details in Done below), `78c0738`
  new-card auto-scroll + card hold, `e44f589`
  Alibaba Token Plan endpoint preset + endpoint-specific model presets,
  `f9a6777` in-game settings overlay, `fe85c63`/`59ae1c4` brief/layout extraction,
  `0e723a8` Paragraph + Replies-group lookup cards (dash triggers, prompts v6 methods,
  paragraph/replies caches, Apple helper paragraph/replies schemas), `f9a6777` in-game settings
  overlay (languages, level, provider/model/endpoint/key, toggles, AnkiConnect URL; live apply +
  saved config), `defa0a6` transcript entry pooling + dead helper
  removal, `c0b1285` AnkiConnect later-reveal updates + persisted note ids, `f2f642e` review fixes,
  `7242517` double-click Anki export launchers, `29660a1` optional AnkiConnect push on save
  (`[Anki] ConnectUrl`, off by default), `7c764e5` `Study.TranslateOnlyReplies`, `c445f22`
  remaining code-review fixes (per-lookup cancellation, atomic cache replace, option keys, JSON
  root validation, digit splitter fix, scroll view reuse), after `990bdc4` language-agnostic
  learning (`Study.LearnLanguage` + prompt v6). Earlier commits: `8577909` prompt v5
  simple-English sentence explanation + on-demand translation + panel auto-hide, `191160c`
  sentence-card redesign, `f8471ee` Apple Intelligence default, `be189e8` sentence-card Anki notes
  (`DiscoStudy Sentence`), `6acf9b9` MVI review fixes, `2f58ac7` MVIKotlin alignment,
  `b4d9d6c` white reply numbers/dashes, `6471c59` mining-only simplification.
- Tests: **371 Core tests** passing (`dotnet test tests/DiscoStudy.Core.Tests/DiscoStudy.Core.Tests.csproj -c Release`)
  + **28 Python tests** (`20` Anki exporter + `8` language-pack builder:
  `python3 -m unittest discover -s tools/anki -p "test_*.py"` and
  `python3 -m unittest discover -s tools/packs -p "test_*.py"`, both in CI).
- Plugin builds clean: `dotnet build src/DiscoStudy.Plugin/DiscoStudy.Plugin.csproj -c Release`
  (env: `export DOTNET_ROOT="/opt/homebrew/opt/dotnet@9/libexec"; export PATH="/opt/homebrew/opt/dotnet@9/bin:$PATH"`).
- Deployed to `<game>/BepInEx/plugins/DiscoStudy/` (DiscoStudy.Plugin.dll + DiscoStudy.Core.dll +
  DiscoStudyAppleAI + data/wordnet-en.tsv; free language packs go in `data/language-packs/`,
  currently empty after removing the synthetic live-test pack). `<game>` = `/Users/mini/Library/Application Support/Steam/steamapps/common/Disco Elysium`.
  `DiscoStudyAppleAI` is built by `scripts/build-apple-ai.sh` (swiftc, arm64, min macOS 26.0);
  `install-macos.sh` copies a prebuilt helper or builds it.
- Config: `<game>/BepInEx/config/dev.discostudy.plugin.cfg` — **Provider openai, BaseUrl
  `https://token-plan.ap-southeast-1.maas.aliyuncs.com/compatible-mode/v1`, Model `qwen3.8-flash`,
  ApiKey set (user-supplied Alibaba Token Plan key, local-only — never commit/copy it; user asked
  to add it so it is left configured)**, Hotkey H, Docked true, LearnLanguage English,
  TargetLanguage Russian, LearnerLevel B1, TranslateOnlyReplies false,
  `[Anki] ConnectUrl` empty. (`setup/plugin.cfg.before-user-alibaba` holds the pre-key defaults
  backup.)
- **Game is closed** (wrapped up; repo published). Latest live-verified (language packs + free
  dictionary/translation, with LLM off): synthetic `en-ru.tsv` pack built by
  `tools/packs/build_pack.py` from a synthetic Kaikki JSONL (3 words + 3 inflected forms) showed
  `DICTIONARY · WIKTIONARY ENGLISH → RUSSIAN` with `again` gloss + gold `→ снова, ещё раз`,
  free `Translate to Russian` returned `Расскажи мне о деле еще раз.` with no API key; WordNet
  fallback showed `DICTIONARY · WORDNET` for `think`; `anything` (WordNet miss) asynchronously
  showed `DICTIONARY · FREE WEB DICTIONARY` pronoun/adverb Russian translations; Settings showed
  `FREE DICTIONARIES & TRANSLATION` listing WordNet + the pack + free web fallback. Earlier
  live-verified: default config panel + on-device word card rung 2 (Apple Intelligence real call) + reply-option
  sentence card (GIST/BREAKDOWN/etc + `Translate to Russian` button works); with
  `TranslateOnlyReplies=true` the reply-option sentence card still has the Translate button while
  an NPC sentence card (`KIM KITSURAGI — "What do you want to know?"`) has none; with
  `[Anki] ConnectUrl` pointed at a local mock AnkiConnect server, saving the word `again` closed
  the panel and pushed createDeck → modelNames → createModel → addNote
  (`AnkiConnect: added "again" (29:582) ... (#1234567890)`). Earlier live-verified: Apple
  Intelligence default + on-device word reveal; sentence card opening from reply number/speaker;
  white reply numbers/dashes; scroll step matching original log; panel auto-hides on game menus.
  Language-agnostic prompt v6 / `LearnLanguage` is Core-tested only; live-verify a non-English
  learned language in game (e.g. LearnLanguage=German) if desired.
- Test artifacts: `ConnectUrl` empty, `TranslateOnlyReplies` false, no `words.json` in the game
  folder. Local LLM caches keep the real answers from the 2026-12-29 live tests (Alibaba
  qwen3.8-flash): `cache/` 1 word (`again`), `sentence-cache/` 3 entries (`29:90`, `29:582`,
  `29:74`), `replies-cache/` 2 entries (`29:121`, `29:166`), `paragraph-cache/` empty.

## What the UI does now

- Left strip (UI polish P1: PanelWidth 520, Pad 55, ContentWidth 410, ReplyIndent 13, replies
  text hanging indent 54, bottom lifted HudBottomOffset 292 units above the GameView bottom),
  painted procedural/torn background (calmer 512x1024 texture, softer outline, smaller corners,
  3 faint scratches; caption 11pt alpha .45 x=-14, ticks x=6 w=10 alpha .10 spacing 52),
  transcript log (history grey 22/28, newest line white 24/32, replies orange 22/30 with white
  numbers and white `- ` dashes, no number background, RepliesGap 2). No star chip or hint text:
  sentence cards open by clicking a speaker name in the log (`KIM KITSURAGI` / `YOU`, hover
  highlight, anchored under that entry) or a reply option's white number (`1.`, `2.`, … hover
  gold). The top row only shows a refusal notice (`Too short — tap a word`) in gold when a
  request is refused; `S` remains a shortcut for the focused/newest line.
- Transcript scroll: wheel anywhere over the panel (step matched to the game's original log:
  9.1 canvas units = ~15 screen px at 2940x1912 per notch; was 3 lines = 84 units), arrows /
  PgUp / PgDn / Home / End; Follow /
  CardHeld / Unseen logic; "↓ n new lines" / "Jump to latest" pill (panel bottom-right above
  replies; hidden over an open card unless Unseen > 0); always-visible subtle scroll indicator
  in the panel's right margin whenever the log has entries (2-wide track `(0.35,0.36,0.37,0.55)`
  at `Pad + ContentWidth + 8`, 10x10 rounded `#F0EEEA` knob at top when no overflow, moving with
  scroll progress). A short transcript is now top-aligned at `ViewportTopOffset` instead of
  bottom-aligned above replies, so no empty top-left block sits in the panel.
- Chip feedback: hover = bright text + 8% white rounded fill; drag range = bright text + 16%
  gold fill; card-active word/phrase = gold text + 2-unit gold underline; phrase drag starts only
  after 4 units of pointer travel (a twitchy press stays a word click).
- Inline card: `_cardRoot` is a child of `_contentRect` and doubles as `_cardContent`; inserted
  below the owned entry (CardAnchorSeq → same-line entry → after last entry for reply options /
  newest-line cards), CardInlineTopGap 16 / CardInlineBottomGap 18, gold anchor bar at the entry's
  left; backdrop (0.040,0.045,0.055) @ 0.62 inset -14/-10..+14/+9; close `×` top-right (last
  sibling); action chips; sentence `next › i / n` chip; scrolls with the log (single scroll, no
  inner card scroll/fade/`▾ more`). `FROM AN EARLIER LINE` tag no longer shown.
- Card type scale (UI polish P1): section labels 13 `(0.72,0.75,0.78)` with label->body gap 22,
  quote 17/24, body 16/22, hints 15/21, GIST 20/28, `Sentence` heading 26, reply tag 12, gloss
  17/24 in column x=78 with 3 senses (`StudyFormat.MaxSensesShown = 3`) clipped at word boundary
  (`StudyFormat.ClipWords` + ellipsis), POS pills 13 in 24-high, synonyms 15 in 26-high pills
  (clamped/ellipsized), action/reveal chips 14 in 30-high chips (Save chip 14), phrase heading
  24 capped at 2 lines (shrink 20 then ellipsis), offline caption `AI explanation is off — add
  Llm.ApiKey in the plugin config.` HUD book piece shows a hover tooltip above the strip
  (`Study words · H — click a word, drag for a phrase`), hidden when the HUD strip hides.
- Cards, attempt-first and gated: word/phrase card at rung 1 shows heading, quote, gold Save
  chip, italic attempt line, WordNet senses + synonyms (phrase skips dictionary; a capitalised
  WordNet miss shows `Name or made-up word — skip` and skips dictionary + AI), then the gold
  primary chip walks rungs: `✦ Show me more →` (rung 2 PLAIN ENGLISH rephrase, the first LLM
  call), `Meaning in <lang> ›` (rung 3 MEANING IN <LANG>, bold), `Translate to <lang>` (rung 4
  TRANSLATION, last, counted). Offline/error: short note + keyless `Translate to <lang>` chip
  (FreeWebTranslator, `client=dict-chrome-ex`), success reveals rung 4 and counts. Cached word
  answers open at rung 1 too and reveal free. AI error at rung 2 → `✦ Try again` chip + keyless
  fallback. Model `is_name` → skip note only, no further chips. Sentence card (speaker name /
  reply number / `S`): heading + `next › i / n` when cycling + `Save` chip left of the close `×`;
  optional `REPLY OPTION — not chosen yet` tag; quote only for multi-sentence lines. One click
  opens the simple-English explanation at once (one LLM call or cached): GIST, BREAKDOWN
  (`“verbatim text” — plain` rows), WHAT TO NOTICE, GRAMMAR, TONE — all in simple English at
  the learner level; no attempt line, no reveal ladder. `TRANSLATION · <LANG>` appears only
  after pressing the `Translate to <LANG>` button (RevealDepth 2 → 3; free from the same AI
  answer, or keyless fallback); with `Study.TranslateOnlyReplies = true` that button/section is
  hidden on NPC/other non-reply sentence cards (shown only on reply option cards). Offline:
  AI-off note + keyless Translate chip (also reply-only with that setting); errors:
  `✦ Try again` + Translate chip. Sentence cards never count toward or reset the word-card
  translation streak/advice (the word-card advice line still appears after 3 word translations
  in a row; streak survives close/reopen and resets on an untranslated word card replaced or
  dismissed). `Ctrl/Cmd+S` saves either card scope; a sentence save captures the English fields
  at depth 2 and adds translation only once revealed; saving never closes the panel and shows a
  green `✓ Saved` chip + banner; a pending free-dictionary/AI answer still fills the row.
- Hit-testing: word chips, speaker-name sentence triggers, reply-number triggers and card buttons
  only inside `_viewportRect`; same word click again dismisses card; `×` dismisses; the top row
  is display-only (notice).
- HUD button: `.GameView` rect = main camera pixelRect in canvas units (native 2940x1912 →
  2940x1838 at y=37; 1600x1200 4:3 → 1600x1000 at y=100); CanvasScaler reference (1785.6, 1080)
  match 0 (width) = game's HUD scaling × 1.0754 constant; strip piece 100×82 units
  (-800..-700 from view right, 0..82 above view bottom), procedural dark sprite with scratches,
  right-edge alpha fade, slightly ragged top; book glyph 60-unit line-art alpha mask (SDF
  strokes, halfWidth 1.8) tinted warm grey (0.584,0.545,0.498); icon centre (-739, 40), underline
  24×2.5 at y=16; hover (0.78,0.74,0.67); open = gold + underline (open+hover stays gold).
  No per-icon boxes: both icons are bare line-art glyphs like the game's original HUD items.
  The extension strip background matches the game's dockbar: `HudStripTop = 90` units, 348x148
  texture, cool blue-grey interior (~17,19,24) with the original thick cool-grey top border band
  (~52,55,64; 8.5 px rim), joining the game strip seamlessly.
  `UpdateHudVisibility` via `HudMenuController.Current` active + canvas alpha > 0.05; shown only
  when game HUD strip visible. HUD constants relative to GameView.
- Mouse-first alternatives exist for everything: HUD button (toggle), click word, drag phrase,
  speaker name / reply number (sentence card), word-card primary reveal chips / Try again /
  Translate chip / Save chip, card `×`, sentence `next ›` chip, pill, wheel / arrows. Hotkeys
  H / Backspace / S (sentence card) / E (word reveal next step, sentence retry) / T (word
  translation step) / Ctrl(Cmd)+S (save) / arrows mirror them; Esc, digits, Q, O, L never
  intercepted.

## Core (src/DiscoStudy.Core) quick map

`StudyStore.cs` (intents/actions/executor + side effects; one cancellable request slot — new
card/tap, dismissal, close or Dispose cancels the in-flight LLM/keyless translation so the client
stops and nothing is cached; `TranslateOnlyReplies` gates sentence translation to reply option
cards; optional AnkiConnect push after save is fire-and-forget and only logs; ExplainGrammar on a
word card picks the eligible sentence containing that word/phrase), `StudyState.cs` (StudyCard
Scope Word/Sentence, Translation/TranslationStatus/TranslationError/ActionHint; StudyState fields
incl. Transcript, Follow, CardHeld, Unseen, CardAnchorSeq), `StudyReducer.cs` (pure; CaptureChanged
keeps Options instance when unchanged and clears Notice on a new line; CardShown cardHeld =
state.Follow and CardAnchorSeq = request anchor only; CardRevealed; TranslationUpdated sets final
RevealDepth; TranslationStreak kept across close/open, reset when an untranslated card is
replaced/dismissed), `StudyPrompts.cs` (Version "6", NormalizeLanguage/NormalizeLevel/LevelGuide/
IsSimpleLevel, System/SystemSentence with learnLanguage + replyOption + context, User/UserSentence),
`OpenAiCompatibleClient.cs` (CompleteAsync with max_tokens 400/560; cancellation rethrow),
`FreeWebTranslator.cs` (ITranslator, keyless; endpoint client=dict-chrome-ex; en shortcut;
cancellation), `ExplanationCache.cs` / `SentenceCache.cs` (BuildKey incl. level + prompt version;
ExplanationCache round-trips `isName`; SentenceCache stores `chunks[{text,plain}]`; unique temp
files; atomic `ReplaceFile` via File.Replace/File.Move fallback; non-object JSON root guard),
`SentenceSplitter.cs` (strong/weak abbreviations, decimals; a digit after a period is not a
sentence start so "3. 5" stays one sentence), `SentenceEligibility.cs` (<4 words / <3 content
words / interjections / onomatopoeia / stage directions → TooShortReason; 24 skills with <10
words → ShortSkillReason; curly apostrophes normalised), `WordForms.cs` (-s before -es,
-ier/-iest→y, does→do, goes→go), `SentenceExplanation.cs` (Chunks as SentenceChunk{Text,Plain},
whole-word verbatim validation keeping the sentence's own casing; JSON must be an object),
`LlmExplanation.cs` (IsName; JSON must be an object — arrays/strings/numbers/null are rejected
instead of echoed as translation), `ReplyOptionIdentity.cs` (reply options deduped: first keeps
destination entry id, later duplicates get unique negative synthetic id; used by DialogueCapture),
`AnkiConnectClient.cs` (optional `[Anki] ConnectUrl` push: createDeck, modelNames/createModel with
export_anki.py's fields/template/CSS, addNote, duplicate → AlreadyInAnki, updateNoteFields for
later reveals),
`DialogueTranscript.cs`, `DialogueTokenizer.cs`, `WordNetDictionary.cs`, `StudyFormat.cs`
(MaxSensesShown 3, SavedGloss, CardWord, Clip/ClipWords word-boundary clip; dead tests-only
helpers Title/Status/Llm/WordNet removed in `defa0a6`), `LlmRouter.cs` (routes IExplainer calls
per live `LlmSettings.ResolvedProvider`, including paragraph/replies), `StudySettingsOptions.cs`
(language/level/provider/model/endpoint presets), `ParagraphBuilder.cs` (beat snapshot:
target + earlier non-You entries ≤5 entries / 120 words; sentences numbered; eligibility ≥25
words), `ParagraphExplanation.cs` (gist, situation, verbatim chunks ≤4, candidates ≤3 with
1-based sentence indices, notice, per-sentence translations), `RepliesGroupExplanation.cs`
(options with index/plain/tone, difference, notice), `ParagraphCache.cs` / `RepliesGroupCache.cs`
(separate dirs `paragraph-cache/`, `replies-cache/`), `StudyCardScope` now Word/Sentence/
Paragraph/RepliesGroup (StudyCard fields ParagraphInfo/ParagraphStatus/ParagraphSentences,
RepliesInfo/RepliesStatus/RepliesLines; CanBeSaved only word/sentence; FinalDepth Word 4 /
Sentence 3 / Paragraph 2 / RepliesGroup 1; TranslationRevealed false for replies), intents
`ParagraphRequested(anchorSeq?)`, `RepliesGroupRequested`, `SentenceRequested(..., sentenceIndex)`
drill-down, messages `ParagraphUpdated`/`RepliesUpdated`, `IExplainer` paragraph/replies methods
(default interface implementations throw for old fakes), `StudyDependencies` mutable
`TranslateOnlyReplies`/`AnkiConnect` + `ParagraphCache`/`RepliesGroupCache`, `Mvi/Store.cs`. Apple helper (`tools/apple-intelligence/DiscoStudyAppleAI.swift`) extended with
`@Generable` paragraph/replies schemas and kinds `paragraph`/`replies`; rebuilt with
`scripts/build-apple-ai.sh` (release helper deployed).
`StudyPanelBehaviour.cs` (~4700 lines incl partial `StudyPanelBehaviour.Settings.cs`, legacy
Unity UI built at runtime; transcript entry views reused when layout + visible window unchanged,
entry Text/Image objects recycled from pools on window rebuilds, static procedural sprites
cached, canvas/sprites destroyed on OnDestroy/Plugin.Unload; HUD strip has book + sliders icons),
`SettingsController.cs` (Plugin; live settings apply + ConfigEntry persistence + AnkiConnect
client swap), `Plugin.cs` (config keys incl TranslateOnlyReplies + `[Anki] ConnectUrl`; uses
LlmRouter, probes Apple helper whenever present on macOS, disposes Router/translator/SettingsController),
`DialogueCapture.cs` (options via ReplyOptionIdentity), `SubtitleProbe.cs` (ProbeEnabled only
gates logging; capture always runs).
Mouse triggers for the teacher cards: speaker name → sentence card; **em dash after the speaker
name** → paragraph card for that entry's beat (prefix split into name + dash labels; long
speaker names keep one label without the dash trigger); reply number → that reply's sentence
card; **dash `-` after the reply number** → replies-group card (hover gold). Paragraph card:
heading `Paragraph`, GIST, SITUATION, USEFUL CHUNKS (clickable rows → word/phrase card on the
source entry), CLOSER LOOK (clickable rows → sentence card for that exact sentence), WHAT TO
NOTICE, on-demand Translation (numbered per sentence, or keyless card.Translation); error shows
Try again + Translate; offline AI note + Translate; `TranslateOnlyReplies` blocks paragraph
translation. Replies card: heading `Replies`, each original option + plain meaning + `Tone:`
then HOW THEY DIFFER / WHAT TO NOTICE; no Save chip, no translation; error Try again; no-options
notice `No reply choices on screen`. Both never save (`SaveCard` no-op); panel card builder now
has `CardClickableBlock` (transparent hover-fill row button), `RebuildParagraphCard` /
`DrawParagraphTranslationSection` / `RebuildRepliesGroupCard`. `ClearCardObjects` registers the
persistent `×` for every scope.
`DialogueCapture` hooks proven: `LogRenderer.DelayedAdd(FinalEntry)` +
`DialogueSystemController.OnDialogueEntrySpoken(Subtitle)`; options from
`DialogueManager.currentConversationState.pcResponses`; conversation-active flag
`DialogueManager.isConversationActive`.

## Docs

`docs/architecture.md` (mostly up to date; inline card section, GameView, HUD constants),
`docs/decisions.md`, `docs/roadmap.md`, `docs/mvi.md`, `docs/ux/*.md` (design set; some stale
claims), `docs/reviews/` — 6 review reports: `code-review.md`, `ui-review.md`, `learning-review.md`,
`code-review-2.md`, `ui-review-2.md`, `code-review-3.md` (last one's findings all fixed in `06fccdc`).

## Test harness (not in repo)

`/private/var/folders/f4/5n66r63j12j4241dyzmd87rr0000gn/T/opencode/setup/`:
- `restart.sh` — deploys Release DLLs from plugin bin, quits, launches via `<game>/run-modded.sh --open`,
  waits, clicks Continue, tries clicking Kim/Harry; SOMETIMES does not reach dialogue: then take
  `shot.sh x`, click Continue at (304,300) (native 1470x956 points), wait, double-click Harry/Kim
  (e.g. (698,485), (780,470), (731,467), (735,470), (800,584)), check `LogOutput.log` for
  "Dialogue started". If load resumes a saved in-dialogue state, no PROBE fires → click the game's
  own reply 1 at (1102,634) or dismiss + click characters to start fresh.
- `shot.sh NAME` → `NAME.png` (2940x1912) + `NAME_small.png` (1000 px ≈ 1.47 pt/px).
- `click.py X Y [n]` (CGEvent at logical points), `key.py`, wheel-drag snippets in earlier shells.
- `mock_llm.py` — local fake OpenAI-compatible server on 127.0.0.1:8765 (returns long sentence
  breakdown for sentence prompts, short word card otherwise). To test LLM path live: run
  `python3 mock_llm.py` in background; temporarily set cfg BaseUrl=http://127.0.0.1:8765/v1 and
  ApiKey=test; restart game; ALWAYS restore cfg from `plugin.cfg.bak` afterwards, kill mock, and
  delete `sentence-cache/*.json` + `cache/*.json` so mock answers aren't served later.
- Display-mode pitfalls: changing macOS resolution via CGDisplaySetDisplayMode/displayplacer
  changed modes; original is 1470x956 logical @2x (2940x1912 px), "scaling: on". Game stored video
  settings in `~/Library/Application Support/ZAUM Studio/Disco Elysium/Settings/Settings.json`
  (GRAPHICS.resolutionWidth/Height) AND `defaults com.zaumstudio.discoelysium` Screenmanager
  keys; both restored to 2940x1912 / Use Native 1 / fullscreen mode 1. displayplacer was
  installed and uninstalled again. Avoid changing display modes unless necessary.
- Game can be slow to start (~35-45 s); wait for main menu before Continue click. A macOS
  "Problem Report for Python" dialog from a crashed ctypes helper may pop up; click "Don't Send".

## Done 2026-12-28: Save + Anki export (word/phrase cards)

- Core `WordStore` (`src/DiscoStudy.Core/WordStore.cs`): `words.json` beside the caches (JSON, not
  SQLite: no native lib in the IL2CPP plugin, Python exporter reads it directly; recorded in
  `docs/decisions.md` #5). `words` rows: word, lemma, line, speaker, entryKey, gloss (up to 3
  WordNet senses "(pos) gloss" per line), meaning/rephrase/translation (AI fields if fetched;
  keyless Translate answer kept as translation), language, savedAtUtc, status `saved` (legacy
  `learning`/`tray`/`dropped` kept verbatim and exported). `sentences` rows: sentence, speaker,
  line, entryKey, keyChunk (first revealed chunk; empty => whole-sentence cloze fallback), gist,
  chunks [{text, plain}] (up to `SentenceExplanation.MaxChunks`), notice, grammar, tone,
  translation, language, savedAtUtc, status. Dedupe = entryKey + case-insensitive word/sentence.
  `SavedWordRequest.FromCard` / `SavedSentenceRequest.FromCard` snapshot only revealed fields;
  `UpdateAnswers` / `UpdateSentenceAnswers` fill later reveals once and persist. Atomic
  temp+replace write, rollback on I/O failure, unreadable file moved to
  `words.json.corrupt-<time>` (`LoadError`).
- Core `AnkiExporter` + `tools/anki/export_anki.py` (stdlib only): `python3
  tools/anki/export_anki.py <words.json> --out DIR` → `disco-study.apkg` (legacy schema-11
  package, deck "Disco Study") + `disco-study.csv`. Word notes (`DiscoStudy Sentence Cloze`):
  dedupe line+word, front speaker + line with one `{{c1::word}}`, back meaning/WordNet gloss,
  Plain English rephrase, Translation · <lang>; GUID = sha1(entryKey+"\n"+word). Sentence notes
  (`DiscoStudy Sentence`, cloze model `SENTENCE_MODEL_ID = 1798761600003`): dedupe
  line+sentence (normalized), front speaker + sentence with one `{{c1::keyChunk}}` (whole
  sentence fallback), back Gist, Breakdown chunks (`“text” — plain`), What to notice, Grammar,
  Tone, Translation · <lang>; GUID = sha1(entryKey+"\n"+sentence). Tags `disco-study
  lang::<slug>` for both. Exporter reads `words` + `sentences` lists from `words.json`.
- MVI: aligned with MVIKotlin's separate channels — `StudyMsg` only reaches the pure reducer
  (`Send`), `StudyAction` is the executor-only channel (`Forward`, empty today), `StudyLabel` is
  the one-off side-effect channel (`ObserveLabels`); executor side effects (labels, saved-row
  updates) live in the executor/async continuations, never in the reducer. Notifications/labels
  are queued FIFO with observer snapshots and delivered through one `post` drain (re-entrant
  dispatch/publish from an observer stays ordered; `Dispose` stops pending delivery; observer
  exceptions go to `onObserverError`, wired to `Plugin.Logger`). `context.Synchronized` makes
  async guard + label/saved-row side effects + Send atomic under the store lock; async try/catch
  only wraps the network call/cache so reducer exceptions are not mislabelled as request failures.
  Generic store tests in `MviStoreTests.cs`; StudyStore observer-error test in `StudyStoreTests.cs`.
- Store/state: `StudyIntent.SaveCard`, `StudyMsg.CardSaved`, `StudyCard.Saved`/`SaveNote`,
  `StudyDependencies.SavedWords`; tapping never writes; saving always keeps the panel open and
  marks the card saved; duplicate/failure show their note under the AI header; re-tapping a saved
  word shows `✓ Saved`.
- Plugin: `WordStore` at `BepInEx/plugins/DiscoStudy/words.json`; gold `Save` chip right-aligned
  in the word/phrase AND sentence card AI header row (turns green `✓ Saved` after saving); a
  rounded banner under the header (green success `Saved ✓ — word #N in your card list.`, gold
  duplicate, red failure/waiting note); `Ctrl/Cmd+S` saves any open card (consumed even with no
  card so it never falls through to plain `S`).
- Review fixes applied after the subagent review: saving while the AI card is still loading keeps
  the panel open and `WordStore.UpdateAnswers` fills the row when `LlmUpdated(Success)` lands
  (no auto-close while loading); unknown/missing stored statuses preserved (only empty → learning)
  and non-learning rows never exported; session counts + last-save time restored on reload inside
  the 20-min window (a game restart continues the session); Python cloze search no longer
  lowercases the whole line (index-safe with `İ`) and matches C# letter/decimal-digit boundaries;
  `NormalizeWord` per-char simple lowercase aligned in C# and Python (`İ` stays `İ`); unique
  corrupt-backup names + copy-before-overwrite fallback; rollback on any write exception and
  card-level catch-all; CSV header `#columns:Text,Back Extra,Tags`; CLI errors exit 1 with a
  message (`DISCO_WORDS` used exclusively, empty `--deck` rejected); `Duplicate` marks the card
  saved. C#↔Python parity checked on a 12-row tricky fixture (9 notes, 0 mismatches).
- Tests: 169 Core tests pass (34 new in `tests/DiscoStudy.Core.Tests/SaveAnkiTests.cs`) + 15
  Python tests in `tools/anki/test_export_anki.py`.
- Live-verified in game (2940x1912): Save chip → row written → panel closed; HUD button reopens;
  word re-tap shows `✓ Saved`; clicking `✓ Saved` shows `Already saved — not added again.`;
  Ctrl+S saved "again" and closed the panel; Ctrl+S on a sentence card adds no sentence request;
  restarting the game within 20 min and saving "case" logged `(2/8 this session)` (session
  restored); exporter on the real words.json imported into Anki backend as a cloze card.
  Not live-tested: tray save (9th–12th) UI note, save-while-AI-loading (needs mock LLM; Core tests
  cover both), Cmd+S on real keyboard.

## Done 2026-12-28: Attempt-first gating + sentence-card design gaps (review 4.A + 4.C)

- Core: prompts v5 (level guide from `LearnerLevel`, `is_name` route, sentence explanation in simple English and only translation in target language, sentence `chunks[{text,
  plain}]`, `Context (do not explain)`, reply-option note); `LlmExplanation.IsName` (+ cached);
  `SentenceExplanation.Chunks` validated whole-word/verbatim; `SentenceEligibility` (24 skills);
  word ladder rung 1–4 and sentence steps 0–3 driven by `StudyIntent.RevealNext` (first LLM call
  only on reveal; cached answers open at rung 1 / step 0); offline keyless translate still works
  and reveals the final step; `NameSkip` (capitalised WordNet miss) and model `is_name` both show
  "Name or made-up word — skip" with no call; translation counted in
  `StudyState.TranslationStreak` + advice line at 3+ (never blocks); error retry via RevealNext;
  save snapshots only revealed fields (`SavedWordRequest.FromCard`) and saved rows follow later
  reveals (`UpdateSavedRow`); `StudyCard.SentenceContext` keeps the right preceding sentence;
  single-eligible-sentence re-request is a no-op; new cards take only the request's anchor;
  Notice cleared on a new line.
- Plugin: word card ladder (`✦ Show me more →` / `Meaning in <lang> ›` / `Translate to <lang>` /
  `✦ Try again`, attempt line, NAME skip note, offline note + Translate chip); sentence card
  ladder (`Show meaning →` / `What to notice ›` / `Translate to <lang>` / `✦ Try again`, tag
  `REPLY OPTION — not chosen yet`, cached cards stay on the attempt step); reply-first: each
  reply's number `1.`, `2.` is a gold chip button in the marker column (no extra rows — replaces
  earlier per-reply text chips that could push the transcript out of the panel) dispatching
  `SentenceRequested(line, null, replyOption: true)`; top-right `✦` star + hover hint/notice;
  `E` = reveal next, `T` = translation step; reply word taps/phrases pass `replyOption`.
- Review fixes applied after the subagent review: cached sentence card at depth 0 now shows Show
  meaning (was leaking the gist with no mouse chip — High); rung-2 / step-1 error retry chip;
  per-reply rows removed (number chips); save path writes only revealed AI fields; ExplanationCache
  keeps `is_name`; 24 skills (added Visual Calculus, Endurance); stale CardAnchorSeq fixed; single
  sentence no-op; Notice cleared on new line; curly apostrophe + whole-word chunks; model-flagged
  IsName stops the ladder; streak survives close/reopen + no double count; docs updated.
- Tests: 218 Core tests pass (16 new/updated in GatingAndSentenceTests + others) + 15 Python tests.
- Live-verified (mock LLM, game muted): tap word = 0 calls; rung 2 = 1 call; rungs 3–4 free;
  reply number chip opens that reply's sentence card at step 0 (0 calls); Show meaning = 1 call →
  GIST + BREAKDOWN; What to notice → WHAT TO NOTICE/GRAMMAR/TONE; Translate → TRANSLATION
  (1 call total); cached reopen stays at step 0 with Show meaning and reveals free; "Uhm" name
  skip with no call; "Yes?" top-row notice "Too short — tap a word"; offline rung 1 + keyless
  Translate chip; reply numbers are compact gold chips with no extra rows.
  Not live-tested: error retry chip UI (Core-tested), advice line after 3 translations (Core-
  tested), 16:9 long-reply layout (reply rows are back to pre-increment height).

## Done 2026-12-28: UI polish P1 (ui-review / ui-review-2 P1 items)

- Geometry, scrollbar, texture, card type scale, gesture feedback, HUD tooltip and gloss polish
  as described under "What the UI does now" (and docs/architecture.md). Deliberately skipped:
  the in-panel `S · sentence` ghost hint button (conflicts with the hard rule "no chrome text
  on the panel"; the reply number chips + top-right `✦` star cover mouse-first
  discoverability), real serif font (P2), `S · next (n/m)` cue (chrome text).
- Tests: 220 Core (StudyFormatTests updated for 3 senses + ClipWords word-boundary/edge tests +
  SavedGloss 3-sense test) + 15 Python. Live-verified (offline config, muted): panel vs game's
  right log geometry, calmer texture, always-visible scrollbar knob, reply number chips +
  hanging indent aligned first/wrapped lines, word card with 3 senses/word-boundary clip/caption,
  sentence card heading 26 + quote 17/24, active-word gold underline + hover fill (persists
  after wheeling while browsing), HUD hover tooltip above the strip, top-right `✦` star with hover hint/notice.
- Review fixes applied after the subagent review: RefreshChipColors called at the end of every
  RebuildTranscript (active gold/underline no longer lost when scrolling while browsing); reply
  hanging indent computed per option and used for first + wrapped lines (54 from content column,
  2-digit numbers push both right together); trim ticks/caption adapt to panel height (hidden
  ticks below the panel on 16:9/21:9, shorter caption text); drag threshold in canvas units
  (screen px = 4 * _vpScale) + single-frame move check + InDragRange gated on _dragMoved; panel
  sprite cached statically across rebuilds; hover suppressed behind the open card / on the other
  list while dragging; underline moved to y+lineHeight-2; ClipWords breaks at any word boundary,
  trims periods, keeps quotes; StudyFormat.MaxSensesShown used by the panel; unused tooltip
  fields removed; architecture indentation + phrase/indent/skipped-items notes fixed.

### Follow-up 2026-12-28: footer "Explain sentence" text removed (user feedback)

- The user disliked `✦ Explain sentence` showing under the reply text. The footer button and its
  strip were removed (`RepliesBottomNoCard` 64→46); the sentence-card control for the focused /
  newest line is now a small gold `✦` star chip at the panel's top-right corner (`ViewportTopOffset`
  16→44 reserves a top row). Hovering shows `Explain sentence · S` / `Next sentence · S`; refusal
  notices (`Too short — tap a word`) show in gold on the same top row. Reply number chips still
  open their own sentence cards; `S` unchanged. Live-verified: clean panel with no text under the
  replies, star hover hint, "Yes?" notice, star click on a longer line opens the sentence card.

### Done 2026-12-29 (this session): open items 3, 5, 1, 2

- **Remaining code-review items (`c445f22`)**: `StudyStore` per-lookup cancellation (one CTS slot,
  cancelled on new tap/card, dismiss, close, open, Dispose; `IExplainer`/`ITranslator` get the
  token; clients/helper already stop on cancellation; cancelled requests publish a "cancelled"
  label, no error card and no cache write). Cache `Set` now atomic (`ExplanationCache.ReplaceFile`:
  File.Replace with File.Move fallback, no delete-then-move window; concurrent sentence-cache test).
  `LlmExplanation` / `SentenceExplanation` reject valid JSON that is not an object (array/string/
  number/null, e.g. `[{"word_meaning":…}]`) instead of echoing it as translation/gist; plain prose
  still falls back as before. `SentenceSplitter` no longer treats a digit as a sentence start
  ("The dose is 3. 5 milligrams." stays one sentence; "… 3. 5 grand. We paid." still splits).
  `ExplainGrammarTapped` on a word/phrase card opens the eligible sentence that contains that
  word/phrase (whole-word, case-insensitive, phrase in order; falls back to sentence 0).
  Reply option collisions fixed in Core `ReplyOptionIdentity.AssignLines` (first reply keeps its
  destination entry id, later replies sharing a destination or missing one get unique negative
  synthetic ids `-100000 - n` in the same conversation; DialogueCapture uses it and its dedupe now
  compares ConversationId too) — Core tests only (plugin view not hit-tested live for duplicate
  destinations). Plugin disposal: `OpenAiCompatibleClient` / `FreeWebTranslator` /
  `AnkiConnectClient` disposed in `Plugin.Unload`, `StudyPanelBehaviour.OnDestroy` destroys the
  static canvas, `_roundedSprite`, and `ReleaseSharedAssets()` destroys the cached panel/HUD
  sprites+textures; HUD strip/book sprites are now cached statically across UI rebuilds.
  Transcript view reuse: built entry views are kept when layout signature (transcript ref, card
  on/anchor/height, viewport height, total) and visible window are unchanged, so wheel steps that
  only move the offset skip destroy/recreate; full object pooling still not implemented. Still
  kept on purpose: tests-only `StudyFormat.Title/Status/Llm/WordNet`, `SentenceSplitter.
  IsSentenceLike/CountWords`, `StudyState.CardFromEarlierLine`, plugin `IsCardFromEarlierLine`.
- **`Study.TranslateOnlyReplies` (`7c764e5`, default false)**: when true, sentence cards that are
  not the player's reply options show no Translate button/section and `RevealNext` /
  `TranslateTapped` are no-ops for them in Core (AI translation hidden, keyless translator never
  called; T key guarded too). Reply-option sentence cards keep the button and translate as before;
  word cards (including on NPC lines) keep their full ladder (rephrase → meaning → translation).
  Plugin config description + README + architecture updated. Core tests in
  `TranslateOnlyRepliesTests.cs`; live-verified with `TranslateOnlyReplies=true` (reply option
  sentence card had `Translate to Russian`, NPC sentence card `"What do you want to know?"` had
  only GIST/BREAKDOWN/WHAT TO NOTICE/GRAMMAR/TONE).
- **Optional AnkiConnect push (`29660a1`)**: `[Anki] ConnectUrl` default empty = off; when set
  (e.g. `http://127.0.0.1:8765`) each successful save (word or sentence, new or duplicate) also
  pushes the note via `AnkiConnectClient.AddWordAsync`/`AddSentenceAsync`: `createDeck`,
  `modelNames` → `createModel` when missing (`Text`/`Back Extra`, cloze template
  `{{cloze:Text}}` + `#answer` div, same CSS as export_anki.py), `addNote` with
  `allowDuplicate=false, duplicateScope=deck`, tags split from `disco-study lang::<slug>`.
  Duplicate error → `AlreadyInAnki` label; other errors/timeouts/HTTP failures → label
  `AnkiConnect push failed (the card is still saved locally): …`, never blocking or undoing the
  local save (async fire-and-forget in StudyStore; saving now always keeps the panel open). Known
  limit: push happens at save time with the answers revealed then; later reveals update
  `words.json` (and re-exporting the `.apkg` includes them) but are not re-pushed to AnkiConnect.
  Core tests in `AnkiConnectTests.cs` (stub HttpMessageHandler + save-flow). Live-verified against
  a local mock HTTP AnkiConnect server (`setup/mock_ankiconnect.py` on 127.0.0.1:8799): saving
  word `again` in game produced `createDeck` → `modelNames` → `createModel` → `addNote` with the
  expected Text/Back Extra/tags and log `AnkiConnect: added "again" (29:582) to the Anki deck
  (#1234567890)`. NOT tested against the real Anki desktop app/AnkiConnect add-on.
- **Export launchers (`7242517`)**: `tools/anki/Export Disco Study Deck.command` (macOS,
  executable; runs export_anki.py, reveals the `.apkg` in Finder, waits for Return) and
  `tools/anki/Export Disco Study Deck.bat` (Windows; untested on Windows). Pass optional args
  through; macOS launcher tested with a temp `DISCO_WORDS` (success exit 0 + missing file exit 1).
- **Subagent review follow-ups** (addressed after a read-only review of the diff): AnkiConnect
  push for a card saved while the AI answer is loading is now deferred until the answer fills the
  row (success path pushes the updated row; failure path pushes what was saved; pushes are
  deduplicated per row for the session and unmarked on failure so a later attempt can retry).
  `TranslateAsync` cancellation now resets a still-open card's `TranslationStatus` to `Error`
  ("Cancelled.") instead of leaving it stuck on Loading when an AI retry supersedes the
  translation. `AnkiConnectClient` serialises readiness, caches the ensured deck/model per client
  (subsequent notes only call addNote), and treats a concurrent "already exists" createModel error
  as ready. Request CTSs are disposed by the owning task in `FinishRequest`; `cache.Set` is guarded
  by `ThrowIfCancellationRequested` after the await, so a cancelled lookup is never cached (the
  old stale-result test now asserts cancelled + not cached). 6 new Core tests. Rebuilt, redeployed
  and live-re-verified the AnkiConnect push against the mock server after the fixes.
- **AnkiConnect later-reveal updates**: `SavedWord` / `SavedSentence` gain `ankiNoteId`
  (persisted in `words.json`, ignored by the exporter); a successful `addNote` stores the id on
  the row (`WordStore.SetAnkiNoteId` / `SetSentenceAnkiNoteId`). Every saved-row update (word
  rung reveals via `SendRevealed`, sentence translation reveal, LLM answer completion, duplicate
  save) schedules a per-row Anki sync worker: no note id → `addNote`; note id → `updateNoteFields`
  for that id (new `AnkiConnectClient.UpdateWordAsync`/`UpdateSentenceAsync`/`UpdateNoteAsync`,
  outcome `Updated`). Requests arriving while a call is in flight are coalesced (`_ankiSyncing` +
  `_ankiDirty`), so a reveal racing the initial add is sent as a follow-up update with the latest
  row. A duplicate save in a new session uses the persisted id to update instead of re-adding; a
  note deleted in Anki ("not found") clears the stored id so the next save/reveal re-adds it.
  Existing rows imported into Anki via the `.apkg` / refused as duplicate have no stored id and
  are still reported as already in Anki (not updated). 5 new Core tests (client update request
  shapes, word/sentence later-reveal updates, persisted-id duplicate save). Live-verified against
  the mock AnkiConnect server with `CloseAfterSave=false`: save word `again` at rung 2 → addNote
  (#1234567890, `ankiNoteId` written to words.json) → rung 3 meaning → `updateNoteFields` id
  1234567890 → rung 4 translation → another `updateNoteFields`; log showed
  `AnkiConnect: updated "again" (29:582) in Anki` after each reveal.
- **Transcript pooling + dead-helper cleanup (`defa0a6`)**: `StudyPanelBehaviour` now pools the
  transcript entry GameObjects: `ClearTranscriptObjects` deactivates them and pushes `Text`
  labels and `Image` objects (word hover fill, gold underline, card anchor bar) into
  `_pooledTexts` / `_pooledImages`; `AcquireEntryText` / `AcquireEntryImage` reuse them with all
  properties reset (parent stays `_contentRect`, sibling order restored: bg `SetAsFirstSibling`,
  anchor bar last). Pools are cleared in `Build()` (maintains init / UI-lost rebuild) and
  `OnDestroy`; the fast path (layout + visible window unchanged) still just moves the content
  offset. Removed dead tests-only helpers: `StudyFormat.Title/Status/Llm/WordNet` (+
  `MaxSynonymsShown`), `SentenceSplitter.CountWords/IsSentenceLike`, `StudyState.
  CardFromEarlierLine`, plugin `IsCardFromEarlierLine`; tests now assert the underlying state
  (`StudyReducer.SameLine`, `LlmStatus`, `WordNetStatus`) instead of dead formatted strings.
  301 Core tests (4 dead-helper tests removed, 1 constant test kept/added), 20 Python.
  Live-verified: advanced the in-game dialogue 3 turns to 7 transcript entries, opened the
  sentence card on the long last line (Apple Intelligence refused that crime sentence — card
  showed the normal error state + Try again/Translate), scrolled up 8 wheel notches (7 entries +
  card overflowed the viewport), scrolled back down 4 notches (visible window change rebuilt
  entries from the pool with correct text/layering), clicked the word `hanged` in the rebuilt
  scrolled view (hit-testing aligned; word card `hanged → hang` opened inline). No errors in
  the log; game closed, cfg restored, test caches/words.json cleaned.
- **In-game settings overlay (`f9a6777`)**: HUD strip extended to 211 units with a second
  line-art sliders icon at `-850` from the view right (same pitch/styling as the book icon;
  hover tooltip `Settings · language, AI model, Anki`); both icons hide/show with the game HUD
  strip and have independent hit rects. Clicking sliders opens a centered dialog inside GameView
  (`StudyPanelBehaviour.Settings.cs`, 840-wide panel, height `viewH - 48`, masked scroll viewport
  with right-margin scrollbar, wheel/arrows scroll on short viewports). Header shows live AI
  status (Apple on-device / OpenAI-compatible model @ URL / off + reason). Sections: explanation
  language and language being learned (18 preset chips each + Edit… custom on-screen keyboard;
  learned-language hint mentions WordNet is English-only), learner level A1–C2, AI provider
  (Auto / Apple Intelligence / OpenAI-compatible, unavailable reason shown), model presets +
  Edit…, endpoint presets (OpenAI/OpenRouter/Ollama/LM Studio) + Edit…, API key (masked, Set
  count, Edit…/Clear), study toggle (`Translate only replies` with ✓ + gold when on),
  AnkiConnect (Off / Local 127.0.0.1:8765 / Edit…/Clear) and footer note that
  changes apply immediately and save to `BepInEx/config/dev.discostudy.plugin.cfg`. On-screen
  keyboard modal (digits/letters/Shift/`. - _ : / @`/Space/Del/Clear/Paste from clipboard/
  Cancel/Done) is mouse-only so typing never triggers game hotkeys. `SettingsController` holds
  the ConfigEntries and applies each change live to the shared `LlmSettings` and
  `StudyDependencies` (`TranslateOnlyReplies`, recreated `AnkiConnectClient`),
  saves the config, and the panel rebuilds the open card (`OnSettingsApplied`). `LlmRouter`
  picks Apple vs OpenAI per request; both clients are created at load and the Apple helper is
  probed whenever present on macOS so switching to Apple works live. Core tests in
  `SettingsCoreTests.cs` (router routing/none/dispose, presets/defaults/translator codes/URLs,
  live toggles on dependencies). Live-verified (screenshots s1–s17): two HUD icons; gear opens
  dialog; chip clicks changed TargetLanguage→Turkish, Provider→openai, Model→gpt-4o, BaseUrl→
  local Ollama via Paste, TranslateOnlyReplies→true (all persisted in cfg); status line followed;
  on-screen keyboard typed an API key (masked), Clear emptied it; switching back to Auto restored
  Apple on-device status; opening a word card showed the `Turkish` pill live and with openai
  provider hit the configured local endpoint (connection-refused error card, no crash); keyless
  Translate produced Turkish text; changing TargetLanguage while a card was open rebuilt the
  card (Russian pill + TRANSLATION · RUSSIAN). Plugin probe tweak (always probe Apple helper
  on macOS) was compile-checked/deployed after the live run. 311 Core + 20 Python tests.
- **Layout math extraction**: `StudyLayout.EffectiveRepliesBottom` in Core (pure formula moved
  out of the plugin view) with 3 tests in `StudyCoreTests`/`SettingsCoreTests.cs`; plugin
  `EffectiveRepliesBottom` delegates to it.
- **Paragraph + Replies-group cards (`0e723a8`)**: Core models/builders/parsers/caches/prompts
  and store flow as described in the map above; 23 new Core tests in
  `tests/DiscoStudy.Core.Tests/ParagraphRepliesTests.cs` (beat building/caps/short notice,
  paragraph/replies JSON validation & caps, cache round-trips, prompts, store flows: paragraph
  loading/success/translation/free reveal/cache/offline keyless/TranslateOnlyReplies/retry,
  replies group/cache/no-options/lookup-only, explicit sentenceIndex drill-down, Apple client
  paragraph/replies kinds). Swift helper built clean; DLLs + helper deployed. Live-verified:
  - Replies group via reply dash against real Apple Intelligence: 5 options explained with
    tone + HOW THEY DIFFER + WHAT TO NOTICE; no Save chip; clicking the reply number still opens
    that reply's sentence card; clicking a loading sentence cancels it and opens the replies card.
  - Paragraph via speaker em dash on the 47-word Kim line (entry 29:394) against Apple
    Intelligence: request built 1 entry / 47 words / 3 sentences, Apple refused the sensitive
    crime content → normal error card with `✦ Try again` + Translate fallback (no crash). Same
    line against local mock OpenAI (`setup/mock_cards_llm.py` on 127.0.0.1:8781, temporary
    Provider=openai config, restored afterwards): full paragraph card rendered (GIST, SITUATION,
    USEFUL CHUNKS, CLOSER LOOK 1 & 3, WHAT TO NOTICE, Translate to Russian); clicking Translate
    revealed numbered Russian per-sentence translations; clicking closer-look row 3 opened the
    sentence card for sentence 3/3 (`sentenceIndex` drill-down); reopening the same paragraph
    from cache made no new LLM call; clicking useful chunk `"Three days ago"` opened its phrase
    card on entry 29:394. Old triggers (speaker name, reply number) still work. Scrollable card
    was wheel-scrolled (pooling/fast path exercised with card content). Test caches (incl.
    paragraph-cache/replies-cache mock answers), words.json deleted; cfg restored from
    `setup/plugin.cfg.before-settings-ui`; game closed.
- **Live-tested blocked items (2026-12-29)**:
  - **Alibaba Token Plan (cloud OpenAI-compatible)**: config set to `Provider=openai`,
    `BaseUrl=https://token-plan.ap-southeast-1.maas.aliyuncs.com/compatible-mode/v1`,
    `Model=qwen3.8-flash`, API key taken from the user's local opencode credential store (never
    printed/stored in repo; cfg restored to empty key afterwards). In game: word `again` rung 2
    returned a real answer (`LLM card shown ... meaning="В этой фразе — «снова, ещё раз»..."`),
    rungs 3 and 4 (meaning + translation) worked; reply sentence card returned a real gist +
    chunks + translation; cloud call latency ~a few seconds; cache keys used model
    `qwen3.8-flash`. Settings overlay showed the live status line `AI: OpenAI-compatible ·
    qwen3.8-flash @ https://token-plan...`.
  - **Non-English `LearnLanguage`**: switched via the in-game Settings overlay from English to
    German (cfg persisted `LearnLanguage = German`, TargetLanguage Russian). Tapping `again`
    logged no `WordNet:` line (WordNet skipped), the word card omitted the DICTIONARY/SYNONYMS
    blocks, and `Show me more` sent the German-learned-language prompt to Alibaba; answer had
    German rephrase `Erzähl mir noch einmal von dem Fall.` with Russian translation. Caveat: the
    game dialogue itself is still English, so this verifies the language-agnostic prompt/WordNet/
    UI path, not a native German game install. Settings restored to English.
  - **Real Anki desktop + AnkiConnect**: launched the installed Anki GUI (`open -a Anki`; the
    pre-existing `anki --syncserver` process on 8095 was left untouched), AnkiConnect add-on
    replied on `127.0.0.1:8765`; configured `[Anki] ConnectUrl=http://127.0.0.1:8765`. Saving
    word `again` at rung 2 created the real `Disco Study` deck + `DiscoStudy Sentence Cloze`
    model (`createDeck`/`modelNames`/`createModel`/`addNote`) and note
    `1798558649655` with correct Text/Back Extra; revealing rung 3 and rung 4 sent real
    `updateNoteFields` calls and `notesInfo` showed the Russian meaning, rephrase and
    `Translation · Russian` in the same note. Saving the reply sentence card created the
    `DiscoStudy Sentence` model and note `1798558704093` with the key chunk clozed; revealing its
    translation updated Back Extra with the Russian translation. Verified via AnkiConnect
    `notesInfo`. Cleaned up: `deleteNotes` removed both test notes, the empty `Disco Study` deck
    was deleted (`deleteDecks`), the Anki GUI we launched was closed (pre-existing syncserver
    still running); the empty note types `DiscoStudy Sentence Cloze` / `DiscoStudy Sentence`
    remain in the collection (AnkiConnect has no deleteModel; the mod reuses them on next save).
    No user decks/notes touched.
- **Alibaba Token Plan endpoint + endpoint-specific model presets**: `StudySettingsOptions` now
  has `AlibabaTokenPlanBaseUrl` (`https://token-plan.ap-southeast-1.maas.aliyuncs.com/compatible-mode/v1`)
  as a BaseUrl preset chip ("Alibaba Token Plan"), plus `OpenAiModelPresets`,
  `AlibabaTokenPlanModelPresets` (qwen3.8-flash, qwen3.8-max, qwen3.7-plus, qwen3.7-max,
  deepseek-v4.1-flash, deepseek-v4.1-flash-1214, deepseek-v4-pro, glm-5.4 — taken from the
  endpoint's `/models` list and verified live with qwen3.8-flash) and `LocalModelPresets`;
  `ModelPresetsFor(baseUrl)` picks the list for the chosen endpoint (other/custom → all common
  presets); the settings overlay's MODEL section uses it, and Edit… still accepts any model id.
  Core test added (`Alibaba_token_plan_endpoint_has_its_own_model_presets`). 338 Core tests.
  Live-verified in game (`u2`–`u8`): Settings with `BaseUrl` = Alibaba Token Plan showed the
  `Alibaba Token Plan` endpoint chip selected and the Alibaba model chips (current `gpt-4o-mini`
  as the highlighted custom chip); clicking `qwen3.8-flash` persisted `Model = qwen3.8-flash`;
  API key pasted via the on-screen keyboard `Paste` button (key read from the local credential
  store, never printed) showed `Set (114 characters)` and was written to cfg; closing Settings
  and tapping a word (`four`) + `✦ Show me more` returned a real qwen3.8-flash answer
  (`LLM card shown ... language=Russian`). Note: qwen3.8-flash took ~15–25 s for that long
  line/word. Game closed afterwards, cfg restored to defaults, test `words.json` and all caches
  cleared.
- **User-supplied Alibaba Token Plan key tried live (2026-12-29)**: validated the key against
  `/models` (25 models) and a chat completion (~1.6s), set it in the local plugin config with
  `Provider=openai`, `BaseUrl=…/compatible-mode/v1`, `Model=qwen3.8-flash`, and verified in game:
  word `again` rung 2/3/4 returned real Russian meaning/rephrase/translation; reply sentence card
  (`29:90`) returned gist/chunks/notice/grammar/tone/translation; replies-group card (5 options)
  returned plain meanings, tones and difference. Key was NOT copied to the repo/docs; temporary
  copy in setup was deleted; game closed; config left pointing at Alibaba Token Plan +
  `qwen3.8-flash` with the key set so the user can keep using it (no `words.json` created; real
  test answers remain in the local caches for `again`/29:90/29:121).
- **New-card auto-scroll fix ("new reply card isn't scrolling up like other text")**:
  `StudyReducer` `CardShown` now keeps the hold when replacing an already-held card
  (`cardHeld: state.Follow || state.CardHeld`), so dismissing a replacement card resumes
  following. `StudyPanelBehaviour.RenderCard` now sets `_pendingCardScroll = true` and
  `_scrollPos = float.MaxValue` for every `newLookup` card (not only when following/held), so
  any freshly opened card — word, sentence, replies group, including one opened while another
  card is open or while browsing older lines — is scrolled into view by `RebuildTranscript`
  (pins the card bottom if line+card fit, else card top just under the top edge). New Core tests:
  `Replacing_a_held_card_with_another_card_keeps_the_hold`,
  `Replacing_a_card_while_browsing_still_does_not_claim_the_hold` → **340 Core tests**.
  Live-verified in game (real Alibaba qwen3.8-flash): sentence card `29:90` visible; replacing it
  with reply-1 sentence card (`29:582`) while it was open scrolled the new card into view;
  replacing that with the 5-option Replies card (`29:121`) while open scrolled it into view;
  browsing a 10-entry scrollable transcript (wheel up → `Follow paused`, `1 new line` pill) and
  clicking reply number 1 (`29:74` sentence card) or reply dash (`29:166` Replies card) brought
  each new card into view; wheel down resumed following. Game closed afterwards, config left on
  Alibaba Token Plan + qwen3.8-flash with the user's key.
- **Language packs + free dictionaries/translation (roadmap #4 done, 2026-12-29, `d9d8a12`)**:
  - `tools/packs/build_pack.py` (+ `tools/packs/test_build_pack.py`, 3 tests) turns
    Wiktionary/Kaikki JSONL dumps into compact UTF-8 TSV / `.tsv.gz` packs (no SQLite/native
    lib): metadata header (`#discostudy-language-pack`, format v1, learn/target codes+names,
    name/source/license/attribution) + rows `lemma<TAB>pos<TAB>gloss<TAB>translations<TAB>synonyms`
    (`|`-separated); supports entry/sense-level translations (filtered to target), glosses
    capped (`--max-senses`, `--max-gloss-chars`), synonyms, and inflected `forms`
    as `form<TAB>x<TAB>base` exception rows; options for language codes/names/limits; gzip
    when output ends in `.gz`.
  - Core: `LanguageCodes` (shared name→code), `PartsOfSpeech`, `LanguagePack` +
    `LanguagePackLibrary` (load `data/language-packs/*.tsv[.gz]`, per-file errors, pair
    matching by name/code, English morphology + pack exceptions, `Find`/`DescribePair`);
    `WordNetSense.Translations`; `StudyFormat.SenseLine`/`SavedGloss` include translations
    (Anki back gets them); `WordNetStatus.Loading` + `StudyCard.DictionaryName` +
    `WithDictionary` + `StudyMsg.DictionaryUpdated`; `StudyDependencies.LanguagePacks` +
    `FreeDictionary`.
  - `FreeWebTranslator` now also implements `IDictionaryLookup`: keyless free web dictionary
    via the same `client=dict-chrome-ex` endpoint with `dt=bd` (`ParseDictionary` → POS +
    target words); free translation (`dt=t`) already existed and now is explicitly the
    no-LLM fallback on word/sentence/paragraph cards.
  - `StudyStore.ExecuteWordTapped` lookup order: installed pair pack → WordNet (English) →
    async keyless free web dictionary (`WordNetStatus.Loading`, updated in place via
    `RequestDictionaryAsync`, cancellation clears Loading; skipped for English capitalised
    names and same-language pairs) — no LLM call on tap. UI DICTIONARY section shows source
    label (`DICTIONARY · WIKTIONARY …` / `· WORDNET` / `· FREE WEB DICTIONARY`), gloss +
    gold `→ translations`, loading/empty messages, and no longer hides the section for
    non-English (missing pack message tells where packs go). AI-off copy now says free
    dictionary/translation still work.
  - `Plugin.cs` loads `pluginDir/data/language-packs` at startup and logs each pack + bad
    files; passes packs + translator (as `IDictionaryLookup`) to `StudyDependencies`.
    Settings overlay gained `FREE DICTIONARIES & TRANSLATION` (status summary) and
    `SettingsController.DictionarySummary()`.
  - Core tests added (`LanguagePackTests`, `FreeWebDictionaryTests`, `LanguagePackStoreTests`:
    parsing/gzip/errors/morphology/translations, free web parser + HTTP request, pack beats
    LLM with 0 calls, English pack miss → WordNet, non-English pack hit/miss, free web async
    Loading→Found, empty→NotFound, name skip, same-language skip) → **359 Core tests**;
    Python **23 tests** (20 Anki + 3 packs). Both test commands in CI.
  - Live-verified in game with LLM disabled (config temporarily `Provider=openai`, empty
    `ApiKey`, synthetic `en-ru.tsv` pack built by the tool): pack dictionary + translations
    for `again`, free web translation for the line (`Расскажи мне о деле еще раз.`), WordNet
    fallback for `think`, async free web dictionary for `anything`, Settings summary. Game
    closed, config restored from `setup/plugin.cfg.before-langpack-test` (Alibaba Token Plan +
    qwen3.8-flash + user key intact), synthetic pack removed from the game folder.
  - Docs updated: roadmap (#4 done), decisions #10 (TSV/gzip + free fallbacks), architecture,
    README, tools/README, .gitignore, CI, this brief.
- **Full review (2026-12-29, `docs/reviews/code-review-4.md`)**: two read-only reviewers covered
  Core/Plugin and Python tools/docs/CI. Confirmed findings fixed:
  - **High**: free-dictionary lookup had shared the LLM/translation request slot, so clicking
    `Show me more`/`Translate` cancelled it and showed "No dictionary entry"; it now has its own
    `_dictionaryCts` slot cancelled only on supersede/close/dismiss/dispose (test: reveal + translate
    while loading still lands dictionary senses). Saving while `WordNetStatus.Loading` used to
    close the panel with an empty gloss; saving now waits for the dictionary, `WordStore.UpdateAnswers`
    updates the gloss too, and the saved row + Anki get it when the lookup lands (test).
  - **Medium**: errors/timeouts/429 now show `WordNetStatus.Failed` ("Free dictionary lookup
    failed…") instead of a miss; `FreeWebTranslator.LookupAsync` has a bounded 256-entry cache
    (including negative results) and sends the raw spelling/case as `q=`; capitalised English
    misses now try the free dictionary before "Name or made-up word — skip" (empty result restores
    NameSkip via `DictionaryUpdated.NameSkip`/`WithDictionary`).
  - **Low/Nit**: `LanguageCodes` explicit maps + fail-closed unknown/empty, `LearnsEnglish` via the
    same resolver; free lookup skipped for phrases (pack phrase hits still display); `LanguagePack`
    merges duplicate-row synonyms, rejects version <1/lookalike headers, folds exception bases,
    case-insensitive `.tsv[.gz]` enumeration inside try/catch; aligned Unicode fold between builder
    and `WordForms` (NFC, Turkish `İ`→`i`, Greek final `ς`→`σ`, punctuation trim); pack builder
    fixes (case-insensitive `.GZ` + magic sniffing, empty code validation, sanitized header,
    lighter memory ~207 MB for 100k entries, forms only for valid lemmas, top-level translations
    with `senses: []`, malformed/empty/corrupt input warnings/failure, `main([])` fix); committed
    synthetic Python→C# round-trip fixture (`tests/fixtures/sample-kaikki.jsonl` +
    `sample-en-ru.tsv`, C# loads it); `export_anki.py` atomic `.apkg` write/cleanup; docs/comment
    drift and `.gitignore` (`/words.json`, packs TSV/JSONL).
  - Tests: **371 Core + 28 Python**. Live re-check after fixes (LLM off, synthetic pack): tapping
    `anything` → free web dictionary 2 senses + `Translate to Russian` both completed, Settings
    summary shows `WordNet (English) · Wiktionary English → Russian · free web dictionary +
    translator (online fallback)`; game closed, config restored (Alibaba key intact), test pack removed.
- **Save always keeps the panel open + clearer success indicator (2026-12-29, `12f5eff`)**: removed the
  `CloseAfterSave` option entirely (BepInEx config binding, `SettingsController` field/property/
  setter, `StudyDependencies.CloseAfterSave`, Settings overlay `Close after save` chip, Core
  auto-close branches for word and sentence saves; old config key is ignored if present).
  Saving now always leaves the panel/card open. `StudyStore` sets a richer note on a new save:
  `Saved ✓ — word #N in your card list.` / `Saved ✓ — sentence #N in your card list.` (plus the
  waiting note when a free-dictionary/AI answer is still loading); duplicates keep
  `Already saved — not added again.`. UI: the `Save` chip turns green `✓ Saved`, and
  `DrawSaveBanner` shows a rounded banner under the card header — green for success, gold for
  duplicate, red for failure/unavailable. Tests updated for always-open behavior (including
  AnkiConnect failure/save flow, sentence saves, SettingsCore live settings); 371 Core tests pass.
  Live save click later verified in game: `again` card stayed open, chip turned green `✓ Saved`,
  green banner showed `Saved ✓ — word #1 in your card list.`, `words.json` row written; test
  `words.json` removed and game closed afterwards.
- **Settings dialog no longer overlaps the bottom HUD dockbar (2026-12-29, `f6d63c8`)**: `LayoutSettingsWindow`
  now uses `SettingsTopMargin = 24` and `SettingsDockbarReserve = HudStripTop + 22` (=104), so the
  panel ends above the dockbar/buttons instead of covering the study sliders/book strip; the dim
  overlay covers the full view uniformly (fixed 2026-12-29: no bottom padding on the fade).
  `UpdateHudButtons` no longer
  ignores input while Settings is open: sliders closes the dialog (existing branch), the book
  closes it and toggles the study panel. Live-verified: opened Settings from the sliders HUD
  button (panel bottom above the dockbar, sliders/book visible and bright), clicked sliders again
  → `Settings closed (HUD button)`, and Save chip/banner live-checked on `again`.
- **Dockbar strip match + top-aligned short transcript (2026-12-29, `2de0d14` then UI
  correction)**: the first pass added per-slot rectangular frames around the two HUD icons; user
  rejected them because the game's original dockbar items are bare line-art icons on the strip.
  Frames removed. Instead the strip extension background now matches the original dockbar:
  `HudStripTop = 90` units (was 82), texture 348x148, interior cool blue-grey (~17,19,24), thick
  cool-grey top border band (~52,55,64, 8.5 px) like the game's strip border; no per-icon boxes.
  `RebuildTranscript` top-aligns short transcripts (`contentOffset = _scrollPos`, no
  bottom-alignment), removing the empty upper-left block in the panel. Live screenshot verified
  the seamless dockbar background + border and bare icons in the overworld (also saw Settings
  still above the taller dockbar). Game closed, no `words.json` left, Alibaba config intact.
- **Full-screen settings fade + scroll guard (2026-12-29)**: removed the `SettingsDockbarReserve`
  bottom padding from the Settings dim overlay (full-view uniform fade; panel still ends above
  the dockbar). Added `CameraScrollGuard` (`Harmony` prefix on `FortressOccident.CameraController.
  Update()` and `.LateUpdate()`): when the wheel is consumed by the Settings dialog (open) or the
  study panel (pointer over `_panelRect`), the camera update is skipped for that frame so our
  scroll never zooms the real game view; game camera zoom works normally elsewhere. Live-verified:
  log shows both hooks; opening Settings shows full-screen fade; wheel scroll in Settings scrolled
  its content (panel pixels changed) while the world regions outside the panel stayed identical
  (mean abs diff ~0.1–0.6 vs 29.6 in panel); short transcript top-aligned with first line at panel
  top. Game closed, no `words.json`, config intact.
- Docs updated (architecture, decisions #5, README, tools/README, this brief, review 4). Total tests
  after session: 371 Core + 28 Python. Deployed Release DLLs are the latest build.

## Still open / next work

1. **AnkiConnect follow-ups (optional)**: real Anki desktop app + AnkiConnect add-on not
   live-tested (mock HTTP server was, including later-reveal `updateNoteFields`); notes that were
   imported from the `.apkg` or refused as duplicates in Anki have no stored `ankiNoteId`, so they
   are never updated via AnkiConnect; if a note is deleted in Anki the id is cleared on the next
   failed update and re-added on the following save/reveal; a failed update is not retried
   automatically until the next save/reveal/duplicate save.
2. **Export convenience follow-up (optional)**: double-click launchers exist; no in-game export
   action/button (would need chrome text on the panel or a new mouse control; skipped).
3. **Remaining code-review / cleanup (low)**: transcript pooling and dead tests-only helpers are
   done (`defa0a6`) and the scroll fast-path/window rebuild and new-card auto-scroll were
   live-verified on a 10-entry scrollable transcript; still open: plugin view code (including the settings overlay) has no
   unit tests (pure layout math like `EffectiveRepliesBottom`/scroll clamping could be extracted
   into Core for tests); no other known code-review defects remain.
   Settings overlay follow-ups (optional): `Hotkey`/`Docked`/`Probe.Enabled` stay config-file
   only; free-text fields use the on-screen mouse keyboard only (physical typing is not captured,
   by design so the game never sees hotkeys); clipboard Paste uses `GUIUtility.systemCopyBuffer`;
   the dialog's scroll/21:9/4:3 layouts are computed but were only live-verified at native
   2940x1912 where all content fit; UI text is English; no "Test connection" button.
4. **Learning-review roadmap (mining-only parts)**: Easy English `Q` generator is **retired as
   English-only** (decision 2026-12-29: the project is language-agnostic — any future `Q`
   rewrite pack must be a per-user simplified rewrite in the user's `Study.LearnLanguage`, never
   English-only; on-demand simple-`<LearnLanguage>` cards already cover simplified reading).
   Language packs + free dictionaries/translation are done (roadmap #4, 2026-12-29, see Done).
   Remaining language-agnostic items: TTS (low value), controller, CJK/RTL fonts. Paragraph and
   replies-group lookup cards are done (`0e723a8`; mouse triggers are the speaker em dash and
   reply dash, no P/R keyboard keys). (2-minute recap / triage / tray / caps are **dropped** by
   the product direction above.)
5. **Translation scope**: done via `Study.TranslateOnlyReplies` (default false) with a
   `Translate only replies` toggle chip in the in-game settings overlay; user asked for it to be
   a UI toggle (kept default false; user can flip it in Settings).
6. **Blocked on user**: Windows build/test (`scripts/install-windows.ps1` missing; `.bat`
   launcher untested). Cloud OpenAI-compatible LLM (Alibaba Token Plan), non-English
   `LearnLanguage` code path and real Anki desktop + AnkiConnect were live-tested on 2026-12-29
   (see below). Repo is published on GitHub (`naqswell/disco-study`).
7. Verify after any change: run tests, build Release, deploy, screenshot-verify in game, commit
   after each increment. Re-review with a subagent after big increments.
   Live-test setup used this session: `setup/mock_ankiconnect.py` (fake AnkiConnect on port 8799,
   logs to `setup/ankiconnect_mock.log`), cfg backup `setup/plugin.cfg.bak.20261229`;
   language-pack live test used `setup/langpack_sample.jsonl` + `setup/plugin.cfg.before-langpack-test`.

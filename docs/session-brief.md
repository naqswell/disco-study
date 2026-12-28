# Session brief — Disco Study (state at 2026-12-28, after Save + Anki export increment)

## What it is

"Disco Study": an English-learning layer for Disco Elysium: The Final Cut (Steam, macOS arm64 via
patched BepInEx 6 IL2CPP loader; Windows target not yet tested). Runtime panel styled like the
game's own dialogue log on the left strip + a HUD book button that merges into the game's HUD
strip + lookup cards. Public-repo intent: code MIT, dictionary packs CC BY-SA, never commit game
text / extracted dialogue / interop DLLs / caches. Target language configurable (not
Russian-hardcoded). LLM = OpenAI-compatible endpoint + key in config (currently EMPTY → offline
WordNet + keyless web translation only).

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

- Repo: `/Users/mini/orca/projects/Home/disco-study`, HEAD = Save + Anki export increment (clean
  working tree after commit; previous handoff was `cf286a8`).
- Tests: 169 Core tests passing (`dotnet test tests/DiscoStudy.Core.Tests/DiscoStudy.Core.Tests.csproj -c Release`)
  + 15 Python exporter tests (`python3 -m unittest discover -s tools/anki -p "test_*.py"`, also in CI).
- Plugin builds clean: `dotnet build src/DiscoStudy.Plugin/DiscoStudy.Plugin.csproj -c Release`
  (env: `export DOTNET_ROOT="/opt/homebrew/opt/dotnet@9/libexec"; export PATH="/opt/homebrew/opt/dotnet@9/bin:$PATH"`).
- Deployed to `<game>/BepInEx/plugins/DiscoStudy/` (DiscoStudy.Plugin.dll + DiscoStudy.Core.dll +
  data/wordnet-en.tsv). `<game>` = `/Users/mini/Library/Application Support/Steam/steamapps/common/Disco Elysium`.
- Config: `<game>/BepInEx/config/dev.discostudy.plugin.cfg` — Hotkey H, Docked true,
  TargetLanguage Russian, LearnerLevel B1, CloseAfterSave true, Llm.BaseUrl
  https://api.openai.com/v1, Llm.ApiKey empty, Model gpt-4o-mini. No real LLM key yet.
- Game is running (deployed build = HEAD, dialogue open, world 2940x1912 fullscreen); the test
  saves used during verification were removed, so `words.json` starts empty (created on first Save).
- Nothing pushed to GitHub yet.

## What the UI does now

- Left strip (PanelWidth 490, Pad 26, ContentWidth 438, bottom lifted HudBottomOffset 292 units
  above the GameView bottom), painted procedural/torn background, transcript log (history grey,
  newest line bright 26/34, replies orange 23/30 numbered, pinned at bottom), footer strip under
  replies with `✦ Sentence card` button (becomes `✦ Next sentence i / n ›` for multi-sentence cards).
- Transcript scroll: wheel anywhere over the panel, arrows / PgUp / PgDn / Home / End; Follow /
  CardHeld / Unseen logic; "↓ n new lines" / "Jump to latest" pill (panel bottom-right above
  replies; hidden over an open card unless Unseen > 0); scrollbar track/thumb in the panel's right
  margin (`Pad + ContentWidth + 10`, 2 wide track, 5 wide thumb).
- Inline card: `_cardRoot` is a child of `_contentRect` and doubles as `_cardContent`; inserted
  below the owned entry (CardAnchorSeq → same-line entry → after last entry for reply options /
  newest-line cards), CardInlineTopGap 16 / CardInlineBottomGap 18, gold anchor bar at the entry's
  left; backdrop (0.040,0.045,0.055) @ 0.62 inset -14/-10..+14/+9; close `×` top-right (last
  sibling); action chips; sentence `next › i / n` chip; scrolls with the log (single scroll, no
  inner card scroll/fade/`▾ more`). `FROM AN EARLIER LINE` tag no longer shown.
- Cards: word (WordNet senses with POS pills + synonyms chips; offline shows only real action
  chip `Translate to <lang>` (hidden while Loading) + short note; LLM path: meaning in target
  language, PLAIN ENGLISH rephrase, TRANSLATION), phrase (drag-select across words in one line,
  wrapped 22-bold heading, skips DICTIONARY/SYNONYMS, all span chips gold), sentence card
  (footer button / `S`; heading + quote; LLM: GIST / CLAUSES / GRAMMAR / WHAT TO NOTICE / TONE /
  TRANSLATION; offline: Translate chip + hint), translation via keyless `FreeWebTranslator`
  (Google web endpoint `client=dict-chrome-ex`, nested/flat JSON parsed), sentence cycling via
  chip or footer button.
- Hit-testing: word chips and card buttons only inside `_viewportRect`; same word click again
  dismisses card; `×` dismisses; footer chip hidden only if no room.
- HUD button: `.GameView` rect = main camera pixelRect in canvas units (native 2940x1912 →
  2940x1838 at y=37; 1600x1200 4:3 → 1600x1000 at y=100); CanvasScaler reference (1785.6, 1080)
  match 0 (width) = game's HUD scaling × 1.0754 constant; strip piece 100×82 units
  (-800..-700 from view right, 0..82 above view bottom), procedural dark sprite with scratches,
  right-edge alpha fade, slightly ragged top; book glyph 60-unit line-art alpha mask (SDF
  strokes, halfWidth 1.8) tinted warm grey (0.584,0.545,0.498); icon centre (-739, 40), underline
  24×2.5 at y=16; hover (0.78,0.74,0.67); open = gold + underline (open+hover stays gold).
  `UpdateHudVisibility` via `HudMenuController.Current` active + canvas alpha > 0.05; shown only
  when game HUD strip visible. HUD constants relative to GameView.
- Mouse-first alternatives exist for everything: HUD button (toggle), click word, drag phrase,
  footer Sentence button, card `×`, sentence `next ›` chip, Translate chip, pill, wheel / footer.
  Hotkeys H / Backspace / S / T / arrows mirror them; Esc, digits, Q, O, L never intercepted.

## Core (src/DiscoStudy.Core) quick map

`StudyStore.cs` (intents/actions/executor + side effects), `StudyState.cs` (StudyCard Scope
Word/Sentence, Translation/TranslationStatus/TranslationError/ActionHint; StudyState fields incl.
Transcript, Follow, CardHeld, Unseen, CardAnchorSeq), `StudyReducer.cs` (pure; CaptureChanged keeps
Options instance when unchanged; CardShown cardHeld = state.Follow; FollowLatest clears CardHeld;
CountAppended overlap logic; TranslationUpdated/HintShown/SentenceUpdated),
`StudyPrompts.cs` (Version "3", NormalizeLevel, System/SystemSentence/User/UserSentence, compact
answers), `OpenAiCompatibleClient.cs` (CompleteAsync with max_tokens 400/560; cancellation
rethrow), `FreeWebTranslator.cs` (ITranslator, keyless; endpoint client=dict-chrome-ex; en
shortcut; cancellation), `ExplanationCache.cs` / `SentenceCache.cs` (BuildKey incl. level +
prompt version; unique temp files; non-object JSON root guard; delete-then-move still),
`SentenceSplitter.cs` (abbreviations strong/weak, decimals), `WordForms.cs` (-s before -es,
-ier/-iest→y, does→do, goes→go), `SentenceExplanation.cs`, `LlmExplanation.cs`,
`DialogueTranscript.cs`, `DialogueTokenizer.cs`, `WordNetDictionary.cs`, `StudyFormat.cs` (still
contains old unshown helpers: Status, Title, Llm text — tests use them), `Mvi/Store.cs`.
`StudyPanelBehaviour.cs` (~3200 lines, legacy Unity UI built at runtime), `Plugin.cs`,
`DialogueCapture.cs`, `SubtitleProbe.cs` (ProbeEnabled only gates logging; capture always runs).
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
  `docs/decisions.md` #5). Rows: word, lemma, line, speaker, entryKey, gloss (up to 2 WordNet
  senses "(pos) gloss" per line), meaning/rephrase/translation (AI fields if fetched; keyless
  Translate answer kept as translation), language, savedAtUtc, status `learning`|`tray`. Dedupe =
  entryKey + case-insensitive word. Session = 20-min gap between saves: 1–8 `learning`, 9–12
  `tray` (recap tray, excluded from Anki export), 13th `SessionFull`. Atomic temp+replace write,
  rollback on I/O failure, unreadable file moved to `words.json.corrupt-<time>` (`LoadError`).
- Core `AnkiExporter`: one note per `learning` row deduped word+line; front = speaker + line with
  one `{{c1::word}}` (first whole-word case-insensitive match; HTML-escaped; appended-cloze
  fallback); back = meaning (L1) else WordNet gloss, then Plain English rephrase, then
  Translation · <lang>; tags `disco-study lang::<slug>`. Mirrored in
  `tools/anki/export_anki.py` (stdlib only): `python3 tools/anki/export_anki.py <words.json>
  --out DIR` → `disco-study.apkg` (legacy schema-11 package, cloze note type "DiscoStudy
  Sentence Cloze", deck "Disco Study"; GUID = sha1(entryKey+"\n"+word)) + `disco-study.csv`.
  Verified by importing the .apkg into Anki's Python backend (25.09.5): cloze renders `[...]`,
  answer fields render, re-import dedupes.
- Store/state: `StudyIntent.SaveCard`, `StudyAction.CardSaved`, `StudyCard.Saved`/`SaveNote`,
  `StudyDependencies.SavedWords`/`CloseAfterSave`; tapping never writes; deck save closes the
  panel when `CloseAfterSave` is on; tray/duplicate/full keep it open and show the note under the
  AI header; re-tapping a saved word shows `✓ Saved`.
- Plugin: `[Study] CloseAfterSave` config (default true); `WordStore` at
  `BepInEx/plugins/DiscoStudy/words.json`; gold `Save` chip right-aligned in the word/phrase
  card's AI header row (muted `✓ Saved` after saving; `✓` and `Save` render fine); `Ctrl/Cmd+S`
  shortcut consumed for any Ctrl/Cmd+S (with a word/phrase card open it saves; on a sentence card
  or with no card it does nothing — never falls through to plain `S`). Ctrl verified live with
  synthetic key events; Cmd chord untested live — synthetic Cmd+flag events reached the panel as
  plain S, likely a harness limitation, check on real keyboard. Sentence card has no Save chip yet.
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

## Still open / next work

1. **Save follow-ups**: sentence-card notes (`DiscoStudy Sentence` note type, soft 4 / hard 6 per
   session, one key item clozed), recap screen (triage Keep/Drop/Knew-it promoting tray words to
   `learning`, stats strip), Ignore/`known` status, optional AnkiConnect. Cmd+S on a real
   keyboard; tray-save note live check (only Core-tested so far).
2. **Attempt-first gating + sentence-card design gaps**: eligibility filter (skip <4 words /
   interjections / short skill lines, e.g. "Yes?"); guess-first then reveal; translation last and
   counted; verbatim `{text, plain}` chunks with validation; reply-first `Explain sentence` buttons
   under replies + `REPLY OPTION — not chosen yet` tag; no LLM call on tap.
3. **UI polish still open from ui-review / ui-review-2** (P1): original log geometry
   (PanelWidth 520, Pad 55, ContentWidth 410, current 24/32 white, replies 22, RepliesGap 2,
   hanging indent 54); always-visible subtle scrollbar styling; calmer strip texture (512x1024,
   fewer specks, softer outline) + sharper edges; larger card type scale (labels 13, body 16/22,
   quote 17/24, etc.); hover fill / active underline / drag threshold 4 ref; HUD tooltip and
   discoverability cues; gloss polish (MaxSensesShown 2→3 or "+N more", word-boundary clip);
   phrase heading 2-line cap.
4. **Remaining code-review items (low/medium, unfixed)**: reply options keyed by destinationEntry
   collide when replies share a destination; LLM requests not wired to a per-lookup CTS (client
   honours token only); full transcript rebuild on every state change / scroll step (no pooling);
   `Explain grammar` from a word in a multi-sentence line opens sentence 0; cache Set is
   delete-then-move (File.Replace/Move overwrite; netstandard2.1 lacks 3-arg File.Move?);
   HttpClient / static canvas / generated sprites not disposed on rebuild; dead StudyFormat
   helpers + tests only; `LlmExplanation` non-object JSON; SentenceSplitter digit-start "3. 5".
5. **Learning-review roadmap**: 2-minute recap (Keep/Drop/Knew-it), Easy English `Q` generator,
   paragraph (`P`) / replies-group (`R`) cards, TTS (low value), controller, CJK/RTL fonts.
6. **Blocked on user**: real LLM API key (only mock tested live; sentence card LLM path verified
   with mock), Windows build/test (`scripts/install-windows.ps1` missing), pushing repo to GitHub.
7. Verify after any change: run tests, build Release, deploy via restart.sh or manual copy,
   screenshot-verify in game, commit after each increment. Re-review with a subagent after big
   increments (the user asked "dont forget to review").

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

- `DialogueTokenizer` — splits a dialogue line into word / whitespace /
  punctuation tokens with spans into the original string (used to render
  tappable words).
- Lookup, language packs, prompt building, cache, Anki export (later steps).

### Plugin

Thin shell around the game. Compiled locally on each platform against interop
assemblies generated from the user's own game folder; never built in CI.

- Capture: Harmony patches on the dialogue / localisation text path (probe
  first: log line + speaker + entry id).
- UI: Unity UGUI canvas created at runtime; tappable words + lookup card.
- Lookup: Core library; optional LLM over HTTPS with the user's own key.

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
  -> Hook (I2 Localization / Dialogue System state)
  -> Study panel (tokens from Core)
  -> word click
       -> offline pack (WordNet definitions + Wiktionary EN->XX)
       -> LLM (meaning in context, rephrase, translation)  [cached by line+word]
  -> Save (SQLite) -> Anki export
```

## Privacy and content rules

- No game text, extracted dialogue, generated packs, caches, saves or interop
  assemblies in git; all generated locally.
- LLM calls are optional and go only to the endpoint the user configured with
  their own key (or a local Ollama server). No telemetry.

## Study panel (in-game, macOS verified)

- Injected MonoBehaviour `StudyPanelBehaviour` (ClassInjector) drives everything from `Update`.
- Hotkey: `Study.Hotkey` (default `H`; function keys need Fn on Mac keyboards). Toggle key or
  Backspace closes the panel; Esc is left to the game (pause menu).
- The panel is a runtime Unity UI canvas (CanvasScaler 1920x1080 reference) anchored bottom-right:
  title with speaker, line tokens (legacy `Text` chips, one per token, manual wrapping), divider,
  word card. The full-screen dim image has `raycastTarget` on, so clicks on the panel do not reach
  the game dialogue.
- Player's own text: the panel also shows **YOUR REPLIES** — the current reply options from
  `DialogueManager.currentConversationState.pcResponses` (polled every 10 frames, stored in
  `DialogueCapture.Options`). Each option is rendered as a tappable line whose line identity is
  the destination entry (e.g. `29:582`, speaker `You`), so the card context and the cache key are
  per option. Spoken player lines and skill-voice lines also arrive through the same
  subtitle/entry hooks as NPC lines.
- Clicking a word chip (main line or reply option): WordNet senses (lemma via `WordForms`
  candidates + exception lists), then an OpenAI-compatible LLM call cached in
  `BepInEx/plugins/DiscoStudy/cache/<sha256>.json`.
- Fonts: `Font.CreateDynamicFontFromOSFont` currently throws inside Il2CppInterop
  (`Font..ctor(Il2CppStringArray, Int32)` not found), so the built-in dynamic Arial is used.
- The game destroys our canvas on scene load even with `DontDestroyOnLoad`; the panel detects
  `_root == null` in `Update` and rebuilds itself.
- WordNet data: `BepInEx/plugins/DiscoStudy/data/wordnet-en.tsv`, built locally with
  `tools/wordnet/build_wordnet.py` from the WordNet 3.1 dict (207k senses, 148k lemmas, ~250 ms load).
- LLM settings live in `BepInEx/config/dev.discostudy.plugin.cfg` under `[Llm]`
  (`BaseUrl`, `ApiKey`, `Model`) and `[Study]` (`Hotkey`, `TargetLanguage`, `LearnerLevel`).

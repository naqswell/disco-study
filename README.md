# Disco Study

An English-learning layer for **Disco Elysium: The Final Cut** on Windows and macOS.
You bring your own copy of the game; the tool adds an in-game study panel with
word definitions, plain-English rephrasing and translation into your language.

> Status: early development. The repository layout, the game-free core library and
> the macOS build pipeline exist; the in-game plugin is next.

## What it does (target)

- **Study panel** — a hotkey pauses the dialogue and shows the current line as
  tappable words, drawn inside the game by the plugin.
- **Word card** — definition and synonyms (WordNet), meaning in this sentence,
  a plain-English rephrase, and a translation into your language.
- **Your language** — the explanation language defaults to the game's own
  secondary language and can be changed; offline dictionary packs come from
  Wiktionary extracts (any language), with an LLM fallback for the rest.
- **Review** — looked-up words are saved locally with their original line and
  exported to Anki.
- **Easy English pack** — optional local generator that rewrites dialogue into
  simpler English; toggle it in game with the built-in `Q` language switch.

## How it is built

| Part | What it is |
|---|---|
| `src/DiscoStudy.Core` | Plain .NET library — tokenizer, lookup, packs, prompts, cache, Anki export. No game references, tested in CI. |
| `src/DiscoStudy.Plugin` | BepInEx 6 (IL2CPP) plugin — Harmony hooks, in-game UI. Built locally per platform against interop assemblies generated from the user's own game. |
| `tools/` | Python toolbox — dictionary pack builder, Easy English pack generator, Anki helpers. |
| `scripts/` | Install scripts for Windows and macOS. |

The same C# plugin source is compiled twice: Windows x64 against stock
BepInEx 6 IL2CPP, and macOS arm64 against a patched BepInEx loader that runs
natively on Apple Silicon. See [docs/architecture.md](docs/architecture.md).

## Requirements

- Disco Elysium: The Final Cut from Steam (Windows x64 or macOS on Apple Silicon).
- For building: .NET SDK and Python 3.

## Nothing from the game lives in this repository

Game text, extracted dialogue, generated packs, interop assemblies and saves are
never committed — they are produced locally from your own copy and ignored by
git. The repository ships code, prompts, tools and synthetic samples only.
Dictionary data packs are CC BY-SA 4.0 with attribution.

## Credits and licenses

- Code: MIT (`LICENSE`).
- Dictionary data: WordNet 3.1 (WordNet license), Wiktionary extracts
  (CC BY-SA 4.0, via Kaikki/Wiktextract).
- macOS loader: vendored, unmodified build of
  [NonVisualCalculus](https://github.com/rashadnaqeeb/NonVisualCalculus) by
  Rashad N. (MIT), itself built from BepInEx 6 (LGPL-2.1), Il2CppInterop,
  HarmonyX, Dobby and UnityDoorstop. License notices are kept alongside the
  loader when installed and are not part of this repository's source.
- Disco Elysium is © ZA/UM. This project is unofficial and not affiliated with
  or endorsed by ZA/UM.

## Development

```sh
dotnet test tests/DiscoStudy.Core.Tests      # core library tests
python3 -m compileall tools                   # tools syntax check
```

See [docs/architecture.md](docs/architecture.md),
[docs/decisions.md](docs/decisions.md) and [docs/roadmap.md](docs/roadmap.md).

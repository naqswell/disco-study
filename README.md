# Disco Study

A language-learning layer for **Disco Elysium: The Final Cut** on Windows and macOS.
You bring your own copy of the game; the tool adds an in-game study panel with
word definitions, simpler rephrasing in the language you are learning, and translation into your explanation language.

> Status: study-panel working on macOS. The panel is docked on the left and
> follows the dialogue live (new spoken lines and reply options update in place);
> `H` hides/shows it. The current line and your own reply options are both
> tappable. Word cards are free-first: a tap shows dictionary senses (installed
> Wiktionary language pack for the taught pair, or WordNet for English, or the
> keyless free web dictionary when neither has the word) with target-language
> translations and synonyms — no LLM call and no API key. `Show me more`,
> `Meaning in <language>` and `Translate to <language>` add the optional AI ladder
> (Apple Intelligence by default on supported Macs, or an OpenAI-compatible
> endpoint with your own key); `Translate to <language>` always works without an
> LLM through the keyless free web translator. Sentence cards open in one click from a speaker name
> explicitly (card `Save` chip or `Ctrl/Cmd+S`) into a local list and exported to
> an Anki sentence-cloze deck with `tools/anki/export_anki.py`. Windows has not
> been tested yet.

## What it does (target)

- **Study panel** — a hotkey pauses the dialogue and shows the current line as
  tappable words, drawn inside the game by the plugin.
- **Word card** — free dictionaries first: an installed Wiktionary language pack
  for your (learned, explanation) language pair, WordNet for English, or the
  keyless free web dictionary fallback; target-language translations and synonyms
  show immediately with no LLM. Then on request a simpler rephrase in the language
  being learned, the meaning in your explanation language, and last the
  translation (each one click; the first reveal is the only AI call). Names and
  made-up words are skipped with no call (English learning only).
- **Sentence card** — click a speaker name in the log (e.g. `KIM KITSURAGI`) or a
  reply option's number (`1.`, …): the explanation opens at once in simpler
  `<LearnLanguage>` — gist, verbatim chunk breakdown, what to notice, grammar and
  tone — with one LLM call (or instantly from cache). A `Translate to <language>` button
  reveals the translation only when you press it. The sentence card also has a
  `Save` chip (or `Ctrl/Cmd+S`) that mines the sentence into the Anki deck with its
  key chunk clozed. Too-short lines and short skill-voice lines are refused with a
  notice on the top row; `S` remains a shortcut for the newest/focused line.
- **Your language** — the explanation language defaults to the game's own
  secondary language and can be changed. Free lookup works without any LLM:
  offline **language packs** built from Wiktionary/Kaikki extracts for any
  language pair, WordNet for English, a keyless **free web dictionary** fallback,
  and a keyless **free web translator** on the card's `Translate to <language>`
  button. The LLM is optional for richer contextual explanations.
- **Review outside the game** — an explicit `Save` on a word/phrase or sentence
  card adds it, its original line and the answers shown to a local list
  (`words.json`); lookups are never saved by tapping. There are no caps, trays or
  learning statuses in the game: `tools/anki/export_anki.py` turns every saved word
  and sentence into an `.apkg` (and CSV) with two cloze note types (`DiscoStudy
  Sentence Cloze` for words, `DiscoStudy Sentence` for sentence cards), a
  self-contained deck file you can send or import whenever you want — no Anki
  server needed. How you study the cards is up to you (Anki deck options,
  scheduling, etc.).
- **Language-agnostic by design** — the language being learned (`Study.LearnLanguage`) and
  the explanation language (`Study.TargetLanguage`) are settings; word, sentence and paragraph
  cards already explain in simple `<LearnLanguage>`. The old English-only "Easy English"
  rewrite pack is retired; any future `Q` rewrite pack would be generated per-user in the
  language the user is learning, not English-only.

## How it is built

| Part | What it is |
|---|---|
| `src/DiscoStudy.Core` | Plain .NET library — tokenizer, lookup, packs, prompts, cache, Anki export. No game references, tested in CI. |
| `src/DiscoStudy.Plugin` | BepInEx 6 (IL2CPP) plugin — Harmony hooks, in-game UI. Built locally per platform against interop assemblies generated from the user's own game. |
| `tools/` | Python toolbox — WordNet builder, Wiktionary language-pack builder, Anki helpers. |
| `scripts/` | macOS installer and Apple Intelligence build helper (Windows installer not built yet). |

The same C# plugin source is compiled twice: Windows x64 against stock
BepInEx 6 IL2CPP, and macOS arm64 against a patched BepInEx loader that runs
natively on Apple Silicon. See [docs/architecture.md](docs/architecture.md).

## Requirements

- Disco Elysium: The Final Cut from Steam (Windows x64 or macOS on Apple Silicon).
- For building: .NET SDK and Python 3; on macOS, Xcode Command Line Tools
  (`swiftc`) to build the Apple Intelligence helper.
- Optional local AI on macOS 26+ (Apple Silicon): Apple Intelligence enabled in
  System Settings; the plugin uses it by default when available.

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
python3 -m unittest discover -s tools/anki -p "test_*.py"   # Anki exporter tests
python3 -m unittest discover -s tools/packs -p "test_*.py"  # language-pack builder tests
```

### Local data the plugin needs

- `BepInEx/plugins/DiscoStudy/data/wordnet-en.tsv` — free English dictionary; build it from
  WordNet 3.1: `python3 tools/wordnet/build_wordnet.py <wordnet dict dir> <output tsv>`.
- **Free language packs** — drop `.tsv` / `.tsv.gz` files into
  `BepInEx/plugins/DiscoStudy/data/language-packs/` (no native database library needed).
  Build one from a Kaikki/Wiktextract JSONL dump for any language pair:

  ```sh
  # English Wiktionary → Russian explanations (data is CC BY-SA 4.0, from Wiktionary)
  python3 tools/packs/build_pack.py kaikki.org-dictionary-English.jsonl \
      BepInEx/plugins/DiscoStudy/data/language-packs/en-ru.tsv --target-code ru
  # German Wiktionary → Russian, gzipped
  python3 tools/packs/build_pack.py kaikki.org-dictionary-German.jsonl.gz \
      BepInEx/plugins/DiscoStudy/data/language-packs/de-ru.tsv.gz \
      --learn-code de --target-code ru
  ```

  Packs are loaded at startup (logged in `LogOutput.log`, listed in Settings). A matching
  pack is used first for its language pair; English falls back to WordNet when the pack
  has no entry. When no local dictionary has a word, the card asks the **free keyless web
  dictionary** (`translate.googleapis.com`, `dt=bd`) and updates in place; no account or
  API key is needed, though that public endpoint is rate-limited and may change.
- **Free translation** — the `Translate to <language>` button on word, sentence and
  paragraph cards uses a keyless web translator (`FreeWebTranslator`) whenever the LLM has no
  translation or is not configured. Free dictionaries and translation work with no LLM at all.
- LLM (optional): on macOS 26+ with Apple Intelligence available, the plugin uses Apple
  Intelligence on-device by default (no API key). Build the bridge with
  `scripts/build-apple-ai.sh` into `BepInEx/plugins/DiscoStudy/DiscoStudyAppleAI`
  (or let `scripts/install-macos.sh` build it). To use a cloud or local
  OpenAI-compatible endpoint instead, set `[Llm] Provider = openai`, `BaseUrl`,
  `ApiKey` and `Model` in `BepInEx/config/dev.discostudy.plugin.cfg`
  (`Provider = auto` is the default: Apple Intelligence when available, else the
  HTTP endpoint when the key is set; `Provider = apple` forces Apple Intelligence).
  Set `[Study] LearnLanguage` for the language you are learning (default `English`;
  WordNet only applies to English) and `[Study] TargetLanguage` for the language
  of explanations and translations. `[Study] TranslateOnlyReplies = true` (default
  `false`) keeps NPC sentence cards in the language you are learning and shows the
  `Translate to <language>` button only on your own reply option cards (word cards
  keep their full ladder).

  **More lookup scopes:** click the em dash after a speaker name (`KIM KITSURAGI — `) to open
  the **Paragraph** card for that dialogue beat (gist, situation, useful chunks, closer-look
  sentences, what to notice, on-demand translation). Click the dash after a reply number
  (`1. - `) to open the **Replies** card explaining all reply options at once (plain meaning,
  tone, how they differ — no recommendation, no translation). Sentence cards still open from the
  speaker name and reply number; paragraph and replies cards are lookup-only and are not saved.

  **In-game settings:** click the sliders icon on the HUD strip (left of the study
  book icon) to open Settings. You can pick the explanation language, the language
  being learned, learner level, AI provider (Auto / Apple Intelligence /
  OpenAI-compatible), endpoint presets (OpenAI, Alibaba Token Plan, OpenRouter, Ollama,
  LM Studio) and model presets that follow the endpoint (e.g. Alibaba Token Plan shows
  `qwen3.8-flash`, `qwen3.8-max`, `deepseek-v4.1-flash`, `glm-5.4`, …; OpenAI shows
  `gpt-4o-mini`, `gpt-4o`, …; local endpoints show llama/qwen/mistral names), or type any
  custom endpoint/model with the on-screen mouse keyboard, API key (masked, with
  Edit/Clear and Paste), the free dictionaries status line, the
  Translate-only-replies / Close-after-save toggles and the AnkiConnect URL.
  Changes apply immediately and are saved to the plugin config file. Only
  `Hotkey`, `Docked` and the probe switch remain config-file settings.

`tools/wordnet/build_wordnet.py` builds WordNet; `tools/packs/build_pack.py` builds
Wiktionary/Kaikki language packs. A language-agnostic simplified rewrite pack is optional
future work (never English-only).

### Saved cards → Anki

While playing, open a word, phrase or sentence card and click `Save` (or press
`Ctrl/Cmd+S`). Saved words and sentence cards live in
`BepInEx/plugins/DiscoStudy/words.json` (`words` and `sentences` lists; an
optional `ankiNoteId` field records the AnkiConnect note when one was pushed).
To build an Anki deck:

```sh
python3 tools/anki/export_anki.py <path/to/words.json> --out <folder>
# -> disco-study.apkg  (double-click / File > Import in Anki)
# -> disco-study.csv   (plain CSV fallback)
```

No terminal needed: double-click `tools/anki/Export Disco Study Deck.command` on
macOS (reveals the finished `.apkg` in Finder) or `tools/anki/Export Disco
Study Deck.bat` on Windows. Both run the same exporter with the default
`words.json` and put the deck beside it.

One note per saved word or sentence (every saved row is exported; deduped on
line + word / line + sentence): word front = speaker + the line with the word
clozed, back = meaning in your explanation language (or the WordNet gloss),
simpler rephrase in the learned language, translation; sentence front = speaker +
the sentence with its first chunk clozed (whole sentence when no chunk was
revealed), back = gist, chunk breakdown, what to notice / grammar / tone,
translation. Re-running the export
after more saves only adds new notes — existing cards keep their review history.
Saving never closes the panel: the card stays open with a green `✓ Saved`
banner (and the `Save` chip turns into `✓ Saved`), so you can keep reading,
reveal more, or save other words.

If you use the [AnkiConnect](https://ankiweb.net/shared/info/2055492159) add-on,
set `[Anki] ConnectUrl = http://127.0.0.1:8765` in the plugin config and every
saved card is also pushed straight into your running Anki collection (the deck
and both note types are created on first use). Later reveals of a saved card
update that same Anki note, and the note id is stored on the row in `words.json`.
Leave it empty (default) to use only the portable `.apkg` workflow; a failed push
is only logged and never blocks saving locally.

See [docs/architecture.md](docs/architecture.md),
[docs/decisions.md](docs/decisions.md) and [docs/roadmap.md](docs/roadmap.md).

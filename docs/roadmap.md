# Roadmap

1. [done] **Repo skeleton** — MIT license, README, docs, `DiscoStudy.Core` with tests, CI.
2. [done] **Probe plugin** — loads in BepInEx 6 on Windows and macOS; logs the current
   dialogue line, speaker and entry id when a new line is shown.
3. [MVP done on macOS] **Study panel MVP** — hotkey opens the panel, line shown as tappable words,
   a word click shows a WordNet definition plus one LLM call on the card.
4. **Language packs** — `pack-builder` tool, first Wiktionary-based packs,
   target-language setting, LLM fallback.
5. [done — word/phrase cards] **Saving + Anki export** — explicit `Save` chip / `Ctrl(Cmd)+S` on
   the card, local `words.json` with line context and the answers shown, session caps (8 deck /
   12 hard, recap tray, 20-minute session gap), `tools/anki/export_anki.py` builds an Anki
   sentence-cloze `.apkg` (+ CSV). Sentence-card notes and the recap screen are later steps.
6. **Easy English generator** — per-user rewrite pack built from the user's own
   game install.
7. **First public release** — install scripts and zips for Windows and macOS.

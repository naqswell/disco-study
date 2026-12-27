# Roadmap

1. [done] **Repo skeleton** — MIT license, README, docs, `DiscoStudy.Core` with tests, CI.
2. [done] **Probe plugin** — loads in BepInEx 6 on Windows and macOS; logs the current
   dialogue line, speaker and entry id when a new line is shown.
3. [MVP done on macOS] **Study panel MVP** — hotkey opens the panel, line shown as tappable words,
   a word click shows a WordNet definition plus one LLM call on the card.
4. **Language packs** — `pack-builder` tool, first Wiktionary-based packs,
   target-language setting, LLM fallback.
5. **Saving + Anki export** — SQLite store of looked-up words with line context.
6. **Easy English generator** — per-user rewrite pack built from the user's own
   game install.
7. **First public release** — install scripts and zips for Windows and macOS.

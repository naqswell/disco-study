# tools

Python toolbox for Disco Study. Everything here runs on a normal machine without
the game (except the extractor step, which reads the user's own game install).

Planned tools:

- `pack_builder/` — turns public Wiktionary/Kaikki extracts into a compact
  SQLite dictionary pack for one target language (EN → XX).
- `easy_english/` — generates a plain-English rewrite pack from the user's own
  game text dump (output stays on the user's machine).
- `anki/` — helpers to turn saved words into an Anki deck.

Nothing generated from the game is committed; see the repository `.gitignore`.

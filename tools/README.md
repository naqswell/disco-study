# tools

Python toolbox for Disco Study. Everything here runs on a normal machine without
the game (except the extractor step, which reads the user's own game install).

Tools:

- `apple-intelligence/DiscoStudyAppleAI.swift` — macOS 26+ Foundation Models (Apple
  Intelligence) helper executable, built by `scripts/build-apple-ai.sh` and placed
  beside the plugin DLLs as `DiscoStudyAppleAI`. Protocol: `--probe` returns
  `{"available":…,"reason":…,"model":"apple-intelligence"}`; a normal run reads
  `{"kind":"word"|"sentence","system":…,"user":…,"maxTokens":…}` on stdin and
  returns `{"text":"<JSON answer>"}` (or `{"error":…}`), using `@Generable`
  structured generation. The plugin runs one process per LLM request.
- `wordnet/build_wordnet.py` — builds the compact offline WordNet dictionary
  (`wordnet-en.tsv`) from a local WordNet 3.1 dict directory.
- `anki/export_anki.py` — turns the plugin's saved words and sentence cards
  (`words.json`: `words` and `sentences` lists) into an Anki deck:
  `disco-study.apkg` (cloze note types "DiscoStudy Sentence Cloze" for words and
  "DiscoStudy Sentence" for sentence cards, deck "Disco Study") and a plain
  `disco-study.csv` fallback. One cloze per note, one note per saved word or
  sentence, no duplicates for line + word/sentence. Word notes cloze the saved
  word in its line; sentence notes cloze the first revealed chunk (or the whole
  sentence when no chunk was revealed) and show gist, breakdown,
  notice/grammar/tone and translation on the back. Every saved row is exported
  (no status filtering). The .apkg is a self-contained deck file: send or import
  it when you need it — no Anki server required. Stdlib only.

  ```sh
  python3 tools/anki/export_anki.py <path/to/words.json> --out <folder>
  ```

  Without a path it looks in the default Steam install (`$DISCO_WORDS` first;
  when set it is used exclusively and a missing file is an error). The CSV
  starts with `#columns:Text,Back Extra,Tags`, which Anki's text importer reads
  as a header directive rather than a note. Exit code 0 on success, 1 with a
  message on stderr for missing/invalid input or empty exports.

  Double-click launchers: `anki/Export Disco Study Deck.command` (macOS; also
  reveals `disco-study.apkg` in Finder) and `anki/Export Disco Study Deck.bat`
  (Windows). They pass optional arguments straight to `export_anki.py` and keep
  the terminal window open so the result can be read.

  The cloze/back rules mirror `src/DiscoStudy.Core/AnkiExporter.cs`; keep the
  two in sync (Core tests pin the C# side, `tools/anki/test_export_anki.py`
  pins the Python side with the same expected strings, and the `.apkg` was
  checked by importing it with Anki's own backend):

  ```sh
  python3 -m unittest discover -s tools/anki -p "test_*.py"
  ```

Planned tools:

- `pack_builder/` — turns public Wiktionary/Kaikki extracts into a compact
  SQLite dictionary pack for one target language (EN → XX).
- `easy_english/` — generates a plain-English rewrite pack from the user's own
  game text dump (output stays on the user's machine).

Nothing generated from the game is committed; see the repository `.gitignore`.

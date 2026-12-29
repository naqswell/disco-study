# Roadmap

1. [done] **Repo skeleton** — MIT license, README, docs, `DiscoStudy.Core` with tests, CI.
2. [done] **Probe plugin** — loads in BepInEx 6 on Windows and macOS; logs the current
   dialogue line, speaker and entry id when a new line is shown.
3. [MVP done on macOS] **Study panel MVP** — hotkey opens the panel, line shown as tappable words,
   a word click shows a WordNet definition plus one LLM call on the card.
4. [done 2026-12-29] **Language packs + free dictionaries/translation** —
   `tools/packs/build_pack.py` turns Wiktionary/Kaikki JSONL dumps into compact TSV /
   `.tsv.gz` packs for any learned→target pair (senses, target-language translations,
   synonyms, inflected forms; CC BY-SA 4.0, no native SQLite); the plugin loads packs
   from `data/language-packs/` and shows them on word cards (pack → WordNet for English
   → keyless free web dictionary fallback), with keyless free web translation on cards
   even when the LLM is off; LLM remains an optional richer fallback. Target-language
   setting was already in place.
5. [done — word/phrase and sentence cards] **Saving + Anki export** — explicit `Save` chip /
   `Ctrl(Cmd)+S` on the card, local `words.json` (`words` + `sentences`) with line context and
   the revealed answers (no caps, trays or learning statuses: the mod only mines cards),
   `tools/anki/export_anki.py` builds a portable `.apkg` (+ CSV) with `DiscoStudy Sentence
   Cloze` word notes and `DiscoStudy Sentence` sentence notes. AnkiConnect is an optional
   implemented setting (`[Anki] ConnectUrl`, off by default), documented in the README.
6. **[dropped as English-only] Easy-language rewrite pack** — the old "Easy English"
   `Q` generator assumed Russian learners of English; the project is now language-agnostic
   (`Study.LearnLanguage`). If a `Q` rewrite pack is ever built it must generate a simplified
   rewrite in whatever language the user is learning (per-user, from their own game install),
   never English-only. The on-demand simple-`<LearnLanguage>` word/sentence/paragraph
   explanations already cover simplified reading without a separate pack.
7. **First public release** — install scripts and zips for Windows and macOS.

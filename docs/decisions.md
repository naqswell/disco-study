# Decisions

Agreed decisions for the project (from planning rounds).

1. **Cross-platform native plugin** — one BepInEx 6 IL2CPP C# plugin built for
   Windows x64 (stock BepInEx 6 IL2CPP) and macOS arm64 (vendored MIT patched
   BepInEx loader from NonVisualCalculus). No CrossOver/Wine.
2. **In-game study panel** — plugin draws a Unity overlay: hotkey opens panel,
   current line shown as tappable words, word click opens a card (definition,
   meaning in context, plain-English rephrase, translation), Esc closes.
3. **Capture via Harmony on the game's text path** — I2 Localization lookup
   (`LocalizationManager.GetTranslation` / `GetLocalizedTerm`) plus Dialogue
   System state for speaker and entry id. No OCR.
4. **Offline-first lookup, LLM on demand** — WordNet definitions + Wiktionary
   EN->XX packs answer instantly; LLM produces contextual meaning, rephrase,
   translation; cached per (target language, active model, level, prompt version,
   line, word). *Updated 2026-12-28:* on macOS 26+ with Apple Intelligence
   available, the local on-device model (Foundation Models through a small Swift
   helper) is the default provider (`Llm.Provider = auto`); otherwise an
   OpenAI-compatible HTTP endpoint with a config key is used (OpenAI, OpenRouter,
   Ollama, ...), else offline only. `Provider = apple` / `openai` force one;
   cache keys use `apple-intelligence` vs the configured HTTP model.
5. **Save looked-up words + Anki export** — local word list with line context;
   CSV/.apkg on demand; AnkiConnect optional; explicit Save by default.
   *Updated 2026-12-28:* the list is `words.json` beside the caches, not SQLite
   — the IL2CPP plugin stays free of native libraries on macOS and Windows, and
   `tools/anki/export_anki.py` (Python stdlib) reads it directly to build the
   sentence-cloze `.apkg`. Explicit Save only (card `Save` chip or `Ctrl/Cmd+S`;
   tapping never saves); dedupe per line + word/sentence; saving always keeps the
   panel open with a green `✓ Saved` banner (no auto-close setting); sentence
   cards save into the same `words.json` (`sentences` list) and
   export as their own `DiscoStudy Sentence` cloze note type (one key chunk clozed;
   back = gist, breakdown, notice/grammar/tone, translation).
   *Updated 2026-12-28 (product direction):* **the mod does not manage learning** —
   in game the user can only look things up (definitions, translation, grammar
   explanations) and add cards to Anki. Removed the session caps (8/12), recap
   tray and learning statuses: every saved word goes straight to the word list
   and the export; how to learn is the user's choice (e.g. Anki deck options).
   The export is a portable deck file (`disco-study.apkg`) the user can send or
   import whenever needed — no Anki server required. *Added 2026-12-29:* AnkiConnect
   is an optional setting only — `[Anki] ConnectUrl` (empty by default = off);
   when set, a card save also pushes the note to the running Anki app
   (`AnkiConnectClient`, creates the deck/note types on first use), a failed
   push is only logged, never blocking or undoing the local save, and the note
   id is kept on the row (`words.json` `ankiNoteId`) so later reveals update
   the existing note with `updateNoteFields`.
6. **Easy-language rewrite pack (`Q`)** — the old "Easy English" pack idea is retired as
   English-only. The project is language-agnostic (`Study.LearnLanguage`); a substitute-language
   rewrite pack is optional future work and would have to rewrite in the language the user is
   learning (per-user, from their own game install), toggled with the game's Q key.
7. **One repo, three build targets** — shared C# plugin source compiled per
   platform + Python toolbox on the dev machine; macOS installer bundles the
   patched loader; Windows installer is a plain plugins copy.
8. **Vertical slice first** — probe plugin on both platforms, then study panel
   MVP.
9. **Target language is a setting, never hard-coded** — default from the game's
   secondary language, overridable; prompts built from language and script;
   UI strings externalised. *Updated 2026-12-29:* `Study.LearnLanguage` (default
   English) selects the language being learned — the language of the game line and
   of the simpler explanation/rephrase; `Study.TargetLanguage` is the explanation/
   translation language. Both are parameters of every prompt and cache key;
   WordNet / English name-skip apply only when learning English.
10. **Installable language packs + free fallbacks** — `tools/packs/build_pack.py`
    turns Wiktionary/Kaikki extracts (CC BY-SA 4.0) into compact TSV / `.tsv.gz`
    packs (not SQLite: the IL2CPP plugin stays free of native libraries) with
    senses, target-language translations, synonyms and inflected-form exceptions;
    the plugin loads `data/language-packs/` at startup. Lookup order for a word is
    matching pack → WordNet (English) → keyless free web dictionary (online) → LLM
    for richer explanations. Cards' `Translate to <language>` always falls back to
    the keyless free web translator, so dictionaries and translation work with no
    LLM/API key; languages without a pack are covered by the free web dictionary
    and translator.
11. **Public repo hygiene** — code MIT, packs CC BY-SA 4.0 with attribution,
    docs CC BY 4.0. Never commit game text, extracted dialogue, generated Easy
    English packs, LLM caches, saves, interop assemblies, game assets.
12. **Any future rewrite pack is a per-user, language-agnostic generator** — repo ships
    generator, prompts and a synthetic sample only; never English-only, never committed packs.
13. **Core/Plugin split for CI** — `DiscoStudy.Core` has no game references and
    is tested in GitHub Actions; `DiscoStudy.Plugin` is compiled locally per
    platform; `tools/` has its own CI job; releases ship zips per platform.
14. **Public roadmap order** — see `docs/roadmap.md`.

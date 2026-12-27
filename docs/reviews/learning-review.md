# Disco Study — learning review

Status: review, Dec 2026. Compares today's learning experience with `docs/ux/learning-process.md`, `sentence-paragraph-lookup.md`, `chat-history-panel.md`, `ui-design.md`, `docs/ux/README.md`. Read-only: no code changed, game not launched. Read: `StudyPrompts`, `StudyFormat`, `StudyStore`, `StudyState`, `StudyReducer`, `OpenAiCompatibleClient`, `ExplanationCache`, `SentenceCache`, `StudyPanelBehaviour`, `Plugin` (at `142d9d2`; phrase drag from `703a338` noted below).

## 0. Verdict

Working: live transcript with tappable history, offline WordNet senses with POS chips, sentence and phrase cards, config for language and level. Missing: what makes words stick. No attempt-first step, Russian meaning and translation appear the instant the model answers, nothing can be saved. An Anki user with a teacher gets no reviewable artifact.

## 1. Documented loop vs. actual behaviour

| Documented | Today | Effect |
|---|---|---|
| Ladder: tap = WordNet; LLM rung 2; L1 rung 3; translation rung 4 | LLM fires on every tap; `RebuildCard` prints `MeaningHere` (20 pt bold, first), `PLAIN ENGLISH`, `TRANSLATION` together | L1 dominates; no guess; paid call per tap incl. names |
| Attempt prompt ("Say your guess, then…") | absent on both cards | answers given, not earned |
| `LearnerLevel` drives the rephrase | `StudyPrompts.System` hard-codes "simple B1 English"; `User` passes `LearnerLevel` | A2/B2 settings contradict themselves |
| Cache key = language, model, level, prompt version | `BuildKey` = language+model+entry+word; `SentenceCache` adds the sentence only | prompt/level fixes never reach cached cards; no Regenerate |
| Tapping ≠ saving; Save/`Ctrl+S`, statuses, cap 8 (12), recap, Anki | nothing saved; only cache files exist | incidental reading only (~9–18%); no review, recap or teacher material |
| Sentence card: pill + `S`, eligibility, gated sections, translation last | `S` only: no button, no hint (`4ba0245`); fires on any line incl. "Yes?"; all sections and translation shown at once | mouse-only learner never finds it; wasted calls; no attempt |
| Chunks verbatim + gloss, validated | `clauses`: flat string array, no verbatim item, no validation | no cloze base; invented chunks pass |
| Replies never judged | a word tapped in a reply makes it `card.Line`; `S` explains it as spoken, untagged | model may hint at consequences |
| No fake controls | offline "Translate to Russian" / "Explain grammar" pills are inert (`CardPill` → `raycastTarget = false`; card not hit-tested) | fake buttons |
| Open on `H` only; one-two rule; translations counted; names skipped | `UpdateAutoVisibility` opens the panel in every conversation; no counters, no stop-list | strip always on; "Revachol" gets a call and an invented gloss |
| `UiScale`, keyboard parity, output caps | no text size, no word focus/arrows/Enter; card labels 12–15 px in a 490 px strip; no `max_tokens` | Cyrillic L1 hard to read; mouse-only; unbounded output |

- Phrase drag (`703a338`) reuses the word prompt: every phrase shows `No dictionary entry for "…"` and fires the LLM at once.
- Conflict: `learning-process` §2.2 forbids auto-open, `chat-history-panel` wants docked from startup; code follows the second. Drift: `learning-process` §4 still calls the reveal patch future work; `README.md` describes Save/Anki as live.

## 2. Prompt review

### Word card (`System` / `User`)

1. **Hard-coded B1** in `System`; `Learner level:` in `User` has no definition, so "A2" vs "B2" changes nothing.
2. **`word_meaning` asks too much**: "1–2 short sentences … base form and nuance" yields long Russian essays with grammar terms. Lead with what it means *here*, cap ~25 words, forbid metalanguage.
3. **No names/invented-word route.** Add `is_name` and a short note; UI shows "Name or made-up word — skip".
4. **No grounding or limits.** Say: explain only this line, never mention plot or other characters; per-field char caps; `max_tokens ≈ 350`.
5. **Rephrase drops the target word.** Ask to keep the word or a simple form so its meaning is clear from context; define the level (top-2,000 words, ≤ 15 words per sentence).
6. Mark the input as "an NPC line or a reply option the player is considering".

```text
You are an English tutor for a Russian-speaking learner at CEFR {level} playing Disco Elysium (literary C1-C2 English).
Explain only the given line and word or phrase. Never mention plot or anything outside the line. Never invent a meaning for a name.
{levelGuide}  // A2-B1: top-2000 words, <= 15 words per sentence, no grammar terms; B2+: idiom allowed
Reply with ONLY JSON:
{"is_name": false,
 "word_meaning": "in {targetLanguage}, <= 2 short sentences: meaning IN THIS LINE first, then base form; no grammar terms",
 "rephrase": "the line in {level} English, same meaning, keeping the word or a simple form of it so its meaning is clear",
 "translation": "natural {targetLanguage} translation of the line"}
Proper name or made-up word: "is_name": true and a short note in word_meaning.
```

### Sentence card (`SystemSentence` / `UserSentence`)

1. **`clauses` schema is ambiguous**: one string array for "chunks, each with its meaning"; models return chunk+gloss or glosses only. Use `[{"text": verbatim, "plain": gloss}]`, 2–4 items, validate `text` as a substring; a cloze needs this later.
2. **Level is named, not defined.** Add the §6 rules: gist in top-2,000 words, ≤ 15 words per sentence; grammar in everyday words, one point, may be empty at A2–B1.
3. **No context.** Elliptical lines ("I have. Yes.") are split and sent alone; pass the preceding sentence of the same entry as `Context (do not explain)`.
4. **No everyday-English steer.** Add to `notice`: name a reusable everyday chunk (phrasal verb, collocation, polite formula) if there is one.
5. **Reply-option exposure**: "one of the player's reply options, not yet chosen; do not judge it, do not say what it leads to."
6. No spoiler rule, no length caps. Add "do not reveal or guess plot or outcomes", gist ≤ 240 chars, `max_tokens ≈ 480`, `response_format: json_object` where supported.

```text
You are an English teacher for a {level} learner reading Disco Elysium (C1-C2). Explanation language: {targetLanguage}.
Explain only the sentence below. The context is for understanding only - do not explain it. Do not reveal or guess plot or outcomes.
Reply with ONLY JSON:
{"gist": "1-2 English sentences at {level}: top-2000 words, <= 15 words each; what the speaker means",
 "chunks": [{"text": "verbatim words from the sentence", "plain": "what this part means, simple {level} English"}],
 "grammar": "one point in {targetLanguage}, everyday words, no grammar terms at A2-B1; may be empty",
 "notice": "one line in {targetLanguage}: what to notice; name a reusable everyday phrase if there is one",
 "tone": "one line in {targetLanguage}",
 "translation": "natural {targetLanguage} translation"}
2-4 chunks. "text" must be copied exactly. Never add words not in the sentence.
```

## 3. Learning-efficacy risks for this learner

- **Coverage.** A2–B1 on C1–C2 Disco sits far below the 95% floor; without Easy English or a "gist only" habit, every line invites a full lookup and fatigue wins.
- **Translation as default.** The card leads with Russian and shows the translation inline; no attempt, no counter, no advice.
- **No output, no review.** Nothing saved: no Anki card, no recap retelling, no record for the teacher.
- **Wrong vocabulary, high friction.** Taps land on literary rarities, not work-chat English; a network call per tap while the game waits; unlabelled book icon, `S` invisible; 12–15 px card text, no scale, no keyboard lookup.

| Proposed work | Value | Effort | Verdict |
|---|---|---|---|
| Reveal gating (`T`) + level-aware prompts + cache-key v2 | very high | low | **first** |
| Save → local list → Anki sentence-cloze export | highest (closes the loop) | medium | **second** |
| Sentence card by button, reply-first | high (replies are the decision risk) | low | **third** |
| Session caps + 2-minute recap | high | medium | after Save only |
| Easy English `Q` pack | highest ceiling for comprehension | high | next round; fixes the mismatch at its source |
| Metrics | diagnostic only | low | log events alongside Save; no UI yet |
| TTS | low here | medium | defer: NPC lines are already voiced |

## 4. Next three increments

### A. Level-aware, gated card

`StudyPrompts` (prompts above; `System(targetLanguage, learnerLevel)`), `OpenAiCompatibleClient` (`max_tokens`, optional JSON mode), `ExplanationCache` / `SentenceCache` (key v2 = target, model, level, prompt version, entry, word/sentence), `StudyState` / `StudyStore` (`Reveal(depth)` intent; no LLM call on tap, first call on rung 2; cached cards open at rung 1), `StudyFormat`, `StudyPanelBehaviour` (WordNet + attempt line only; Russian and translation behind a button and `T`; wire or delete the offline pills; card label minimum 14 px; `Study.UiScale` 100/115/130%).

Done when: tapping a word makes 0 explainer calls in a Core test, rung 2 makes 1; Russian and translation stay hidden until requested on both cards; changing `LearnerLevel` changes the cache key; no "B1" literal outside a level guide; a capitalised WordNet miss shows "Name or made-up word — skip" with no call; every action has a visible button and a key.

### B. Save + Anki sentence-cloze export

New Core `WordStore` (SQLite beside the cache: word, lemma, line, speaker, entry key, gloss, LLM fields fetched, target language, reveal depth, time, status `learning`) and `AnkiExporter` (one note per saved word: front = line with the word clozed + speaker; back = L1 meaning or WordNet gloss, rephrase, translation collapsed); `StudyIntent.Save` + `Ctrl/Cmd+S` + on-card `Save`; auto-close after save; cap 8 soft / 12 hard into a tray; `Plugin` wiring; `tools/` export to CSV/`.apkg`.

Done when: tapping never writes to `WordStore`; Save at rung 1 exports the WordNet gloss, at rung 3–4 adds the L1 meaning; the 9th save goes to the tray; the export imports into Anki, one cloze per note, no duplicates for word + line; Core tests cover cap, tray, cloze markup.

### C. Discoverable, reply-first sentence card

New Core `SentenceEligible(text, speaker)` (< 4 tokens or < 3 content words, interjections, stage directions → inert, "Too short — tap a word"), `SentenceExplanation` (`chunks` as `{text, plain}` with substring validation; preceding-sentence context), sentence prompt above, `StudyStore.SentenceRequested` accepting a reply option, `StudyPanelBehaviour` (`Explain sentence` button under the newest entry and under each reply option; `S` stays a shortcut; translation behind `Translate to {target}`, counted; after 3 in a row one advice line; reply-option card tagged `REPLY OPTION — not chosen yet`).

Done when: a mouse-only player opens a sentence card for any reply option in two clicks; "Yes?" gives no card and no call; non-verbatim chunks are dropped in tests; a reply-option card carries the tag; translation is hidden until clicked; the third consecutive translation shows the advice line, never a block.

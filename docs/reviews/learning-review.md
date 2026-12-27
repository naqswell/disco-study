# Disco Study — learning review

Status: review, Dec 2026. Scope: the learning experience the code delivers today, against `docs/ux/learning-process.md`, `sentence-paragraph-lookup.md`, `chat-history-panel.md`, `ui-design.md`, `docs/ux/README.md`. Read-only review: no code was changed, the game was not launched. Sources: `StudyPrompts.cs`, `StudyFormat.cs`, `StudyStore.cs`, `StudyState.cs`, `StudyReducer.cs`, `OpenAiCompatibleClient.cs`, `ExplanationCache.cs`, `SentenceCache.cs`, `StudyPanelBehaviour.cs`, `Plugin.cs`.

## 0. Verdict

What works: a live transcript with tappable history, offline WordNet senses with POS chips, a sentence card type, and config for language and level. What does not: the loop that makes words stick. There is no attempt-first step, the Russian meaning and translation are shown the instant the model replies, and nothing can be saved. For an Anki user with a teacher, the tool currently produces no reviewable artifact at all.

## 1. Documented loop vs. actual behaviour

| Documented | Today in code | Effect on the learner |
|---|---|---|
| Reveal ladder: tap = WordNet only; LLM from rung 2; L1 meaning rung 3; translation rung 4 (`learning-process` §1.3) | `ExecuteWordTapped` calls `RequestExplanationAsync` on every tap; `RebuildCard` prints `MeaningHere` (20 pt bold, first), `PLAIN ENGLISH`, `TRANSLATION` together | L1 is the most prominent text; no guess, no retrieval effort, a paid call on every tap incl. names |
| Attempt prompt ("Say your guess, then…") | absent on both word and sentence cards | answers are given, not earned; van den Broek et al. condition (attempt + feedback) is not met |
| `Study.LearnerLevel` drives the rephrase | `StudyPrompts.System` hard-codes "simple B1 English" while `User` passes `LearnerLevel` | A2 or B2 settings contradict themselves |
| Cache key includes language, model, level, prompt version | `ExplanationCache.BuildKey` = language + model + entry + word; `SentenceCache` adds sentence only | a level change or prompt fix never reaches already-cached cards; no Regenerate |
| Tapping ≠ saving; `Save`/`Ctrl+S`, statuses, cap 8 (12), recap, Anki cloze | nothing is saved; no Save action; only cache files exist | incidental reading only (~9–18% gains); no review, no recap, nothing for the teacher |
| Sentence card: pill + `S`, eligibility rules, gated `What to notice`, translation last | `S` only: no button, no hint in the panel (hints removed in `4ba0245`); fires on any line incl. "Yes?"; shows gist, clauses, grammar, notice, tone and translation at once | mouse-only learner never finds it; wasteful calls on tiny lines; no attempt |
| Chunks verbatim + plain gloss, substring-validated | `clauses` is a flat string array, no verbatim item, no validation | cannot underline key words or build a cloze; invented chunks pass silently |
| Reply options distinct; never recommends | a word tapped in a reply makes that option `card.Line`, then `S` explains it as if spoken; prompt does not say it is an unchosen option | model may judge the reply or hint at consequences |
| Offline state: truthful, no fake controls | offline card draws pills "Translate to Russian" and "Explain grammar" that are inert (`CardPill` → `raycastTarget = false`, card is not hit-tested) | fake buttons; contradicts `ui-design` "no fake Save/Anki" |
| Flow protection: panel on `H` only; one-two rule; translation counted; names skipped | `UpdateAutoVisibility` opens the panel in every conversation; no lookup counter, no rung-4 counter, no name stop-list | 490 px strip is always on; "Revachol" triggers a call and an invented gloss |
| Accessibility: `UiScale`, keyboard parity | no text-size option; no word focus / arrows / Enter; card labels 12–15 px on a 490 px translucent strip | hard to read Cyrillic L1 text at A2–B1; chips are mouse-only |
| Cost/latency caps | request sends model, temperature, messages only: no `max_tokens`, no JSON mode | unbounded output length and latency |
| Doc conflict | `learning-process` §2.2 says never auto-open; `chat-history-panel` says docked from startup. Code follows the second | the "H is a deliberate pause" principle is gone; decide which doc wins |

Doc drift worth fixing alongside code: `learning-process` §4 still lists "Increment 0: patch the reveal" as future work after the sentence card already shipped; `README.md` "what it does" describes Save/Anki as if present (headed "target", but a reader will miss it).

## 2. Prompt review

### Word card (`StudyPrompts.System` / `User`)

1. **Hard-coded B1** in `System`; the user message's `Learner level:` has no definition attached, so the model cannot act on "A2" vs "B2".
2. **`word_meaning` asks too much**: "1–2 short sentences … base form and nuance" invites long grammar essays in Russian. For A2–B1, lead with *what it means here*, then a one-phrase base form; specify no grammar terms; cap at ~25 words.
3. **No names / invented-word route.** Disco is full of invented nouns. Add `is_name` and a short note instead of a confident meaning; the UI shows "Name or made-up word — skip" and offers `Ignore`.
4. **No grounding or length limits.** Say: explain only this line, never mention plot or other characters; add per-field char limits and `max_tokens ≈ 350`.
5. **Rephrase drops the target word.** "rewritten at B1" often paraphrases the word away, so the learner cannot map it back. Ask to keep the word (or a simple form) and make its meaning clear from context; define the level: top-2,000 everyday words, ≤ 15 words per sentence.
6. **Translation is fine as a field**, gating is a UI job — but label the input as "may be an NPC line or a reply option the player is considering".

Suggested wording (system; user message keeps the existing fields, with the line marked as above):

```text
You are an English tutor for a Russian-speaking learner at CEFR {level} playing Disco Elysium (literary C1–C2 English).
Explain only the given line and the given word or phrase. Do not mention the plot, other lines, or anything outside the line. Never invent a meaning for a name or made-up word.
{levelGuide}  // A2–B1: top-2000 words, sentences <= 15 words, no grammar terms. B2+: idiom and nuance allowed.
Reply with ONLY a JSON object:
{"is_name": false,
 "word_meaning": "in {targetLanguage}, max 2 short sentences: what it means IN THIS LINE first, then the base form; no grammar terms",
 "rephrase": "the whole line in {level} English, same meaning; keep the target word or a simple form of it so its meaning is clear from context",
 "translation": "natural {targetLanguage} translation of the whole line"}
If the word is a proper name or made-up, set "is_name": true and put a short note in {targetLanguage} in word_meaning.
```

### Sentence card (`SystemSentence` / `UserSentence`)

1. **`clauses` schema is ambiguous**: one string array for "chunks, each with its meaning" — models return either chunk + gloss or plain glosses, with no verbatim guarantee. Use `[{"text": verbatim, "plain": gloss}]`, 2–4 items, and validate `text` as a substring; this is also what a cloze needs later.
2. **Level is named but not defined.** Add the table from `sentence-paragraph-panel` §6: gist uses top-2,000 words and ≤ 15 words per sentence; grammar in plain everyday words, no metalanguage at A2–B1 (may be empty); one point only.
3. **No context.** Elliptical Disco lines ("I have. Yes.") are split per sentence and sent alone; pass the preceding sentence of the same entry as `Context (do not explain)`.
4. **No everyday-English steer.** The primary user wants work-chat English; add to `notice`: if the sentence contains a reusable everyday chunk (phrasal verb, collocation, polite formula), name it there.
5. **Reply-option exposure.** If the sentence is a reply option: "one of the player's reply options, not yet chosen; do not judge it, do not say what it leads to."
6. **No spoiler rule, no length limits**; add "do not reveal or guess plot or outcomes", char caps (gist ≤ 240), `max_tokens ≈ 480`, `response_format: json_object` where supported.

```text
You are an English teacher helping a {level} learner who reads Disco Elysium (C1–C2) in English. Explanation language: {targetLanguage}.
Explain only the sentence below. The context sentence is for understanding only — do not explain it. Do not reveal or guess plot or outcomes.
Reply with ONLY a JSON object:
{"gist": "1-2 English sentences at {level}: top-2000 words, <= 15 words each; what the speaker really means",
 "chunks": [{"text": "verbatim words copied from the sentence", "plain": "what this part means, simple {level} English"}],
 "grammar": "one point in {targetLanguage}, everyday words, no grammar terms at A2-B1; may be empty",
 "notice": "one line in {targetLanguage}: what to notice; name a reusable everyday phrase if there is one",
 "tone": "one line in {targetLanguage}",
 "translation": "natural {targetLanguage} translation"}
2-4 chunks. "text" must be copied exactly from the sentence. Never add words that are not in the sentence.
```

## 3. Learning-efficacy risks for this learner

- **Coverage.** A2–B1 reading C1–C2 Disco is far below the 95% comprehension floor. Without an Easy English on-ramp or an aggressive "gist only" habit, every line invites a full lookup and fatigue wins.
- **Translation as default.** The AI card leads with Russian and shows the translation inline; there is no attempt, no counter, no advice. This is the exact crutch pattern the docs warn about.
- **No output, no review.** Nothing is saved, so there is no Anki card, no recap retelling, no record to bring to the teacher. Incidental gains stay small.
- **Wrong vocabulary for the goal.** Taps will mostly land on literary rarities; nothing steers towards reusable everyday phrasing, and proper names get confident invented glosses.
- **Cost and flow.** Every tap is a network call while the game waits for a reply, with no output cap; the panel is always on and unlabelled beyond an icon, and `S` is invisible.
- **Legibility.** 12–15 px card text, no text scale, no keyboard lookup path.

Priority among the proposed work (learning value ÷ effort):

| Work | Value | Effort | Verdict |
|---|---|---|---|
| Reveal gating (`T` + staged calls) + level-aware prompts + cache-key v2 | very high | low | **do first** |
| Save → local list → Anki sentence-cloze export | highest (closes the loop) | medium | **do second**, for the Anki habit |
| Sentence card by button, reply-first | high (replies are the decision risk) | low | **do third** |
| Session caps + 2-min recap | high | medium | only meaningful once Save exists; follows it |
| Easy English `Q` pack | highest ceiling for comprehension | high (whole-game generation) | next round; unblocks A2–B1 at the source |
| Metrics | diagnostic only | low | log events alongside Save; no UI yet |
| TTS | low here | medium | defer: NPC lines are already voiced (reading-while-listening is built into the game) |

## 4. Next three increments

### A. Level-aware, gated card (patch)

Modules: `StudyPrompts` (prompts above, `System(targetLanguage, learnerLevel)`), `OpenAiCompatibleClient` (`max_tokens`, optional JSON mode), `ExplanationCache` / `SentenceCache` (key v2 = target, model, learnerLevel, promptVersion, entry, word/sentence), `StudyState` / `StudyStore` (reveal depth, `Reveal(depth)` intent, no LLM call on tap — first call on rung 2; cached cards still open at rung 1), `StudyFormat`, `StudyPanelBehaviour` (render WordNet + attempt line only; Russian and translation behind clickable `Show in Russian ▸` / `T`; wire or delete the offline fake pills; raise card label minimum to 14 px; add `Study.UiScale` 100/115/130%).

Done when: tapping a word makes 0 explainer calls in a Core test; rung 2 makes 1; Russian and translation are hidden until requested on both cards; changing `LearnerLevel` yields a different cache key; no "B1" literal outside a level guide; tapping a capitalised word absent from WordNet shows "Name or made-up word — skip" and makes no call; every action has a visible button and a key.

### B. Save + Anki sentence-cloze export

Modules: new Core `WordStore` (SQLite, beside the cache: word, lemma, line, speaker, entry key, gloss, LLM fields fetched, target language, reveal depth, time, status `learning`), `AnkiExporter` (one note per saved word: front = line with the target word clozed + speaker; back = L1 meaning or WordNet gloss, rephrase, translation collapsed), `StudyIntent.Save` + `Ctrl/Cmd+S` + on-card `Save` button, auto-close on save, session cap soft 8 / hard 12 into a tray, `Plugin` wiring. A `tools/` export command produces the CSV/`.apkg`.

Done when: tapping never writes to `WordStore`; Save at rung 1 exports the WordNet gloss as the answer, at rung 3–4 adds L1 meaning; saved card auto-closes (config on); 9th save lands in the tray; export file imports into Anki with one cloze per note and no duplicate notes for the same word + line; Core tests cover cap, tray and cloze markup.

### C. Discoverable, reply-first sentence card

Modules: new Core `SentenceEligible(text, speaker)` (under 4 tokens / 3 content words, interjections, stage directions → inert with status "Too short — tap a word"), `SentenceExplanation` (`chunks` as `{text, plain}` pairs with substring validation, preceding-sentence context), `StudyPrompts` (sentence wording above), `StudyStore.SentenceRequested` (accepts a reply option; `LearnerLevel` in prompt and key), `StudyPanelBehaviour` (`Explain sentence` button under the newest entry and under each reply option; `S` stays as shortcut; translation behind `Translate to {target}` button and counted; after 3 translations in a row one advice line; sentence card marked `REPLY OPTION — not chosen yet`).

Done when: a mouse-only player can open a sentence card for any reply option in two clicks; "Yes?" gives no card and no call; every returned chunk survives validation or is dropped in tests; a reply-option card never contains recommendation language (prompt + tag); translation is hidden until clicked on word and sentence cards; the third consecutive translation shows the one-line advice, never a block.

# Sentence, phrase and paragraph lookup

Status: proposal, Dec 2026. Companion to [`learning-process.md`](learning-process.md) (word ladder, word states, metrics); extends it, wins on key bindings. No code here.

## Summary (read first)

- **Three scopes, one card.** Phrase (2–6-word drag), Sentence, Paragraph (the beat since your last reply): the word card's anatomy, one unit up.
- **Select, don't hunt.** Pills above the line (`Sentence` / `Paragraph` / `Replies`), keys `S` / `P` / `R`, drag for a phrase. A plain word click still means word lookup.
- **Attempt first, English first, translation last.** One cached LLM call per card; translation is a separate, last, counted click.
- **Paragraph = the block since the last player choice:** current line + ≤ 4 earlier entries, ≤ 120 words.
- **MVP:** sentence and phrase cards, drag range, suppression, cache.

## 1. Three scopes

| Scope | Covers | Card leads with |
|---|---|---|
| **Phrase** | drag of 2–6 words in a line or reply (idiom, phrasal verb, collocation) | what the phrase means here |
| **Sentence** | the line if single-sentence, else one sentence of a multi-sentence entry, or a reply option | gist in simple English |
| **Paragraph** | reply-beat: current line + ≤ 4 earlier entries since the last player choice (≤ 5 entries, ≤ 120 words) | main idea, who wants what, useful chunks, hard sentences |
| **Replies group** | all "YOUR REPLIES" options at once | what each commits you to, how they differ; never picks for you |

A selection of ≥ 7 words, or one containing a finite clause, is treated as a sentence, not a phrase.

## 2. What the card shows

### 2.1 Sentence card — the teacher's answer, in order

| Step | Shows | Revealed by |
|---|---|---|
| 0 · Attempt | "What does this mean? Say it in one line, then reveal." | always |
| 1 · Gist | 1–2 simple-English sentences, level-tuned (`gist`) | `Show meaning` → **first LLM call** |
| 2 · Break it down | 2–4 verbatim chunks glossed in plain English; punctuation cues: dash = afterthought, quotes = who really speaks (`chunks`, `punct`) | same call, shown with step 1 |
| 3 · Notice | tone/subtext in one line; one grammar point in plain terms; 1-line takeaway (`tone`, `grammar`, `notice`) | `What to notice ▸` (no new call) |
| 4 · Translation | natural target-language translation (`translation`) | `Translate to {target}` — **last, counted** |

Why: sentence-level glosses beat word-level ones for learning the words in them (Rassaei & Folse, 2024); syntax is its own comprehension contributor (Park & Elleman, 2026). Attempts help only with feedback (van den Broek et al., 2022), so the reveal is one click. L1 translation helps weaker learners (Prince, 1996) but turns into a crutch when always on: Language Reactor and camera translators show it upfront; Kindle and LingQ sentence mode make it deliberate. We take the tap.

**Leave out:** parse trees and metalanguage, every unknown word, synonym lists, multiple translations, unseen plot, reply advice. Caps: gist ≤ 240 chars, 4 chunks, 3 key items, 1 tone line, 1 notice line.

*Synthetic sample (not game text):* "Not that I mind the rain, but the captain, who had promised us a dry dock by Thursday, has not been seen since." → Gist: "The speaker doesn't mind the rain. The problem: the captain promised a dry dock by Thursday, and nobody has seen him since." → Notice: "The main verb comes late ('has not been seen')." → Translation only if asked.

### 2.2 Phrase card

The word prompt already accepts "word or phrase"; title `PHRASE · "walking stick"`. Order: plain-English rephrase of the line → phrase meaning in the target language → line translation. Key includes the phrase span.

### 2.3 Paragraph card

| Step | Shows |
|---|---|
| 1 · Gist | main idea, 1–2 simple sentences |
| 2 · Situation | who speaks, to whom, what they want or what just happened |
| 3 · Useful chunks | 2–4 reusable phrases with a plain gloss; tap one → its phrase card |
| 4 · Closer look | 1–3 sentence numbers + one-line reason; tap → that sentence card |
| 5 · Translation | per-sentence, last, counted |

Steps 1–4 are one call. Paragraphs are never saved to Anki; save a sentence. A one-sentence beat under 25 words disables Paragraph.

**Replies group** (`R`): each option in plain English + tone (honest, evasive, joking, aggressive), one line on how they differ; no translation, no best choice, no consequences.

## 3. Selection and interaction

One chip per word, click → word lookup, stays the default; scope selectors are additive.

| Input | Result |
|---|---|
| click a word (< 8 px move) | word lookup, unchanged |
| drag chip A → chip B | range lit gold; release opens `PHRASE` card (or `SENTENCE` if ≥ 7 words or a clause) |
| `Sentence` pill / `S` | sentence under the focused word, else sentence 1; `S` cycles sentences in a multi-sentence line |
| `Paragraph` pill / `P` | paragraph card (beat needs ≥ 2 entries) |
| `Replies` pill / `R` | replies-group card; `R` cycles single reply-option cards |
| reply number `1.` (now a button) | that option's sentence card, tagged `REPLY OPTION — not chosen yet` |
| `←` `→`, `Shift+←/→`, `Enter` | move focus, extend range, open card (`Esc` stays the game's) |
| `Save` button / `Ctrl+S` | saves; `S` is never Save (supersedes `learning-process.md`) |

Rejected: **speaker title click** (far from the text, ambiguous in multi-sentence entries); **a "Whole line" chip** (eats the 150 px line area); **double-click** (timing window on every tap); **digits for replies** (the game reads 1–9 while the panel is open — a mis-key would commit to a reply).

Scope bar sits between title and line area; the close hint moves to the status line. With a card open, `YOUR REPLIES` collapses to one row, giving the card ~600 px instead of 246 px.

**State machine** (the MVI store owns it):

```
Idle ──drag starts──▶ RangeSelected ──release──▶ Loading ──answer──▶ Card-English
 │                        └─release on anchor───▶ Idle                 │ cache hit skips Loading
 ├─click word──▶ Word card                                              ├─What to notice─▶ Card-Full
 ├─pill / S / P / R──▶ Loading                                          ├─Translate──▶ Translated
 └─Save──▶ Saved ──close / new line──▶ Idle                             └─error──▶ Error ─Retry▶ Loading
Any card ──capture.Current changes──▶ Stale: card stays, banner "from an earlier line", Save still allowed
```

Late answers are dropped by request id; answers survive reopening on the same line. Reply-option cards use the destination entry key, like word cards.

## 4. What "paragraph" means here

No paragraph object exists: an entry can hold several sentences; capture delivers one entry at a time. Define it by the player's decision:

1. `DialogueCapture` keeps a rolling log of the last 8 entries: speaker, text, `Key`, time, and whether reply options showed when the next arrived.
2. **Beat** = entries since reply options were last on screen, same conversation. **Paragraph** = the beat ending at `Current`: current line + ≤ 4 earlier entries, max 5 entries or 120 words (trim from the top, never drop `Current`).
3. One-entry beat = that entry; under 25 words Paragraph is disabled and Sentence is the card.
4. New conversation, reply chosen, or 60 s idle resets the log; a spoken "You" line starts a new beat.
5. Paragraph id = hash of member entry keys (`29:575-580`); it enters the cache key, text never does.

## 5. LLM contract

Language-agnostic by design: target language and level are inserted by name, source is the game language. Temperature 0.2, JSON only; parse with the tolerant brace scan of `LlmExplanation.FromModelContent`, then validate and clamp.

**Sentence** (`max_tokens ≈ 420`):

```json
{"gist":"1-2 simple sentences at learner level",
 "chunks":[{"text":"verbatim words","plain":"what this part means, simple English"}],
 "key":[{"text":"verbatim words","plain":"meaning here, simple English"}],
 "punct":"optional punctuation cue",
 "tone":"register/tone/subtext, one line",
 "grammar":"one point, plain terms; may be empty at A2-B1",
 "notice":"one-line takeaway",
 "translation":"natural {target} translation of this sentence"}
```

Validate: `text` must be a substring of the sentence (after normalising whitespace and punctuation), else drop; 2–4 chunks, ≤ 3 key items; keys must already be in the sentence — never new vocabulary; no proper names. User message: target language, level, speaker, sentence, plus the preceding sentence of the same entry as `Context (do not explain)`. Never future entries or outcomes.

*Built so far (prompt v4, `StudyPrompts.Version = "4"`):* `gist`, `chunks: [{text, plain}]`, `grammar`, `notice`, `tone`, `translation`, with the preceding-sentence context and the reply-option note; chunk validation matches whole words after whitespace normalisation (case-insensitive) and keeps the sentence's own casing and punctuation. **Not built yet:** `key[]`, `punct`, the `Regenerate` overwrite, and the paragraph / replies-group prompts.

**Paragraph** (`max_tokens ≈ 520`): `gist`, `situation`, `chunks[]`, `candidate_sentences: [{"index": 2, "why": "…"}]` (1-based, validated), `notice`, `translation: ["…", "…"]` per sentence (joined unaligned on mismatch).

**Replies group** (`max_tokens ≈ 320`): `options: [{"index": 1, "plain": "…", "tone": "…"}]`, `difference`, `notice`; no recommendation, no outcomes. **Phrase:** existing word prompt.

**Cache.** Extend `ExplanationCache.BuildKey` with scope and prompt version: `sha256(targetLanguage, model, learnerLevel, promptVersion, scope, entryKey|paragraphId, sentenceIndex|wordSpan, normalizedText)`. Word entries keep today's key. One file per card; `Regenerate` overwrites. No prefetch: a sentence card never triggers a paragraph or word call. 400–700 tokens per sentence card, 500–900 per paragraph — under a cent on a mini-class model, free on Ollama.

## 6. When not to show a sentence card; level adaptation

`SentenceEligible(text, speaker)` in Core, token-based, tested:

| Rule | Effect |
|---|---|
| < 4 word tokens or < 3 content words ("Yes?", "Huh.", "One moment.") | pill hidden, `S` inert, status "Too short — tap a word" |
| interjection, onomatopoeia, stage direction (`*burp*`) | hidden |
| skill-voice speaker (local skills list), < 10 words | hidden; `Shift+S` forces |
| target language = source language | translation hidden everywhere |
| sentence cached | pill reads `Sentence · cached`; opens instantly (not built yet: a cached sentence card still opens at the attempt step and `Show meaning` reveals it without a call) |

Level (`Study.LearnerLevel`, honoured in prompt **and** key):

| | A2–B1 (default) | B2+ |
|---|---|---|
| Gist | top-~2,000 words, ≤ 15 words per sentence | may keep idiom and nuance |
| Chunks | 2–4, glossed in A2 English | hard clause only, 1–2 |
| Grammar | one point, no metalanguage ("the main verb is at the end") | may name structures (inversion, ellipsis, participle clause) |
| Key words | everyday, reusable first, ≤ 3 | collocations, register, connotation |
| Translation | offered plainly after the gist | secondary: "Translate (optional)" |

## 7. Learning loop

- **Save a sentence = one Anki note** (`Disco Study Sentence`). Front: sentence with one key item clozed, speaker, entry key. Back: gist, breakdown, translation field, what to notice. Never the whole card as front: whole-sentence recall is too hard (minimum-information principle). One card per sentence, one cloze; default = first `key[]` item, player can switch.
- **Key words:** after reveal, `key[]` items are underlined with a one-tap save chip (normal word row, sentence as context). `known` items are dimmed; the LLM never sees the known list.
- **Cloze preview:** `Make cloze` shows `[...]`; base form and gloss on the back. Item not found verbatim → pick another word.
- **Caps:** soft 4 sentence notes per session (hard 6), separate from the 8-word cap. Paragraph cards are never saved.
- **Metrics (local, `words.db`):** sentence cards opened per 100 lines; reveal depth; translation share; paragraph cards opened; paragraph → sentence drill-downs; sentence notes saved and kept; fresh calls. After 3 translations in a row, one line of advice; never a block. No streaks.

## 8. Implementation plan

Another agent is moving the panel to an MVI store (`StudyState` / `StudyStore` in Core, in progress). Behaviour and state, mapped to current seams; names indicative.

| Priority | Work | Where / builds on |
|---|---|---|
| **P0** | `SentenceSplitter` + `TextSpan`: splits on `.!?…` runs (+ closing quotes) before a new sentence; no split after Mr./Dr./etc./initials; newline is a boundary; tests | Core, `DialogueTokenizer` |
| **P0** | Sentence card: prompt, parser, cache key v2; `Sentence` pill + `S`; drag-range phrase selection in `UpdateHoverAndClick`; reveal stack gist → notice → translation; `LearnerLevel` in prompt and key; translation hidden when target = English | `StudyPrompts`, sentence-card type beside `LlmExplanation`, `OpenAiCompatibleClient`, `ExplanationCache`, store + view |
| **P0** | Layout: scope bar under title; card region replaces WordNet + LLM text; replies collapse while a card is open; rich text escaped | panel view |
| **P0** | Eligibility (§6), request-id and stale handling, error state, no prefetch | Core, store |
| **P1** | Paragraph: capture ring buffer, beat assembler, `paragraphId`; pill/`P`; prompt, parser, drill-down, per-sentence translation | `DialogueCapture`, Core, view |
| **P1** | Replies group: pill/`R`; reply number `1.` becomes a scope button | view, `CapturedOption.AsLine()` |
| **P1** | Save: sentence note, cloze preview, key-word chips, underline after reveal, caps, metrics — ships with roadmap item 5 | Core store, Anki exporter, `tools/` |
| **P2** | Keyboard range, focus ring, gamepad on the same focus state; dim `known` keys; "opened from Anki" link | view input |

For the MVI refactor: state gains `Scope`, `Selection(scope, lineKey, sentenceIndex, wordSpan)`, `CardState(Idle | Loading | English | Full | Translated | Error)`, card data, `IsStale`; the view sends intents (`SelectScope`, `BeginDrag`, `UpdateDrag`, `EndDrag`, `Reveal(depth)`, `Translate`, `Save`, `Regenerate`). LLM calls live in a Core service keyed by the cache key.

## 9. Failure modes and guardrails

| Failure | Signal | Guardrail |
|---|---|---|
| Cost creep | card on every line | one call per scope per line; no prefetch; cache; one nudge after 12 sentence/paragraph cards a session |
| Latency, hangs | skeleton > 6 s | skeleton at once; stale answers dropped; timeout already in `LlmSettings`; error keeps the sentence, offers Retry |
| Translation crutch | 3 in a row, or share > 50% over 2 weeks | translation last and counted; advice, never a block |
| Bad or invented output | key/chunk not verbatim, wrong grammar | substring validation drops invented items; one grammar note; prompt version in cache key; `Regenerate`; status says "LLM answer" |
| Spoilers | future lines in prompt | only the selected text plus the preceding sentence of the same entry; paragraph = entries already shown; replies prompt forbids consequences |
| Wrong scope | mis-split sentence, stale paragraph | card quotes the exact text + `Change selection`; drag fallback; stale banner |
| Overflow | long cards | replies collapse; caps; paragraph ≤ 5 entries / 120 words |
| Hotkeys | `S`/`P`/`R` reach the game | active only while panel open, configurable, no digits; every action has a button |
| Rich text | `<` breaks layout | escape game and model text before `<b>`/`<i>` tags |

## 10. Top five recommendations

1. **Sentence as a second scope of the same card (`Sentence` pill + `S`, drag for phrases); word tap untouched.** One mental model, mouse-only.
2. **One cached call per sentence; attempt → gist + breakdown → notice → translation last, counted.** Deeper English help is free; the crutch stays deliberate.
3. **Paragraph = the beat since the last player choice; hard sentences drill down.** Matches how the game hands text over.
4. **Suppress tiny lines and short skill-voice one-liners; level drives prompt and cache key.** Keeps the card for sentences that block an A2–B1 reader.
5. **Save a sentence as one Anki note with one cloze from `key[]`; never save paragraphs.** Closes the loop with the user's Anki habit.

## Sources

- Rassaei & Folse (2024), *System* 122 — word- vs sentence-level glosses; sentence-level best for vocabulary learning.
- Park & Elleman (2026), *Review of Educational Research* — syntactic-skill instruction improves comprehension.
- Palincsar & Brown (1984) — reciprocal teaching.
- van den Broek et al. (2022); Richland et al. (2009); Hulstijn (1992); Prince (1996) — see `learning-process.md`.
- Tools: LingQ sentence mode; Language Reactor; Migaku; Yomitan; Kindle highlight-to-translate; Google Lens and Apple Translate; Anki cloze / minimum-information principle (Wozniak); Refold sentence-mining guide.

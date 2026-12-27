# UX design set — synthesis

Four parallel research/design passes were done in December 2026:

| File | Covers |
|---|---|
| [`learning-process.md`](learning-process.md) | How a study session should work: reveal ladder, what/when to save, caps, recap, Anki, metrics, guardrails |
| [`ui-design.md`](ui-design.md) | Panel layout, interaction, visual spec, accessibility, implementation plan |
| [`sentence-paragraph-lookup.md`](sentence-paragraph-lookup.md) | Sentence, phrase and paragraph lookup: what the card shows, selection, "paragraph" definition, prompts, suppression rules |
| [`../mvi.md`](../mvi.md) | The MVI store the plugin's study logic now runs on (Store / State / Intent / Action / Reducer / Side effect / Label) |
| [`chat-history-panel.md`](chat-history-panel.md) | Chat-style transcript with scrollback and history, card survival on new lines, HUD button entry point |

Each document wins on its own subject. Where they overlap, this page records the
resolved choice.

## Resolved overlap

### Controls (sentence-paragraph doc wins on key bindings)

| Input | Action |
|---|---|
| Click a word (< 8 px move) | Word lookup (unchanged) |
| Drag chip A → chip B | Select a phrase; ≥ 7 words or a finite clause → sentence |
| `S` | Sentence card (cycles sentences in a multi-sentence line) |
| `P` | Paragraph card (the beat since the last reply; needs ≥ 2 entries) |
| `R` | Replies-group card (`R` again cycles single reply-option cards) |
| `T` | Reveal translation (target-language line / whole-line translation) |
| `←` `→` (in panel) | Move word focus; `Enter` opens the card |
| `Ctrl/Cmd+S` | Save word / sentence (never plain `S`) |
| `H` or `Backspace` | Close the panel |
| `Esc`, `1–9`, `Q`, `O`, `L` | Never intercepted — they belong to the game |

### Card content (staged, attempt-first)

- **Word card:** WordNet gloss (free, no LLM) → one LLM call gives "In this line" (target
  language) and "Whole line" (plain English) → whole-line translation folded behind `T`.
  LLM fires from the rephrase step, not on tap; cache keyed by language, model, level, line, word.
- **Sentence card:** attempt prompt → gist in simple English → clause-by-clause breakdown →
  tone + one grammar point + "what to notice" → translation last and counted. One cached LLM call.
- **Phrase card:** same prompt as the word card ("word or phrase"), phrase-span cache key.
- **Paragraph card:** main idea, who wants what, useful chunks, hard sentences; sentences stay
  tappable. Paragraph = the beat ending at the current line: current + ≤ 4 earlier entries
  since reply options were last on screen, ≤ 5 entries / ≤ 120 words.
- **Replies-group card:** what each reply commits you to and how options differ; never recommends.
- Suppress sentence cards for lines under 4 words, interjections, and short skill-voice one-liners.
- `LearnerLevel` drives the rephrase prompt (today `StudyPrompts.System` hard-codes B1) and the
  cache key.

### Layout (ui-design doc wins)

- Two-step **split study dock**: `H` opens the 560 px context pane top-right (header, speaker,
  scope bar, tappable line, numbered replies, key hints); choosing a word (or a scope) opens the
  600 px card pane to its left. No scrim, no full-screen blocker over the world; measured heights,
  overflow scrolls.
- Keep the panel's current look as the fallback if the split dock is too big a change for the
  first commit; the interaction/state rules above do not depend on the layout.

## Consolidated roadmap

### P0 — comprehension experience (next implementation round)

1. **Split dock layout** with measured panes, card states (offline / loading / answer / cached /
   error), keyboard focus and clean lifecycle (replaces fixed 880×1010 boxes).
2. **Staged word card** + `T` for translation; use `LearnerLevel` in `StudyPrompts.System`;
   cache key v2 (level included).
3. **Scope bar + selections**: `Sentence` / `Paragraph` / `Replies` pills, `S` / `P` / `R`,
   drag range for phrases; sentence splitter in Core (game-free, unit-tested); sentence and
   phrase cards on the MVI store; suppression rules.

### P1 — study loop

4. **Save** (`Ctrl/Cmd+S`): local `words.db` (word, lemma, line, speaker, entry key, gloss, LLM
   fields, status `seen / learning / known / ignored`), session cap 8 (tray to 12), Anki
   sentence-cloze export, one-cloze from key words.
5. **Paragraph card** and **Replies-group card** (needs `DialogueCapture` rolling log of last 8
   entries and beat detection).
6. **2-minute recap**: Keep / Drop / Knew-it triage + 3-sentence retelling + private stats
   (no-help rate, lookups, translation reliance, words kept). No streaks, points or badges.
7. Settings pane, copy card text, text scale, overflow scrolling.

### P2 — reach

8. Easy English generator (`Q` toggle), built-in SRS when Anki is absent, audio/TTS, controller /
   Steam Deck focus map, CJK / RTL fonts (TextMeshPro OS font fallback).

## Implementation status (chat transcript P0)

Done (commits after `87acecc`): rolling transcript with dedupe/cap/reset; chat-style panel in the
left dock with current line highlight, speaker eyebrows + time, orange `YOU` replies, pinned
reply options with count; tappable history words; card survives new lines and shows
`FROM AN EARLIER LINE`; follow paused on scroll-up / card hold, `↓ n new lines` pill, `End` and
pill resume; wheel + Up/Down/PgUp/PgDn/Home/End scrolling; Backspace closes the card then hides;
hidden panel keeps history. Later: object pooling, draggable scrollbar, hover-hold, `LATEST`
tag, top-left HUD tile per the doc, sentence/phrase/replies cards from history (P1).

## Open choices for the user

- Start P0 with the **split dock layout first** or with **sentence/phrase cards on the current
  layout first**?
- Key bindings above accepted as-is (`S` = Sentence, `Ctrl/Cmd+S` = Save, `T` = translation)?
- Save target: Anki `.apkg` / CSV export first, or AnkiConnect?

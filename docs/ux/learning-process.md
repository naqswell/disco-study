# Disco Study — learning process design

Status: proposal, Dec 2026; the word ladder (gated rungs 1–4, attempt line, name skip, level guide, counted translations with advice) and the sentence card (eligibility, reply-first sentence cards, `{text, plain}` chunks, gated gist → notice → translation) are implemented as described in `docs/architecture.md`; the Easy English pack is not built yet. **Product direction (2026-12-28): the mod does not manage learning** — no session caps, recap tray, triage/recap screen or learning statuses; the user looks things up and adds cards to Anki, and decides how to study them outside the game. The cap/recap sections below are kept as background, not as planned work. Sources at the end.

## Summary (read this first)

- **The game is the lesson.** The panel should cost little reading flow and turn a few picked words into review.
- **One word per line, eight per session.** Look up only what blocks the gist; 8 saved words per session (hard 12) keeps review near 5 min/day.
- **Never auto-reveal.** First click = free WordNet gloss in English; then, on request only: rephrase → meaning in your language → whole-line translation. The LLM is called only from the rephrase step on, cached per word.
- **Tapping is not saving.** Tap = explore (`seen`); Save = explicit → `learning` + Anki. `known` and `ignored` are explicit; a saved word read past 3 times gets a one-tap "mark known?" prompt.
- **Every session ends with a 2-minute recap:** triage today's words (Keep / Drop / Knew it) and retell the scene in 3 English sentences.
- **Anki first** (the first user already uses it): sentence-cloze cards, 8 new/day, FSRS 0.90; built-in SRS much later.
- **No streaks, points or badges.** Private local stats only: lines read without your language, words mined and kept, translation reliance.
- **For the A2–B1 player:** Easy English (`Q`) is the on-ramp; the goal is the gist, not every word; the rephrase level must come from `Study.LearnerLevel` (`StudyPrompts` currently hard-codes B1).

---

## 1. Core loop for one dialogue

### 1.1 Before you read

1. Read the line once at normal speed, then the reply options; decide what each option would do.
2. Don't open the panel yet — the game waits for your reply, and there is no reason to pre-translate.
3. Let the voiced line finish: text + voice is reading-while-listening, which held up best on delayed word tests (Webb et al., 2023).
4. Wall of unknowns (3+ in a short line)? Press `Q` for Easy English, read, press `Q` again, reread the original — a walking stick, not a wheelchair.

### 1.2 While reading: when to open the panel

| Open (`H`) when… | Don't open for… |
|---|---|
| You finished the line and cannot state its gist. | A word whose absence doesn't change the gist. |
| A word in a **reply option** changes what you'd commit to. | Names, places, invented words (Revachol, Moralintern, the Pale). |
| You have a guess and want it checked. | "It looks rare" — rarity is not a reason. |

Budget: ≤ 1 word per line, ≤ 3 lookups per dialogue turn. At 3 lookups in one reply prompt, stop mining and ask for the whole-line rephrase.

### 1.3 When you tap a word: the hint ladder

Tapping opens the card at **rung 1 only**. Each further rung is one deliberate click; LLM-backed rungs are never fetched before the player asks.

| Rung | Shows | Source | Cost | Leaves English? |
|---|---|---|---|---|
| 1 (on tap) | Lemma, part of speech, up to 2 WordNet senses | `WordNetDictionary` | free, instant | no |
| 2 (click) | Whole line rephrased in simple English | LLM `rephrase` — first LLM call happens here | +latency | no |
| 3 (click) | What the word means in this line, in your language | LLM `word_meaning` | cached | **yes** |
| 4 (click) | Whole line translated | LLM `translation` | cached | **yes** |

Rung-1 copy: *"What does it mean here? Say your guess, then press [Show me more →]."* The guess may be silent: guessing before feedback improves retention (Richland et al., 2009), but only if feedback follows (van den Broek et al., 2022), so finishing the ladder must stay cheap. Inferred meanings stick slightly better than given ones when verified (Hulstijn, 1992), and translation serves weaker learners well (Prince, 1996) — so it stays on the card, two deliberate steps away. The card also carries `Save` and `Ignore`; reveal depth is recorded per lookup.

### 1.4 What gets saved, and when

- **Tapping never saves.** Only `Save` (on-card button; `Ctrl/Cmd+S` shortcut — plain `S` stays the sentence card) writes a row.
- Save works at any rung. The row keeps: line, speaker, line key (`conversationId:entryId`), word, lemma, WordNet gloss shown, LLM fields already fetched, target language, reveal depth, time, status `learning`. (Current build: `words.json`, statuses `learning` / `tray`; the row is filled with the AI answers when the reply arrives if saved while loading.)
- **Cap:** soft 8 per session; extra saves go to a **recap tray**, not the deck; hard 12. Tray words enter the deck only if kept at recap.
- After `Save` the panel auto-closes (default on; tray / duplicate / limit outcomes keep it open with a note).
- Cards saved at rung 1 export with the WordNet gloss as the answer; if rungs 2–4 were revealed, rephrase and target-language meaning are included.

### 1.5 End of session: recap and output (2–3 min)

A **session** is a block of play; a 20-minute gap starts a new one. The recap is offered, never forced: a quiet `Recap (6)` button in the panel header after 30 minutes or a conversation ending, always reachable from the panel.

1. **Triage** today's words (and saved words 3+ days old with zero reviews): `Keep` / `Drop` / `I knew it`, ~3 s each; default Keep.
2. **Output — 3-sentence retelling:** *"Tell what just happened in 3 sentences: what they wanted, what you answered, what happens next. Use at least 2 of today's words."* Out loud or typed; never graded; typed text stays local.
3. **Stats strip** (private): minutes, words saved, lines read without your language, rung 3–4 count.

This adds the two strands reading alone lacks — output and fluency (Nation, 2007) — and the retelling is itself retrieval.

### 1.6 Review loop

- **Anki first.** `DiscoStudy Sentence Cloze`: Front = original line with the target word clozed, plus speaker; Back = meaning in your language (or WordNet gloss), rephrase, translation (collapsed). Recognition only at first; a word-only production card after 2 passed reviews. CSV and `.apkg` on demand, AnkiConnect optional. Game audio in cards: later.
- **Volume:** 8 new cards on play days, and only as many as were mined and kept. FSRS at 0.90 (Anki default); expect 5–8 min/day at steady state. Leech (3 lapses) → suspend, show in next recap.
- **When:** review on non-play days; on play days, play first, review later. Never require review before playing.
- **Built-in SRS: later**, only when no Anki is detected.

### 1.7 What other tools do (and what we copy)

| Tool | Mechanism | We take |
|---|---|---|
| Migaku | unknown / learning / known / ignored / tracked word statuses; companion SRS | Status model |
| Language Reactor | Subtitles hidden until hover; auto-pause; save; export | Reveal on request |
| Yomitan | Hover pop-up; one-keystroke Anki card from the sentence | One-action mining in context |
| jpdb | Media decks scored by exact vocabulary; built-in SRS | Per-conversation difficulty |
| LingQ | Blue → yellow LingQ → known; a page turn assumes the rest are known | Three states — never auto-mark known |
| Anki | FSRS 0.90; cloze; minimum information | Review format and defaults |
| Lookupper | OCR pop-up over any game; word + sentence + screenshot saved; Anki export | In-game pop-up, not a second app |
| Steam guide (2024) | Translation clicked after the definition; "don't try to understand every sentence"; "don't overuse the translator" | The ladder, guilt-free pacing |

## 2. States and flow protection

### 2.1 Word states

| State | Meaning | Entered by | In deck? |
|---|---|---|---|
| `unseen` | Default; nothing stored | — | no |
| `seen` | Tapped this session; never exported | Auto on tap; expires at session end | no card |
| `learning` | Saved; has a card; counted in review | `Save`, or recap tray → Keep | yes |
| `known` | You know it; kept in a local known-list for coverage estimates | `I know it`, or the 3-encounter prompt | retired |
| `ignored` | Name, invented word, or not worth learning | `Ignore`, name stop-list, WordNet miss on a capitalised token | never created |

**Read past 3 times:** `DialogueTokenizer` + `WordForms.Normalize` match new lines against the `learning` list; a learning word that appears and is not tapped increments its counter. At 3, the recap asks once: *"You read past 'squalor' 3 times — mark as known?"* The only progress signal besides review, and it feeds the difficulty estimate later.

### 2.2 Flow protection rules

1. The panel opens only on `H`; nothing auto-opens during dialogue (`H` / `Backspace` close, as today).
2. **Rule of one-two:** one word per line, two if the line is long; a third lookup in one reply prompt switches the card to "rephrase the whole line".
3. **Translation is counted.** After three rung-4 reveals in a row, the card shows one line of advice ("Try guessing from the rephrase next time") — advice, never a block.
4. **Skip names and invented words.** Capitalised token, no WordNet sense, no LLM rung asked → *"Name or made-up word — skip"*; `Ignore` is one click. A short local stop-list covers recurring names.
5. No toasts, sounds, badges or counters outside the panel. One reminder a day at most (game start, dismissible, switchable off).
6. Never interrupt a voiced line or cutscene; the panel is for decision points.
7. Input caveat: the game still sees keys read via `Input.GetKeyDown`. Prefer on-card buttons; new hotkeys must not collide with dialogue bindings.

## 3. Session structure and metrics

| Goal (defaults, editable) | Value |
|---|---|
| Play with the panel available | whatever you'd play anyway; 30 min counts as a full session |
| Words mined and kept | 8 per session (cap 12) |
| Lines read without your language | no target; reported, not enforced |
| Review | ~5–8 min/day, due cards first |

| Metric | Definition | Source |
|---|---|---|
| No-help rate | Share of lines the player left without opening the panel, or using only rungs 1–2 | `DialogueCapture` line events + panel events |
| Lookup rate | Words tapped per 100 words of dialogue | same |
| Translation reliance | Share of lookups reaching rung 3 or 4 | panel events |
| Words mined / kept | Saved this week; still `learning` after 14 days | `words.json` |
| Encounters passed | Times a learning word appeared in a line and was not tapped | tokenizer × learning list |
| Review retention | Correct on first review | AnkiConnect or built-in SRS |

Counters live in local `words.json` beside the explanation cache: no network, no account; viewable, exportable, deletable. The no-help rate is a proxy (skipped lines count as no-help), so show it as a trend, never a score. Progress appears only in the recap strip and one optional weekly card ("This week: 4 sessions, 27 words mined, 19 still learning, 61% of lines read without your language"). No streak to break, no midnight reset, no red dots.

## 4. Feature priorities for this codebase

Names below are indicative. Core work already in progress (`StudyState`, `StudyCard`, `LlmCard`, the MVI `Store`) is the natural home for reveal state; don't add a parallel model.

| Increment | Feature | Builds on what exists | Modules |
|---|---|---|---|
| **0. Patch** | Progressive reveal: tap shows rung 1; LLM call fires on rung 2; rungs 2–4 gated; rephrase level from `LearnerLevel` | `OnWordClicked` fires the LLM at once and `ShowExplanation` prints all three fields together; cache key and JSON stay unchanged — gating is presentation-only; `StudyPrompts.User` already passes `learnerLevel` | `StudyPanelBehaviour`, `StudyPrompts` |
| **1. MVP** | Explicit `Save` + local word list + Anki export | Line snapshot from `DialogueCapture.CapturedLine` (`Key`, `Speaker`, `Text`, `ConversationId`, `EntryId`); the cache directory (the "WordCache" slot) sits beside new `words.json`; Anki helper in `tools/anki/` | new Core `WordStore`, `AnkiExporter`; `StudyPanelBehaviour`; `Plugin` |
| **2. MVP** | Session cap, recap tray, 2-minute recap (triage, retelling, stats) | `DialogueTokenizer` for encounter matching; session timer in Core | new Core `SessionTracker`, `StudyStats`; `StudyPanelBehaviour` |
| **3. Next** | Study your own reply first; ignore names | `DialogueCapture.Options` + `BuildReplies` already render reply options as tappable lines; add a `Replies first` toggle (replies expanded, NPC line collapsed) and an `Ignore` action with a stop-list | `StudyPanelBehaviour`, `DialogueCapture`, new Core `LexiconFilter` |
| **4. Next** | Gentle review touchpoints + metrics | optional AnkiConnect due count; one game-start note ("12 cards due — 5 min, or not today"); weekly `StudyStats` card | `Plugin`, Core |
| **5. Then** | Easy English pack + "this scene is heavy" hint | roadmap item 6, `Q` substitute language; if >30% of the last 20 lines opened the panel or >50% of lookups reached rung 3–4, the header suggests Easy English (never auto-switches) | `tools/`, `StudyPanelBehaviour`, Core |
| **Later** | Built-in SRS (no Anki), card audio, per-conversation difficulty, frequency filter, retelling feedback | needs the known-list first | — |

Increments 0–2 close the loop (lookup → save → review) with small changes to existing code; the rest amplifies a loop that must work first.

## 5. Failure modes and guardrails

| Failure mode | Signal | Guardrail |
|---|---|---|
| Translation over-reliance | Translation reliance > 50% for 2 weeks | Ladder; rung 4 counted; after rung 4 the card may ask for a one-line English paraphrase; private weekly stat |
| Deck bloat | > 10 new cards/day; many never reviewed | 8-per-session cap, recap tray, Drop triage, 3-day zero-review prompt, leech suspend at 3 lapses |
| LLM cost and latency | Calls on every tap; "Asking the LLM…" stalls | No call until rung 2; cache keyed by language + model + line + word; instant offline rung 1; Ollama supported; `Regenerate` button |
| LLM being wrong | Confident, off-context answer cached forever | WordNet is the anchor; prompt asks for the sense in this line only; regenerate overwrites the entry; model is in the cache key |
| Spoilers | Whole-game text sent to a provider; future lines in prompts | Requests carry only the current line and tapped word — never future lines or reply outcomes; Easy English packs are generated locally and never committed |
| Level mismatch (C1–C2 game, A2–B1 player) | Lookups in most lines; quitting from fatigue | Easy English for dense scenes; rung 2 before rung 3; goal = gist; mine work-useful words first, let literary rarities go; one scene can be a whole session |
| Gamification backfire | Playing to keep a number alive, not to read | No streaks, points or leaderboards; descriptive local stats only (Deci et al., 1999; Mogavi et al., 2022) |

## 6. Five recommendations, ranked

1. **Gate the card: free WordNet on tap, LLM on request, translation as rung 4.** Attempt-then-feedback works, instant answers don't, and deferring the call cuts cost and latency.
2. **Make Save an explicit one-action act, capped at 8 per session, into a local store with Anki sentence-cloze export.** Incidental reading alone yields only ~9–18% word gains; review is where mined words stick.
3. **End every session with a 2-minute recap: triage + 3-sentence retelling.** Adds output and retrieval to an input-only tool and keeps the deck honest.
4. **Use five word states, with a "read past 3 times → mark known?" prompt and Ignore for names.** Keeps known/learning honest and shows progress without a score.
5. **No streaks or points; private stats and at most one gentle reminder a day.** Rewards and streaks backfire on intrinsic motivation, and here the game is already the reward.

## Sources

- Webb, Uchihara & Yanagisawa (2023), *Language Teaching* 56(2): 24 studies, 2,771 learners — 9–18% of target words learned incidentally, 6–17% delayed; reading-while-listening held up best on delay (17%). Uchihara, Webb & Yanagisawa (2019): repetition meta-analysis (r = .34).
- Coverage: Laufer (1989); Hu & Nation (2000); Nation (2006) — 95% known words is the floor for unassisted reading, 98% comfortable.
- Hulstijn (1992): verified inferences stick slightly better than given meanings. Prince (1996): translation beats context for weaker learners.
- van den Broek et al. (2022), *Cognitive Science*: retrieval attempts during reading help only when feedback follows. Richland, Kornell & Kao (2009): pretesting effect.
- Kim & Webb (2022), *Language Learning*: spacing meta-analysis, 48 experiments, medium-to-large effect, longer gaps better.
- Nation (2007), *The Four Strands*. Wilson et al. (2019), *Nature Communications*: the 85% rule. Iqbal & Horvitz (2007), CHI: interruption resumption cost.
- Deci, Koestner & Ryan (1999): 128 studies, tangible rewards undermine intrinsic motivation. Mogavi et al. (2022), ACM L@S: "When Gamification Spoils Your Learning" (Duolingo).
- Anki manual / FSRS: desired retention 0.90 default, workload rises steeply above 90–97%; 20 new cards/day default. Wozniak, "Twenty rules of formulating knowledge".
- Tools: Migaku (tooltivity.com, adeimmersed.com); Language Reactor (languagereactor.com/help/player); Yomitan (yomitan.wiki); jpdb (jpdb.io); LingQ FAQ/forum; Lookupper (lookupper.com, Microsoft Store); Steam guide *Disco Elysium: Language Learning Guide* (2024, steamcommunity.com id 3285508259).

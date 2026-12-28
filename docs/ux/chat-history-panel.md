# Chat-history study panel (the transcript)

Status: proposal, Dec 2026. Companion to [`learning-process.md`](learning-process.md),
[`ui-design.md`](ui-design.md), [`sentence-paragraph-lookup.md`](sentence-paragraph-lookup.md).
**This doc wins on the transcript / history specifics and the HUD entry point**; §0 records what it
changes.

## 0. How it fits the other docs

| Doc / code | This doc |
|---|---|
| `ui-design.md` | Keeps its tokens, type scale, 560 + 600 split dock and never-bind list. **Supersedes** "current line only, no scroll, history is P2": the context pane becomes a scrolling chat transcript at **P0**, mirrored (transcript left, card right) so the game's log stays clear. Docked mode stays visible from startup; the HUD tile (§4) replaces the one-time hotkey hint. |
| `sentence-paragraph-lookup.md` | The beat ("paragraph") is read from the transcript's `You` lines and pending options; the 8-entry ring buffer is dropped. `S / P / R / T / Ctrl+S` act on the focused entry in history. |
| `README.md` controls | `H` hides/shows the panel. `Backspace` closes the card first, then hides the panel. `↑/↓` scroll the transcript. |
| Current code | A new line **no longer clears the open card or bumps `LookupId`** (`StudyReducer.CaptureChanged`): the card belongs to its entry. |

## 1. Transcript model

Append-only, oldest first, newest at the bottom — a chat.

| Entry kind | Source | Shown as | Identity / cache key |
|---|---|---|---|
| **NPC line** | either hook, any speaker but the player | speaker eyebrow + tappable word chips | `conversation:entry` |
| **Skill voice** | same hooks (Logic, Empathy, Authority…) | same as NPC line; the name is the marker | `conversation:entry` |
| **`You`** | a spoken player line from a hook (speaker "You") or the chosen reply | orange marker + tappable word chips | the option's destination entry, `conversation:entry` |
| **Reply group** | `pcResponses` while the choice is on screen | not in the scroll list: the pinned `YOUR REPLIES` block | each option is a `You` line keyed by its destination entry |

**Chosen and unchosen replies.** A chosen reply arrives under its option's key (the destination
entry), replacing the pinned replies block with one `You` entry in the last slot; any other spoken
line drops the pending group. Unchosen options are never stored.

**Dedupe of the two hooks.** Both hooks call `DialogueCapture.Set`, so a line can arrive twice and
`DelayedAdd` can be late:

1. blank text → ignore (root entries);
2. same key as the last entry, same text → duplicate, ignore;
3. same key as the last entry, different text → update that entry in place;
4. same key among the last 2 entries → duplicate, ignore;
5. same key further back → a real re-occurrence (loops, re-asking): append a new entry.

List identity is a monotonic `Seq`; cache key stays `Line.Key` (`conversation:entry`), so a line
heard twice shares cache entries. The key goes to logs and cache, never to the screen.

**Beat markers.** A beat is the run of entries since replies were last on screen; the `You` line is
its boundary (1 px `#2A333D` rule above it). Each entry stores `BeatId`, so `P` opens any
historical beat.

**Cap and resets.** **60 entries per conversation** (`Study.HistorySize`, 40–80). Over the cap,
drop the oldest only while following; while browsing, allow +20 and prune back to the cap when the
reader returns to the bottom (anchored to the visible `Seq`). Reset on a new `ConversationId`,
scene teardown (`_root == null`) and new game; `H`, closing the card and a new beat do not reset.
Earlier conversations are not kept in P0/P1 (e-reader lookup logs keep 50 entries, CrossInk; VN
backlogs keep displayed lines only, VNDev Wiki).

## 2. Layout and visual style

Same tokens and sizes as `ui-design.md` §4. Transcript pane 560 px at x 24–584, top 24, max height
944; an open card takes the 600 px slot at x 600–1200 (gap 16, 3 px gold left edge), leaving 720 px
of world including the game's log. Until the split dock ships, the transcript replaces line area +
replies in today's 880×1010 panel.

```text
  TRANSCRIPT 560 × auto (max 944)              CARD 600 × auto (max 944)  — after choosing a word
  x 24–584, top 24                             x 600–1200, top 24
┌───────────────────────────────────────┐  ┌──────────────────────────────────────────┐
│ ▣ DISCO STUDY          H hide · chat  │  │ WORD   from an earlier line          ×  │
│ ───────────────────────────────────── │  │ inordinate                               │
│▎LOGIC                         19:41    │  │ base form: inordinate                    │
│ Consider the possibility that you are…│  │ WORDNET               dictionary         │
│▎YOU                           19:41    │  │ 1. (adj) exceeding reasonable limits…    │
│ "I have. Yes."                        │  │ ──────────────────────────────────────── │
│ ───────────────────────────────────── │  │ IN SIMPLE ENGLISH                        │
│▎KIM KITSURAGI                 19:42    │  │ An extremely large amount of time …      │
│ An [inordinate] amount of time passes.│  │ IN RUSSIAN                  T  show      │
│ It is utterly void of struggle.       │  │ S Save                       ⌘C Copy     │
│▎KIM KITSURAGI             ← grouped   │  │                                          │
│ No ex-wives are contained within it.  │  │                                          │
│▎LOGIC                      LATEST     │  │                                          │
│ Consider the possibility that you are │  │                                          │
│ ……                                    │  │                                          │
│ YOUR REPLIES · 3                      │  │                                          │
│  1. "What interviews?"                │  │                                          │
│  2. "I have. Yes."                    │  │                                          │
│  3. "I haven't."                      │  │                                          │
│ ↑↓ scroll · PgUp PgDn · S sentence ·… │  │                                          │
└───────────────────────────────────────┘  └──────────────────────────────────────────┘
     viewport scrolls; replies pinned           opens beside the transcript, never on it
```

`▣` is the HUD study tile (§4). `[inordinate]` = active chip: gold text + 2 px gold underline
stays in the historical entry while its card is open. `LATEST` marks the newest entry whenever the
reader is not following. The jump pill sits over the bottom of the viewport, 8 px above the
replies block:

```text
│ It is utterly void of struggle.       │
│                    ┌────────────────┐ │
│                    │ ↓ 3 new lines  │ │   no new entries:  ↓ Jump to latest  End
│                    └────────────────┘ │
│ YOUR REPLIES · 2                      │   pinned; never scrolls with history
```

| Item | Specification |
|---|---|
| Pane | content 504 px (pad 28), square corners, 1 px teal top rule, header 44, footer hints 28 |
| Entry header | speaker eyebrow 16/22 bold caps `#F2EBDD`, `YOU` `#F27045`; right-aligned 14/20 `#8F99A6` time on the first entry of a group (speaker change or ≥ 5 min gap); `LATEST` while browsing; key never shown |
| Grouping | same speaker in one beat shares one eyebrow; each entry keeps its own chips |
| History line | 26/38 `#E8E2D6`, ~35–37 chars; **current line** 30/42 `#F2EBDD` with a 3 px gold left edge |
| `You` line | 2 px orange left rule, orange eyebrow, same line type; 1 px `#2A333D` rule above |
| Replies | 26/38, numerals `#F27045`, hanging indent 30, `YOUR REPLIES · n` teal 16/22 (ui-design) |
| Spacing | 20 px between entries, 10 inside a group; 84 px bottom inset for the pill |
| Scrollbar | 4 px track `#2A333D`, thumb `#63B8B2` (`#E8C36A` dragged), 44 px hit width; only on overflow; never auto-hides |
| Pill | `#151B22`, 1 px `#E8C36A` border, cream bold 18/24, whole rect ≥ 44 px tall |
| Empty | "No dialogue yet — lines appear here as they are spoken." 24/34 `#8F99A6` |
| Card tag | `from an earlier line` 16/22 bold caps `#E8C36A` in the WORD header whenever the card's line is not the newest entry |

**Current line.** The newest entry renders at 30/42 with the gold edge and drops to history type
(26/38, `#E8E2D6`) when the next entry arrives — LingQ and Language Reactor highlight the current
line the same way.

**Overflow.** Transcript text is never truncated (the cap bounds it). Reply lists over 5 lines
(≈ 206 px) scroll inside their block; zero replies collapse it to one muted line, "No reply
choices on screen."

## 3. Interaction and state

Chats follow the newest content only while the reader is at the bottom; scrolling up pauses follow
without stopping the stream; a pill and a resume key bring the reader back (shadcn/ui, MUI X chat
scrolling, Schulz, NN/g).

```text
              new entry (follow = true): instant scroll to bottom, no animation
   ┌───────────────────────────────┐
   ▼                               │
 FOLLOWING ──tap word / S P R ──▶ HELD  (card open, follow = false, scroll pinned)
   ▲   │                             │  ▲
   │   └─ wheel up, ↑, PgUp, Home,   │  └─ ×, same chip, Backspace → resume FOLLOWING
   │      scrollbar drag up          │       (only if the reader never scrolled by hand)
   │                                 ▼
   │                            BROWSING  ◀── scroll by hand from HELD
   └──── End / pill / wheel down to bottom (≤ 24 px) ────┘
   new entry in HELD or BROWSING: appended below, nothing moves, Unseen + 1, pill shows
   new conversation, scene teardown, H reopen → FOLLOWING
```

| Trigger | Effect |
|---|---|
| New entry while `FOLLOWING` | Append; instant jump to bottom, no tween — new lines push older ones up. |
| Wheel up, `↑`, `PgUp`, `Home`, thumb dragged off the bottom | Follow off; anchor to the top visible `Seq` and its offset; nothing shifts under the reader. |
| Hovering a chip or holding the mouse over the pane | **Hover holds too**: an arriving line cannot move a chip out from under a click; resumes on leave if the reader was at the bottom. Unseen still counts. |
| New entry while `HELD` / `BROWSING` | Appended silently; `Unseen + 1`; pill reads `↓ n new lines` or `↓ New line`. No card change, no scroll change. |
| Pill click, `End`, or scrolling to the bottom | Scroll to bottom, follow on, `Unseen = 0`, pill hides. |
| Tap a word (any entry) | `WordTapped(entry.Line, word)`: context is that entry, `AnchorSeq = entry.Seq`, cache key unchanged, so history lookups are instant. Enters `HELD`. |
| Same word again, card `×`, `Backspace` | `DismissCard` (`LookupId + 1`, pending answer dropped but cached); resume `FOLLOWING` if no manual scroll happened since the card opened. |
| `S` `P` `R` on the focused/active entry (P1) | Sentence card of that entry (cycles sentences); paragraph card of its beat (≥ 2 entries, ≤ 5 entries / 120 words); replies-group card of its decision if recorded; same keys as the sentence-paragraph doc. |
| `T`, `Ctrl/Cmd+S` | Translation toggle, save word or sentence from the focused entry, history included; Save caps stay 8 words + 4 sentences per session. |
| `H` (global) | Hide the panel; card closes and pending answers drop; transcript and `BeatId`s stay. Reopen: bottom, `FOLLOWING`, card closed. |
| `Backspace` | Close the card if one is open; otherwise hide the panel (refines `README.md`). |

**New line while a card is open.** The card is never closed, re-keyed or re-scrolled: it stays
beside the transcript, gains `from an earlier line` once its line is not the newest, and its LLM
answer lands on the same `LookupId`. Readers in `HELD` or `BROWSING` just watch the pill count
grow.

**Keyboard.** Panel shortcuts are live only with the pointer over the panel or a card open; `H` is
global; nothing is intercepted while the panel is hidden.

| Input | Action |
|---|---|
| Wheel over transcript | Scroll same as the game's original dialogue log (~9.1 canvas units / ~15 screen px at 2940x1912 per notch) |
| `↑` / `↓` | Scroll one line (38 px) |
| `PgUp` / `PgDn` | One viewport minus one entry |
| `Home` / `End` | Oldest kept entry / bottom + resume follow |
| `←` / `→` | Move word focus inside its entry (into the neighbouring entry at the ends); with a card open the neighbour opens once the key settles |
| `Enter` | Open the card for the focused word (verify it does not advance dialogue) |
| `S` `P` `R` `T` `Ctrl/Cmd+S` | Sentence, paragraph, replies, translation, save — on the focused/active entry |
| `Backspace` / `H` | Close card, else hide / hide-show panel |
| `Esc`, `1–9`, `Space`, `Q`, `O`, `L` | Never intercepted — the game owns them |

## 4. HUD entry point

**Where.** Top-left: a 48×48 tile at x 24, y 24 (reference px) — the one corner the game's HUD
never claims (portraits and Health/Morale bottom-left, pixel icon strip and clock/day/money box
bottom-right, dialogue log on the right). Anchored top-left, it stays put on 16:9 and 16:10, since
only the bottom HUD moves with the bottom edge. Rejected: a slot in the game's bottom-right strip
— its icon count grows as systems unlock, so a fixed slot would cover an icon or the money/time
box somewhere. Confirm top-left is free in both modes; hide the tile on full-screen game
overlays.

**Behaviour.** The tile is the dock's tab: hidden, it floats alone at (24, 24); open, it is the
first element of the transcript header (`DISCO STUDY` starts 12 px right of it). A click toggles
the panel through the same path as `H`: opening lands at the bottom, `FOLLOWING`, card closed;
hiding keeps history.

**Look — same language, own artwork.** Charcoal tile `#0E1116` 96 %, 1 px `#2A333D` border,
square corners, 3 px gold left edge only while open. Icon: a 16×16 pixel-art open book
(glossary) generated in code as a `Texture2D` from a bitmap string, drawn at 32×32 with point
filtering in cream `#F2EBDD`; a 2×4 px teal `#63B8B2` ribbon; no font, no game art; fallback is two
cream `Image` rectangles as pages.

| State | Icon | Tile |
|---|---|---|
| Closed | cream | `#0E1116`, 1 px `#2A333D` border |
| Hover | bright gold `#FFD978` | fill `#1C2530`, border `#E8C36A` |
| Pressed | gold | fill `#151B22`, icon 1 px down, no animation |
| Open | gold `#E8C36A` | 3 px gold left edge, 1 px teal underline |

Optional badge (P1, default off): a 6 px gold dot top-right when entries arrived while hidden; no
number, no red, no pulse.

**Interaction.** The tile is a raycast target (its 48×48 rect alone), so a click never reaches the
world or picks a dialogue reply. Hover shows a label, 18/24 cream on `#151B22`: `Study words · H`.
Mouse only in P0, `Tab` stop in P1, controller focus in P2.

**Hide control.** The hint `H hide · chat` becomes a button right-aligned in the 44 px header:
gold keycap `H` + `hide` 16/22 bold, hover bright gold on `#1C2530`, click hides as `H` does. The
card's `×` stays.

**Discoverability.** The tile is always visible, so the hotkey is never required; first run shows
a one-time label beside it, "Study words — click here or press H", dismissed on first open
(`Study.SeenHint`), replacing ui-design's hint.

**P0 / P1.** P0: top-left tile (generated book icon, four states) on the existing open/close path,
click-through protection, clickable header hide. P1: keycap label, optional new-lines dot, `Tab`,
`UiScale`, `Study.HudTile` switch.

## 5. Data and MVI changes

| Layer | Change |
|---|---|
| `DialogueCapture` | Replace `_current` with `Transcript` (`CapturedEntry { Seq, Kind(Line\|You), Speaker, Text, ConversationId, EntryId, CapturedAtLocal, BeatId }`) plus `PendingOptions { afterSeq, options[], resolved }`. `Set` dedupes, resolves a `You` line against pending options, drops them on any other spoken line, assigns `BeatId`, prunes; `Reset()` on teardown and conversation change. |
| `StudyState` | Add `Transcript` (newest last), `bool Follow`, `bool CardHeld`, `int Unseen` (entries appended while not following), `int? CardAnchorSeq`; keep `Line`, `Options`, `Card`, `LookupId`; derived `CardFromEarlierLine => Card != null && !SameLine(Line, Card.Line)`. Scroll pixels stay in the view. |
| `StudyIntent` | Extend `CaptureChanged(line, options, transcript)` and `Open(...)`. New: `BrowseStarted(BrowseReason reason)` (ScrollUp, ScrollbarDrag, Anchor), `FollowLatest` (pill / End / at bottom), `DismissCard`. `WordTapped` gains `anchorSeq`. |
| Reducer | `CaptureChanged`: replace transcript, update `Line`/`Options`; if `Follow` → `Unseen = 0`, else `Unseen += newly appended spoken entries` (options changes never count); **`Card` and `LookupId` untouched**. `PanelOpened` / `PanelClosed`: `Follow = true, Unseen = 0, Card = null, LookupId + 1`; transcript kept. `CardShown`: `CardHeld = true, Follow = false`. `BrowseStarted`: `Follow = false, CardHeld = false`. `FollowLatest`: `Follow = true, Unseen = 0`. `CardDismissed`: `Card = null, LookupId + 1`, plus `Follow = true, Unseen = 0` if `CardHeld`. |
| View pooling | One `EntryView` per visible slot (viewport slots + 2), each with a reusable pool of legacy `Text` chips: bind fills existing chips, unbind deactivates; `RectMask2D` on the viewport. Each entry is measured once on append (token `preferredWidth`, manual wrap as today), geometry cached by `Seq`; scrolling moves `anchoredPosition` and rebinds entries entering the window — no rebuild, no per-frame text set. Hit-testing checks only the entry under the pointer. |
| Cache keys | Word: unchanged `ExplanationCache.BuildKey(targetLanguage, model, line.Key, word)`. Sentence/phrase v2 adds scope, entryKey, sentenceIndex/wordSpan; paragraph hashes member keys. History reuses `Line.Key`. |
| Labels | `Transcript appended: 29:575 KIM KITSURAGI, 14 words, history=23, beat=4`; `Follow paused (reason=scroll-up\|anchor\|hover)`; `Follow resumed (reason=pill\|bottom)`; `Word from history: 29:575, age=12`; `Transcript reset (29 → 30)`; append labels carry key, speaker, word count — **not** text. |

| Priority | Scope |
|---|---|
| **P0** | Transcript in the left dock: live append with dedupe, cap 60, per-conversation reset; scrollback (wheel, keys, scrollbar); follow + hover-hold + `↓ n new lines` pill + `End`; tappable history words; card survives new lines and shows `from an earlier line`; `H`/`Backspace` rules; pooling; HUD tile. |
| **P1** | Sentence / phrase / replies cards from history (`S`/`P`/`R`, drag range, `T`); save from history (`Ctrl/Cmd+S`); beat hairlines and collapsed "REPLIES · chose 2 of 4" rows; `Tab` focus; `UiScale`. |
| **P2** | Search/filter the kept transcript and saved words; underline saved/learning words in the transcript (Readlang, LingQ); opt-in persisted transcript in local SQLite; open a saved card back at its line; controller map. |

## 6. Risks and failure modes

| Risk | Signal | Guardrail |
|---|---|---|
| Chip memory / frame cost | 60 entries × ~30 tokens ≈ 1,800 `Text` objects if all built | Window pool (≤ 10 entry views), measure once per entry, `RectMask2D`, never rebuild unchanged chips; Unity's guidance is position-based Scroll View pools |
| Accidental scroll while playing | wheel crossing the dock, held keys | Scroll only with the pointer inside the viewport; original-log wheel step; shortcuts need pointer-over-panel or open card; `Space`, digits, `Q`, `O`, `L` never bound; verify `PgUp`/`Home`/`End`/arrows against the game log |
| Updates shifting layout under the cursor | a new line moves the chip being clicked | Hover holds follow; replies block is pinned; instant scroll only while following |
| Covering the world or game HUD | 560 px (29 %) docked, 1,200 px with card; tile over an icon on some aspect ratio | Same budget as the split dock; game log stays clear; no scrim docked; fixed top-left tile (bottom HUD moves, top-left does not), 48×48 rect only, verified on 16:9 and 16:10 |
| Duplicate or late hooks | doubled entries or `Unseen` | Key dedupe (last entry, last 2), in-place text update, `Unseen` counts entries not hook calls; unit tests on capture rules |
| History lost on scene reload | empty transcript after a load | Expected: history is per conversation, in memory; reopen at latest, never restore a card across scenes; P2 persistence is opt-in |
| Spoilers | future or unchosen lines leaking | Transcript holds only hook-delivered entries; unchosen options are dropped; prompts carry only the selected entry (plus the preceding sentence of the same entry) |
| Privacy | game text on disk or in logs | Transcript lives in RAM only; nothing written to repo, cache or `words.db`; append labels omit text; the LLM receives only the selected entry and word, as today |

## 7. Top five recommendations

1. **Make the left dock a rolling chat transcript (560 px, card 600 px beside it), newest at the
   bottom, replies pinned.** It is the chat already being read, with study on every line.
2. **Follow only at the bottom; pause on scroll-up, an open card and chip hover; resume with a
   `↓ n new lines` pill, `End`, or the bottom.** Streams never yank a reader.
3. **A new line never clears the open card or moves a browsing reader's scroll.** The card gains
   `from an earlier line`, keeps its answer, and its cache key stays `conversation:entry + word`.
4. **Every historical entry is tappable (P0), then sentence/phrase/replies and Save work from
   history (P1).** Re-encountering words in the transcript is cheap repetition — encounter
   frequency correlates with incidental learning (r ≈ .34).
5. **Cap 60 entries in RAM, pool entry views, reset on conversation change, add a top-left HUD
   tile, `H` hides the panel and keeps history, `Backspace` closes the card first.** Bounded cost,
   no hotkey required, nothing leaves the machine.

## Sources

- Follow / jump-to-latest: <https://ui.shadcn.com/docs/components/base/message-scroller>; <https://mui.com/x/react-chat/behavior/scrolling>; <https://devinschulz.com/blog/building-a-chat-interface-that-doesnt-fight-your-scroll-position>; <https://www.nngroup.com/articles/saving-scroll-position>; skip button <https://designsystem.citizensbank.com/patterns/conversational-design>.
- Grouping, new-message markers: <https://mui.com/x/react-chat/material/message-list>; <https://slack.engineering/making-slack-faster-by-being-lazy-part-2>; <https://www.floow.design/blog/chat-screen-design>.
- Unity pooling: <https://learn.unity.com/topics/best-practices/guide-optimizing-unity-ui>; <https://discussions.unity.com/t/performance-issues-with-frequently-updated-text-block/860125>.
- Readers and backlogs: <https://www.lingq.com/blog/lingq-7>; <https://www.languagereactor.com/help>; <https://blog.readlang.com/2015/03/17/auto-highlight-words.html>; <https://vndev.wiki/History>; <https://zenstory.ai/novel-to-game/design-dialogue-history-in-a-story-game>; <https://crossink.dev/dictionary.html>; <https://getsapiens.com/blog/kindle-vocabulary-builder>; <https://github.com/bpwhelan/GameSentenceMiner>.
- Disco HUD layout: <https://www.gamepressure.com/disco-elysium/user-interface/z5e3e8>; <https://www.gameuidatabase.com/gameData.php?id=374>.
- Learning value: Uchihara, Webb & Yanagisawa (2019), *Language Learning* 69(3), r = .34, 26 studies, 1,918 learners — <https://onlinelibrary.wiley.com/doi/full/10.1111/lang.12343>; repeated reading speeds processing and aids short-term word learning — <https://www.cambridge.org/core/journals/applied-psycholinguistics/article/effect-of-context-on-the-processing-and-learning-of-novel-l2-vocabulary-while-reading/50E889BFB43DF44DE276AC5F3ADE8B63>; interruption cost: Iqbal & Horvitz (2007), in `learning-process.md`.

# UI / visual review — study panel vs. the game's dialogue log

Reviewed: `HEAD` `703a338` (includes drag-select phrase card), `StudyPanelBehaviour.cs`. Screens: `y35` (log), `y37`
(sentence card), `y24`/`y30` (word card; pre-`4ba0245`, so they still show the removed hint/status), `orig_full` /
`orig_log_crop` (game log). Numbers are reference px (1 ref = 1.6465 px at 2940×1912).

**Already right:** reply orange is pixel-exact (`#94341A`), reply pitch 49.3 vs 50.3 px, `1. - "…"` format, hanging
wrap, bottom-aligned log, torn strip, rotated caption — same family as the original.

## 1. Log fidelity vs. the original

| Item | Original | Ours now | Gap |
|---|---|---|---|
| Text left inset | **58 ref** (text x=1931, edge ≈1836) | **26 ref** (`Pad`) | Text block hugs the left edge, 30 ref too far left |
| Reply numerals | 73 ref from edge | 41 ref | Same 30 ref shift; reply text 112 vs 67 ref |
| Content column | ~407 ref | 438 ref | Lines wrap slightly later |
| Panel | ~519 ref wide, full height, neutral (median 18,18,18) | 490 ref, ends 292 above bottom, blue-grey (22,24,27) | Narrower, shorter, bluer |
| Current line | cap 28 px, pure white | cap 32 px, `#F5F2ED` | ~14 % too big, not white |
| Replies | digit cap 25 px, pitch 50.3 px | cap 27 px, pitch 49.3 px | Slightly large; pitch fine |
| Heading→reply 1 | 47 px | 61 px | 14 px too airy (`RepliesGap=10`) |
| Scroll indicator | Always on: thin line, round thumb + U-cap | Hidden unless overflow; 5 ref white rectangle | Biggest missing visual cue |
| Right trim | Film strip outside panel; rotated caption larger/clearer | 10 ref caption inside torn edge @ alpha 0.30 | Collides with edge noise |
| Texture | Smooth, subtle grain, one faint arrow | 655 dust specks, 245 flecks, 9 scratches, +34 outline all round; 320×640 stretched 2.5× | Noisy, soft edges |
| Bottom | Replies end 219 ref above bottom (above right HUD) | 356 ref above bottom (panel stops at HUD) | ~140 ref higher; cannot align on the left without covering portraits; docs' "222 px / logs line up" is stale |
| HUD clearance | 183 px replies→HUD | ~15 ref panel→HUD | Tight; risky on 16:10 |

**Serif look.** Arial Bold is the main tell: modern, closed, uniform stroke. Without a font only weak hints exist:
pure-white current line, Bold on the speaker prefix only, slightly smaller size. Real fix: bundle an OFL serif
(Alegreya / EB Garamond / Lora) rendered through TextMeshPro SDF or a font-from-bytes path; first try a cheap spike on
the single-string `Font.CreateDynamicFontFromOSFont("Georgia", 28)` overload. `PanelColor` (line 77) is dead — the
sprite drives the background.

## 2. Card / gloss-reader readability

- **No surface under the card.** Text sits on the translucent, noisy strip: `y37` card area averages (32,34,37), p90
  (43,47,51) vs (23,25,28) above; world shapes (lamp, wires) cross the card. Main card readability problem.
- **Type is miniature, rhythm cramped.** Headword 26; quote 16; soft text/hint 14–16; section labels 12 (`#9EA6B3`);
  POS pills 12 in 22-high pills; synonyms 14 in 24-high pills; GIST 19; clauses/grammar/notice/tone 15. At 1470 px
  window, 12–15 ref ≈ 9–11 CSS px. Order works (word → quote → AI → dictionary → synonyms), but labels are hard to
  scan and gaps (4–8 ref) are tight against the 26-ref heading.
- **Offline chips lie.** `Translate to Russian` / `Explain grammar` are filled 28-high pills that look like buttons
  but have `raycastTarget=false`; duplicated in `RebuildCard` and `RebuildSentenceCard`, followed by the raw
  `Add Llm.ApiKey in BepInEx/config/dev.discostudy.plugin.cfg…` (dev jargon, 2 lines at 14).
- **Overflow unhandled.** Both builders return an unbounded `_cardHeight`; no mask, no scroll. With 5 one-line
  replies (`bottomOffset=224`) card+log fit only while `cardH ≤ 470 ref` (short transcript); `y24`'s word card is
  already ~395 ref. A real sentence answer (6 sections, 4 clauses) or long replies exceeds that: `RebuildTranscript`
  (1981–1996) yields a negative log viewport and draws the card **over the replies** and past the panel top.
- **Long text.** `MaxGlossChars=110` clips mid-word (`… fina…`); `MaxSensesShown=2` with no "+N more"; synonym and
  heading text use `Overflow` with no width clamp (long synonym exceeds its pill). Phrase cards put the whole phrase in
  the 26-bold heading unbounded → long drags run off the panel; DICTIONARY then prints `No dictionary entry for "<phrase>"`.
- **Sentence card** (`y37`): clear flow (Sentence → quote → AI TUTOR → offline chips → hint → divider → log), but
  "Sentence" is 22 (below the word heading), the 1/3 pill is 12, there is no "S next" cue, `FROM AN EARLIER LINE` at
  11 ref is barely legible, and divider `#1F1F21` is nearly invisible.

## 3. Usability / UX

- **Jump pill covers the newest line.** `Render` sets `showPill = !state.Follow`; opening any card sets
  `Follow=false`, so a 200×40 pill pops up at viewport top-right even with no overflow. In `y37` it fully hides
  `"Yes?"` after `KIM KITSURAGI —`; in `y30` it hides the newest reply. It must not show without overflow.
- **Discoverability is zero on the strip.** After the hint/status removal the only persistent affordance is the HUD
  book tile. A new player cannot learn: click a word (hover only recolours), drag for a phrase, `S` for a sentence
  card, `S` again to cycle, wheel/↑↓/PgUp/Home/End scrolling, `H`/Backspace hide, clicking the active word closes.
  The HUD tile has hover colour but no tooltip.
- **Weak gesture feedback.** Hover, drag range and active are all warm colours: hover `#FFD978`; drag range the same
  `#FFD978` on chips (no range fill); active word `#E8C36A` with no underline (ui-design asks for 2 px gold). Drag has
  no movement threshold, so a twitchy click can turn into a phrase attempt.
- **HUD tile** (64×64, right 731 / bottom 40) sits in the game's icon row: available, but competes with game icons and
  has no label. No close button on the strip (`H` is invisible).

## 4. Prioritized fixes

### P0 — visibly broken / confusing

1. **Hide the pill unless needed; stop covering text.** `Render` (`showPill`), `RebuildTranscript`, `BuildJumpPill`.
   Show only when `state.Unseen > 0 || _maxScroll > 1f`, computed after layout. Move it to viewport bottom-right,
   8 ref above replies, and add 44 ref to the viewport bottom inset while visible. Size 180×36, `PillColor`.
2. **Bound card height; never overlap replies.** `RebuildTranscript`, `RebuildCard`, `RebuildSentenceCard`. Let
   `cardMax = panelH - 16 - bottomOffset - 80 - 16`; put the card in a `RectMask2D` with wheel/↑↓ scroll when taller;
   clamp the log viewport to ≥ 72 ref; card bottom ≥ `bottomOffset + 8`.
3. **Give the card a backdrop.** First child `Image` in `_cardRoot`: `x=-16, y=-8, w=ContentWidth+32, h=cardH+20`,
   `#0A0B0D` at alpha 0.66, `raycastTarget=false`; resize with `_cardHeight`. Brings card bg from p90 ~45 to ~23.
4. **Phrase-card heading + bogus DICTIONARY.** `RebuildCard`: for multi-word `card.Word`, wrap/shrink the heading at
   24/30 to `ContentWidth - 120`, max 2 lines; skip DICTIONARY/SYNONYMS/"No dictionary entry" and the WordNet call.

### P1 — fidelity & polish (concrete values)

5. **Match the original's geometry.** `PanelWidth 490→520`, `Pad 26→55` (`ContentWidth` → 410), `ReplyIndent 14→13`,
   reply hanging indent fixed at 54 ref from content left (marker gap 8→4). `CurrentFontSize 26→24`
   (`CurrentLineHeight 34→32`), `CurrentTextColor (1,1,1,1)`; `ReplyFontSize 23→22`, `ReplyLineHeight 30`,
   `RepliesGap 10→2` (gap 61→~47 px). 520/55/410 matches the original's 519/58/407 and wraps near-identically.
6. **Always-visible scrollbar.** `UpdateScrollbar`/`Build`: show track whenever entries exist; 2 ref wide at
   `x=ContentWidth+2`, `(0.35,0.36,0.37,0.55)`; thumb = 10 ref circle, `#F0EEEA`, at track top when `_maxScroll=0`;
   optional 12 ref U-cap at the bottom.
7. **Calm and sharpen the strip.** `BuildPanelSprite`: render 512×1024; neutral tint `r=g=4+v*14`, `b=4+v*14.8`;
   alpha `0.87→0.90`; dust `0.9968→0.9992`, `+52→+22`; flecks `0.9988→0.9996`; scratches 9→3 at alpha 0.08; outline
   `+34→+18`, alpha `+0.09→+0.05`; `topEdge` 0–1. `StylePanelBackground`: caption at `x=-14`, size 11, alpha 0.45;
   ticks x=6, w=10, alpha 0.10, spacing 52.
8. **Card type scale & rhythm.** `CardSectionLabel` 12→13, `(0.72,0.75,0.78)`; gloss/quote 16→17/24; soft body
   15→16/22; hint 14→15/21; GIST 19→20/28; "Sentence" heading 22→26; earlier-line tag 11→12; label→body gap
   18→22; paragraph gap 6→10. POS pills 13 in 24-high pills, column x 70→78; synonym pills 26 high. Divider
   `(1,1,1,0.14)`.
9. **Offline block.** Replace the two fake pills + raw path (both builders) with one 15/21 caption:
   `AI help is off — add Llm.ApiKey in the plugin config.` (file name only), or make the pills real buttons that copy
   the config path.
10. **Gesture & state feedback.** `RefreshChipColors`/`BuildEntryView`: hover gains a `(1,1,1,0.08)` fill (4 ref
    inset); active chip gets a 2×2 ref gold underline child; drag range gets `GoldColor` @ 0.16 fill; require 4 ref
    pointer travel before drag starts.
11. **Discoverability without hint text.** `UpdateHudButton`: 18/24 cream tooltip on hover: `Study words · H — click
    a word, drag for a phrase`. Add a 64×28 ghost button at log top-right (`S · sentence`, 13 bold, alpha 0.55 → 1 on
    hover, click = `RequestSentence`); on the sentence card show `S · next (2/3)` beside the counter.
12. **Gloss polish.** `MaxSensesShown 2→3` or add `+N more senses`; clip at the last word boundary before 110; clamp
    synonym pill width and ellipsize.

### P2 — nice-to-have

13. **Real serif**: bundle an OFL serif + TMP SDF (or working OS-font path), falling back to Arial Bold.
14. **Bottom edge / HUD**: extend the strip behind the HUD with a bottom alpha fade (or add ≥24 ref clearance for
    16:10); update `docs/architecture.md` + `ui-design.md` (30/42, 222 px, clickable hint, LATEST, draggable
    scrollbar, "logs line up" are stale).
15. **Clickable synonyms** (re-open card) or plain-text styling so static pills don't look tappable; **HUD tile**
    64→48 ref with 3 px gold left edge per docs, aligned to the HUD row.

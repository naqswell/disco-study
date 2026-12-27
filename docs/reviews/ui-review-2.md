# UI / visual review 2 — card backdrop, scroll, phrase card, HUD strip

Reviewed `HEAD` `9eb7bed`, `StudyPanelBehaviour.cs`. Screens: `y62`–`y67`, `card_zoom*`, `hud_zoom3`–`6`,
`y40`/`y44` vs `y45`/`y47`. Units are reference px (ref; ×1.6465 at 2940×1912); colours are sampled sRGB.

**Working now:** HUD button hidden in menu/pause (`y45`, `y47`), visible in world, dialogue and quick bar;
card no longer covers replies (`y66`, `y67`); dragged phrases wrap, no bogus DICTIONARY (`y65`); action
chips are clickable; pill no longer shows just because a card is open.

## 1. Prior P0 status

| # | Prior P0 | Status | Still off |
|---|---|---|---|
| 1 | Pill only when needed, never over text | **Half** | Hidden when following/no overflow, but still a viewport child at top-right (`BuildJumpPill` 678, `RebuildTranscript` 2447–2451): on overflow it covers the oldest line; with short log + card + unseen it sits 20 ref inside the card bottom, near `▾ more`. |
| 2 | Bound card, mask, scroll | **Fixed** | `ApplyCardBounds` 1388 / `ScrollCardBy` 1430 work (`y66`, `y67`). Cut-edge polish remains. |
| 3 | Backdrop | **Added, not native** | Readable, but a flat black box; §2. |
| 4 | Phrase heading + dictionary | **Fixed** | `y65` wraps at 22 bold and skips DICTIONARY/SYNONYMS; no line cap yet. |

## 2. Card UI

- **Backdrop reads as a foreign box.** `#0A0B0D` @ 0.80 (`Build` 595–604) flattens the strip to
  **(12–15,13–15,16–17), ±1**, against a strip of 19–25 with visible mottling. It is a 466-ref-wide
  rectangle, 12 ref inset from both panel edges, with a tiny sliced corner that reads square, no grain and
  a hard edge. Text is legible; the surface looks pasted on. Use `(0.040,0.045,0.055)` @ **0.55–0.62**
  (effective ~17–18; strip clouds still ~40% visible) and either full-bleed to the panel edge or a
  torn-edge/grain overlay instead of the rounded rect.
- **It eats the gap and hides the divider.** The −10-ref bottom overhang leaves only ~6 ref (under 10 ref
  measured) between backdrop and `KIM KITSURAGI — "Yes?"` in `y63/65/66`. `Divider` is created before
  `CardRoot`, so the backdrop paints over it — invisible in every still. Raise `CardLogGap` 16→26; remove
  the divider or draw it above the backdrop.
- **Cue/clipped edge.** `▾ more` is 74×22, 12 bold gold on `#12161B` (~10:1), anchored −4/+4 (`Build`
  638–658), ~14 ref above backdrop bottom. It clears the log heading (~29 ref) and last full line, and
  hides at the bottom (`y67`). But `y66` clips the next heading **`WHAT TO NOTICE` through mid-letter** at
  the mask edge with no fade or gutter, and the chip sits on the right of that band. Reserve a 24-ref bottom
  gutter or 20-ref fade, cue inside it; never show half-height glyphs behind a badge. At `y67` there is no
  top cue or scrollbar showing content above.
- **Phrase heading.** `y65` wraps cleanly to two lines at 22 bold in 438 ref (`RebuildCard` ~1903), but
  line count is unbounded; a full-sentence drag can reach 3–4 lines. Cap at 2, then shrink 22→20 or
  ellipsize.
- **Action chips / hint.** 28-high, 14 bold, `#2B303D` → hover `#454C5E` (`CardActionChip` 1654); no
  pressed/disabled state visible. Fixes the "fake pill" half of P1 #9, but the raw 3-line hint at 14 still
  ends in `BepInEx/config/dev.discostudy.plugin.cfg`. Offline, `Explain grammar` only opens a sentence card
  repeating the config hint: disable/hide it until `Llm.ApiKey` is set, and use one 15/21 caption:
  `AI explanation is off — add Llm.ApiKey in the plugin config.`
- **Type is still miniature** (P1 #8 untouched): section labels 12 (`CardSectionLabel` 1730), body 15,
  hint 14, quote 16, chips 14, `Sentence` 22 (~5 px high on the 1000-px stills).

## 3. HUD button

Concept works: line icon, warm grey (`(165,153,140)` vs game `(154,143,132)`), slot pitch and gold+underline
when open (`hud_zoom4`) belong in the row. Underline placement is good: 24×2.5 ref, centred, ~7 ref below
the icon, unclipped.

- **Top step + bright bottom rim.** Our strip top sits ~6–7 ref **below** the game strip at the seam
  (`hud_zoom3/4`): a visible notch. `HudStripTop` 105 is too small; ~112. Our bottom rim reads 55–66 vs
  game 22–26, a bright line stopping at the seam. Bottom rim +8→+3, top +7→+4 (`BuildHudStripSprite`
  2948).
- **Fill mismatch and hard cut.** Base (18,18,20) renders 19–20 vs game 18 in world, but 19–20 vs
  **13–14** in the quick bar (`hud_zoom6`), showing as a lighter block. Our piece overlays the game strip
  715→700 and cuts off at 700. Use base ~(14,14,16), alpha 0.93, and fade the last 8–10 ref (extend to 714
  with an alpha ramp).
- **Icon size/weight.** Book is ~31 ref tall vs grid ~38, briefcase ~44; stroke 2.5–2.7 vs 1.8–2.0. Set
  `HudIconSize` 44→50 and `halfWidth` 2.45→1.9 (`BuildBookIconSprite` 3072): height ≈39, stroke ≈1.9 ref.
- **`hud_zoom6` brightness.** It samples `(214,204,186)` = `HudIconHoverColor`, not base `(149,139,127)`,
  so the pointer is on it. Still wrong: it matches the selected white tab `(214,214,214)` in luminance with
  no underline, so it reads as selected. Lower hover to ~(0.78,0.74,0.67) or pair it with a 1.5-ref
  underline at 0.55 alpha. Also `RefreshHudVisuals` 3222 makes open+hovered switch to beige and **lose
  gold**; keep `HighlightColor` while open.
- **States.** No tooltip, cursor change or pressed feedback. Underline shape is fine; 22×2.2 ref at 15 ref
  above bottom would be slightly less pill-like.

## 4. Prioritized fixes

### P0
1. **Backdrop** (`Build` 595–604): `(0.040,0.045,0.055)` @ **0.58**, torn/full-bleed edge + ~6% grain;
   `CardLogGap` 16→26; fix or remove divider.
2. **Card bottom** (`Build` 638–658, `ApplyCardBounds` 1388): 24-ref gutter or 20-ref fade; cue in the
   gutter, never over glyphs; optional card scrollbar.
3. **Jump pill** (`BuildJumpPill` 678, `RebuildTranscript` 2447–2451): parent to panel, bottom-right above
   replies; add 38 ref to `bottomOffset` while visible.
4. **HUD strip** (`BuildHudStripSprite` 2948): `HudStripTop` 105→**112**, texture height 135→147, base
   (14,14,16), bottom rim +3 / top +4, right edge 700→714 with 10-ref fade.

### P1
5. **HUD icon** (`BuildBookIconSprite` 3072, `BuildHudButton` 3157): size 44→50, `halfWidth` 2.45→1.9,
   hover (0.78,0.74,0.67) or hover underline; open+hover stays gold.
6. **Old #5 geometry — OPEN.** `PanelWidth 490→520`, `Pad 26→55` (content 410), `ReplyIndent 14→13`,
   reply hanging indent 54; `CurrentFontSize 26→24`, `CurrentLineHeight 34→32`, current text
   `(1,1,1,1)`; `ReplyFontSize 23→22`, `ReplyLineHeight 30`, `RepliesGap 10→2`.
7. **Old #6 scrollbar — OPEN.** `UpdateScrollbar` 2475 still hides the track unless `_maxScroll > 1`;
   thumb is a 5×18 rectangle. Show track whenever entries exist: 2 ref at `x=ContentWidth+2`,
   `(0.35,0.36,0.37,0.55)`; 10-ref round thumb `#F0EEEA`, at top when `_maxScroll=0`.
8. **Old #7 texture — OPEN.** `BuildPanelSprite` 819 still 320×640, 9 scratches, dust 0.9968, outline
   +34/+0.09. Prior values stand: 512×1024, dust 0.9992/+22, 3 scratches @ 0.08, outline +18 @ 0.05,
   topEdge 0–1; caption −14, alpha 0.45.
9. **Old #8 type scale — OPEN.** Labels 12→13 `(0.72,0.75,0.78)`, gloss/quote 16→17/24, body 15→16/22,
   hint 14→15/21, GIST 19→20/28, `Sentence` 22→26, phrase heading 22→24, tag 11→12, label→body 18→22,
   paragraph gap 6→10, POS pills 13 in 24-high, column x 70→78, action chips 14 in 30-high; divider
   `(1,1,1,0.14)`.
10. **Old #9 offline block — PARTIAL.** Chips real: done. Raw full-path hint: open; use the caption above
    and disable `Explain grammar` while LLM is off.
11. **Old #10 gesture feedback — OPEN.** `RefreshChipColors` 2123 uses one warm colour for hover, drag and
    active. Add 8% hover fill, 2×2 ref gold underline on active word, 16% gold drag-range fill, 4-ref
    drag threshold.
12. **Old #11 discoverability — OPEN.** No HUD tooltip, `S · sentence` ghost button, or `S · next (n/m)`
    cue.
13. **Old #12 gloss polish — OPEN.** `MaxSensesShown` 2 / `MaxGlossChars` 110 (`StudyFormat.cs`); synonym
    width clamped but no ellipsis. Use 3 senses or `+N more`, word-boundary clip, ellipsis.
14. **Phrase cap** (`RebuildCard` 1903): 2 lines max, shrink 22→20, ellipsis.

### P2
15. **Real serif** (`CreateFont` 1068): still Arial/Helvetica-class; bundle OFL serif + SDF when feasible.
16. **Card/cue polish:** `▾ more` hover/cursor; `▴ top` cue when scrolled to bottom; pressed state for
    action chips; clear top line while scrolled.
17. **Docs:** `architecture.md` "same sizes as the game's log" and "logs line up" are stale while #6 is
    open. Old P2 #15 (synonyms/tile) is superseded by the HUD strip; mark resolved/dropped.

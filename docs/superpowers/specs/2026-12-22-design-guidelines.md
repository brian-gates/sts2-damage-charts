# Damage Charts design guidelines (draft)

These rules cover every surface the mod draws. Each rule has an ID and the way it is checked:
- **static:** a unit test that reads the source;
- **layout:** a unit test of the layout code;
- **audit:** a check of a live dump of the drawn nodes, taken in game;
- **review:** a person compares a screenshot with the mockup.

A surface is done when it passes every rule that applies to it.

## Surfaces

| ID | Surface | Opened by |
|---|---|---|
| S1 | In-combat chart: compact (the in-combat panel's right-hand column, with S7) and full (its own panel) | always on in combat |
| S2 | In-combat C view | C during a fight |
| S3 | End-of-combat summary, with Share fight | shown after a fight |
| S4 | Fight screen | clicking a fight in the run recap |
| S5 | Run recap | C anywhere out of combat (map, event, shop, rest site, rewards once the summary is closed), and the game-over screen; with no fight yet, one line ("No fights recorded yet this session") in place of the cards, above the act chart (`ScreenLayout.RecapEmpty`). After Continue it is rebuilt from the runs file. |
| S6 | Hover cards | hovering any bar, row, icon or round |
| S7 | The in-combat panel: the forecast (number + "HP", "HP X to Y", the change chip, the HP bar) and the compact S1 chart in one frame, ending with the coming enemy turn as a dashed, lightly hatched taken bar (its round number in gold); and the forecast's hover (the enemy turn as one round of the log) | always on in combat; hover the number or the forecast column |

S2, S3 and S4 show the same fight, so they use the same components: header, totals, per-round chart and combat log. They differ only in size and in which rounds start open.

## 1. Colour (tokens)

Every colour comes from one token file, `Ui/Design.cs`. There are no hex values or `new Color(r,g,b)` anywhere else. **static**

| Token | Value | Used for |
|---|---|---|
| `Ink` | #FFF6E2 | body text, the numbers for damage dealt |
| `Muted` | #A9B8B8 | secondary text, counts, axis labels |
| `Gold` | #EFC851 | titles, headings, the highlight band |
| `Taken` / `TakenDark` | #FF5555 / #5A1F22 | bars for damage taken or by enemies, always striped: 135°, 3 px each, scaled (`TakenFill`) |
| `TakenSmall` | #B8383A | a taken bar under 6 px (scaled) on its short side, too small for stripes: solid darker red |
| `SlotPassed` / `SlotAhead` | #4B6470 / #2F444C | the recap's act chart: dashed slots for a floor passed without a fight / a floor ahead |
| `SlotUnknown` | #56676C | the recap's act chart: a floor with no data (before tracking began), drawn as a solid line |
| `TakenText` | #FF8A80 | numbers for damage taken (contrast 4.5:1 on panels) |
| `Dealt` | #7FC4EF | bars for damage dealt by players, when no player colour applies |
| `Healed` | #9FE39B | heals |
| `Saved` | #A8D8FF | HP saved by Buffer |
| `Panel` / `Track` / `Edge` | #12222A / #1D2F36 / #3B5560 | backgrounds, empty bar tracks, borders |
| `Class(id)` | ClassColors, with shades for players of the same class | anything that identifies a player |

- **C1.** A player is always the same colour on every surface. Use `Class(id)`. Seat colours (`UiTheme.Players`) are used only when a character has no class colour. **static + audit**
- **C2.** Red means damage taken, and nothing else. Gold means heading or highlight, and nothing else. Damage dealt is
  the player's solid class colour (Ironclad keeps #EC6A5E); damage taken is always the striped red fill
  (`Ui/TakenFill.cs`), on every bar: split bars, the per-round chart, the summary's Taken column, the recap, the
  forecast's incoming rows and its HP-loss segment. Solid red is only for text (`TakenText`) and the lethal border, so
  Ironclad's dealt never reads as taken. **static** (`TakenBarsAreStriped`: every bar fill in Charts/ and Forecast/
  goes through `TakenFill.Paint`) **+ review**
- **C3.** Every text colour reaches 4.5:1 contrast on the panel it is drawn on. **static** (extends LogPaletteTests)

## 2. Type

There are five sizes at ui_scale 1, from `Design.Type`. There are no other font sizes. **static**

| Role | Size | Style |
|---|---|---|
| `Display` | 28 | bold, numeric (one headline number: the forecast's predicted loss) |
| `Title` | 16 | bold, gold (panel title) |
| `Heading` | 13 | bold, gold (section: "Combat log", "Dealt") |
| `Body` | 12 | regular, ink (rows, numbers) |
| `Small` | 10 | regular, muted (counts, axis, "N lines") |

- **T1.** Text is never smaller than `Small` after scaling. **audit**
- **T2.** The same element has the same role on every surface. For example, a log row is `Body` in S2, S3 and S4. **audit**
- **T3.** Text never overflows its box. When it does not fit, it is shortened with "…" and the hover card shows it in full. Text is never shrunk below its role to make it fit. **layout + audit**

## 3. Bars and numbers

- **B1.** Every number shown has a bar. **audit**: each numeric label has a bar on the same row.
- **B2.** Taken and dealt share one vertical centre line per view. Taken grows left and dealt grows right. This applies to totals, round summaries and log rows. **layout**
- **B3.** The number sits next to its bar on the centre-line side, with a 5-6 px gap, and never touches the line. **layout**
- **B4.** A one-sided list, such as the sources in a column, has its bars all starting at the same x, with the number on the left of the bar. **layout**
- **B5.** All bars in one view use one scale. The view states what fills a bar, for example "largest hit". **layout**
- **B6.** Damage per round always uses the in-combat chart component (RoundChart). No surface draws its own per-round chart. **static**
- **B7.** The run recap charts the floors of the act being viewed, not the fights. That is the current act, or right
  after an act transition, until the current act has a fight, the most recent act with fights: "Act N · damage per
  floor" with "floor 4 of 17", one slot per floor, all the same width whatever the number of fights. A fight fills its
  floor (dealt above the centre line in the class colour, taken below, striped; boss and elite markers under it; hover
  card and click as before). A floor passed without a fight is a dashed slot in `SlotPassed`; a floor ahead is fainter,
  `SlotAhead`. A floor from before tracking began (a continued save, or the mod started mid-act) has no data and says
  so: a solid line in `SlotUnknown` instead of a dashed slot, and a footnote. Dashes are `Design.Dashes` (3 px, 2 px
  gaps, 1 px thick, scaled). Floor numbers: the floor reached `Gold`, floors behind `Ink`, floors ahead `Muted`.
  Two fights on one floor show the later one (known limit). **layout** (`ScreenLayout.ActChart`) **+ unit**
  (`ActChart.Pick` / `Slots`)

## 4. Rows and icons

- **R1.** A row lays out who, source and target in fixed columns with no arrows or "→" text. **static** (no "→" in drawn strings) **+ layout**
- **R2.** Rows use game art: class icons in rings, card art, relic, potion and power icons, and the intent sword for enemies. There are no letter badges. **review**
- **R3.** Icon sizes are 16, 20 or 28 px at ui_scale 1, from `Design.Icon`. **static**
- **R4.** Names that the icons already show are not repeated in the row. They go in the hover card. **review**

## 5. Combat log

- **L1.** S2, S3 and S4 use one log component: one chronology, each round a collapsible summary row, "Expand all" in the header, and the outcome line at the end. **static**: one log renderer is referenced. RoundCards is removed.
- **L2.** Which rounds start open: S4 none; S2 the current round, following the bottom; S3 the last round.
- **L3.** Only the log scrolls. Nothing else on any surface needs scrolling at 1280×720 or larger. **layout + audit**

## 6. Layout

- **G1.** Spacing comes from `Design.Space`: 4, 8, 12, 16. Panel padding is 12. **static**
- **G2.** No two drawn elements overlap, unless one is the background of the other. **audit**
- **G3.** Everything is inside its panel and the panel is inside the window. This is checked at 1280×720, 1920×1080 and 3840×2160. **layout + audit**
- **G4.** Columns line up: the left edges in a column of rows match within 1 px. **audit**
- **P1.** Every panel has the same frame: `Ui/PanelFrame.cs`, flat `Panel` background, 1 px `Edge` border (2 px `Taken`
  when the turn could kill you), `Space.S` corners, a soft shadow. That covers the in-combat panel, both hover cards
  (the forecast's and a round's), the full-style chart, the end-of-combat summary and the takeover's panels (recap
  cards, act chart, the fight screen's sidebar and chart box) and the Share message with its "Get Spire Sync" box. No
  game StyleBox, no hover-tip bevel, no lifted nine-patch: the old paths (`UiTheme.MakePanel`/`RestylePanel`/
  `EnsurePanelStyle`, `GameAssets.NativePanel`) are deleted. Inner cards, tiles, highlights and buttons inside a panel
  may be their own `StyleBoxFlat`, with colours from `Design` tokens and corners from `Design.Space` (bars are pills,
  half their height). The only `StyleBoxTexture` is the game's scrollbar art. **static**
  (`EveryPanelFrameComesFromPanelFrame` scans every source file; `InnerCardsTakeTheirCornersFromDesignSpace`)
- **P2.** In combat there is one panel (S7). Its forecast column is on the left, the per-round chart on the right
  (most recent rounds that fit, then the coming enemy turn at the same damage per pixel), the HP bar under both.
  Forecast off leaves the chart alone in the frame; the compact chart off leaves the forecast alone. Same layout code
  (`ForecastLayout.Combat`, `RoundChart.BuildCombat`), sections removed. In co-op the forecast column is in the local
  player's row only, since the forecast is the local player's. A left click anywhere on the panel's frame toggles
  combat stats (`ForecastLayout.OpensStats`); a press that travels past `PanelDrag.MoveThreshold` (scaled with the
  panel) is a drag and never a click. Only clicks the game didn't take count (`ClickGuard`): the press and the
  release must both be on the panel with our control under the cursor (`GuiOwner`), so a potion's Drink / Discard,
  card selection or any game popup over the panel never toggles, drags or resizes it. The same holds for right-click. Two modes (config `combat_panel`, right-click on the
  panel toggles and remembers it; the forecast card's footer says so): "merged" (default) and "compact", the forecast
  alone: the number with "safe" or "HP" on one line and the HP bar under it, sized to that content (its width set
  by the widest number, "−99–99"), no "HP X to Y" line and no change chip; the change and a revive are in the hover
  card. In both modes a loss reads with one leading minus (U+2212, which both Kreon fonts carry; "-" if a font lacks
  it): "−9 HP", "−12–18 HP", "−12–18 +?"; nothing to lose (no hidden intent) is a green heart in
  the number's slot, the number's cap height, with no number or unit: the game's top-bar HP heart recoloured to
  `Healed` (R2), else a drawn heart in `Healed`; an unknown intent with 0 known keeps "0 +?". The hover card's "You lose" row and the
  chart's labels keep plain numbers. **layout** (`TheCombatPanelFitsAndKeepsItsSectionsApart`)
- **P3.** No layout shift in the in-combat panel. Its frame and every section are the same whether a change chip, a
  revive, "safe" or a lethal turn is showing: in merged the chip row and the HP line are always reserved and a revive
  replaces the HP line's text; compact draws neither (its rect is the same in every case), the chip's delta ellipsizes in a fixed slot, the unit ("HP" / "safe") follows the number's text
  inside the number's row, and the lethal border draws inside the frame. This round always has the chart's last column
  (empty until its first bar), so the forecast column appearing or going moves nothing. The scale has a floor: each
  side of the line spans at least a tenth of the local player's max HP and never under 10 damage
  (`RoundChart.ScaleFloor`), so one small early round doesn't fill the chart. **layout** (`TheCombatPanelNeverShifts`,
  `ColumnsStayPutWithOrWithoutTheForecastAndThisRoundsFirstBar`, `OneEarlyRoundDoesNotFillTheChart`)

## 7. Interaction

- **I1.** Hovering shows a hover card. Clicking opens or pins. C opens and closes. Nothing happens on hover alone except the card and highlights. **review** No text explains the UI ("click…", "hover…",
  "the wheel…"): headers hold their title and controls only (the log header is "Combat log" and "Expand all"), legends
  say what marks mean. The exception is the forecast card's footer naming the click (combat stats) and the right-click
  toggle, which have no other cue (`ForecastLayout.PanelHint`, one Small line at every size). Header text is never cut off (`LogHeaderFits` at every size, the act chart's legend).
- **I2.** Hover cards follow S6's layout. The title is the thing hovered, then one row per contribution, each with a bar. **review**

## How it is validated

1. **Unit tests (static and layout),** run in the existing test project. A token test scans the source for colour literals, font sizes, icon sizes and "→" outside `Ui/Design.cs`. Layout tests feed sample fights into each surface's layout code and assert B2-B5, G3 and T3 at three window sizes.
2. **In-game audit.** A dev-only config flag (`design_audit=true`) makes each surface write its drawn nodes to `design_audit.json`: rect, text, font size, colour and role. `scripts/design_audit.py` checks C1, T1-T3, B1, G2-G4 and reports each failure with the surface, element and rule ID.
3. **Screenshots.** For each surface, capture the screen in game and put it beside its mockup on the design canvas, for the review rules.

## Status (2026-12-24)

The unit tests are `tests/Design/DesignRulesTests.cs` (static) and `tests/Design/LayoutRulesTests.cs` (layout). The layout
code they check is pure: `Charts/SummaryLayout.cs` (S3), `Charts/CombatLogLayout.cs` (the shared log's columns),
`Charts/ScreenLayout.cs` (S2/S4 fight screen, S5 recap and its act chart, the back button), `Charts/ClassicLayout.cs` (the classic C view)
`Charts/RoundChart.cs` (S1 and the fight screen's chart) and `Forecast/ForecastLayout.cs` (S7 panel and hover). Every layout test runs at 1280×720, 1920×1080 and
3840×2160, at ui_scale 1 and 1.5, solo and with 2 or 4 players, plus a 40-round fight for the log.

Met and enforced by tests: C (no colour literal outside `Ui/Design*.cs`), C2 (taken bars are striped), C3 (text tokens on every panel token), T1
(every font-size helper floors at Small), T3 (nothing shrinks text to fit), R1 (no "→" in drawn text), L1, B6, G2 and
G3 for S2-S5, S7 and the chart, B2/B3 for the shared log (and the S7 hover, which draws its rows with the log's
`Charts/LogRowPainter.cs`), B4 for the summary's columns, B7 for the recap's act chart (1 fight, none, a full act, a
boss floor, 15 to 19 floors, floors before tracking, the act after a transition), R2 (the painter's badges draw no
text: a class icon in a ring, else a plain disc in the class colour; an enemy's room art or the intent sword; floor
labels are numbers), C1 on the log (rows, round headers and the fight screen's totals draw dealt in the dealer's class
colour, a round split by dealer; `Design.Dealt` only for a hit with no player behind it), C1 on the stat tiles (the
recap card's and the classic sidebar's DEALT tile is the player's class colour over `Design.TileOf`; HEALED and SAVED
keep their tokens), P1 (one flat frame on every panel), P2 (the in-combat panel, merged and compact: solo and 4 players, 1 and 14
rounds, forecast off, at every size and placement), P3 (no layout shift: chip, revive, safe, lethal, the forecast
column, this round's first bar; the scale floor), and S7's panel keeping out
of the game's build watermark (`ForecastLayout.Watermark`, the top-right corner) at every window size.

Not met yet, or only partly checked:

| Rule | Where | What is left |
|---|---|---|
| T (sizes are roles) | classic C view sidebar, S1 full chart, S6 hover cards | Still literal sizes; the static check covers the redesigned surfaces only (S3 branch, log, fight screen, recap, S7). |
| T2 | all | Needs the audit; not checked. |
| G1 | `DamageDetailView.Screens.cs` (recap cards, chart panel), `ScreenLayout.cs`, classic C view | Mockup px values remain (sidebar 280, chart 170/200, card widths). The static check covers the log and the summary only. |
| R3 | classic C view sidebar, recap cards, S6 | Icon sizes there are not yet `Design.Icon`. Checked for the log, the summary and the chart (icons snap to 16/20/28). |
| R1 data | `Tracking/Hit.cs`, `Tracking/LogText.cs` | The stored log's plain-text lines keep "→". Nothing draws them since the round cards went; excluded from the check with that reason. |
| S6 / I2 | hover cards | Not converted to the S6 layout; no layout test. |
| B1, C1, G4, T2 audit | all | `design_audit=true` and `scripts/design_audit.py` are not built. C1 is checked statically for the log only; the classic C view's "Top sources" sidebar still draws dealt in `Design.Dealt`. |


# Incoming Damage Forecast

An always-on overlay that previews how much HP you are likely to lose **this turn** — from
enemy intents, damage-over-time, Osty's absorption, and self-damage/Infection cards — rendered
as an HP-centric "threat bar" with a hover breakdown. Because some effects are conditional or
hidden, the estimate is a **min–max range**, never false-precise.

Part of the standalone Damage Charts mod; it reads game state read-only and never affects combat.

## What you see

A small, always-on, draggable panel (its own `CanvasLayer`, position persisted as a viewport
fraction, hidden whenever a menu/map/modal is open — same conventions as the damage chart).

```
        [ 10–14            HP ]     predicted HP loss (Display type); "+?" when an intent is hidden
        [ ██████████▓▓▓░░░░░░ ]     HP bar: survives (green), guaranteed loss, uncertain tail
        [ ▼6 (ring)(art)      ]     what last moved the number, gold, fades after ~5 s / at turn end
```

- **One number.** The predicted HP loss of the coming enemy turn: a range `min–max` when
  anything is uncertain, `+?` when an intent is hidden, `0 safe` in green when nothing gets through.
- **The bar is your current HP.** **Green** = HP that survives the worst case; **solid red** =
  guaranteed loss (range minimum); **faint red** = the uncertain tail up to the maximum.
- **The chip** names the last change: `▼6` / `▲6`, the class ring of the player who caused it
  and the card, power or relic art. It fades after a few seconds and clears when the turn ends.
- **Lethal.** When max loss ≥ current HP the border turns red; a revive (Fairy, Lizard Tail)
  is named under the bar.
- **Hover** the panel for the enemy turn drawn as one round of the combat log
  (`ForecastLedgerView`, rows by the log's own `LogRowPainter`): title `Enemy turn N · forecast`,
  a pinned gold `Changed` line (`Clownsh0es played Hibernate: 16 to 10`), **INCOMING AT YOU**
  rows on the left in red (each enemy attack with the intent sword and `×hits`, DoTs with their
  timing, self-damage cards *if played*, Infection, a hidden intent), **PREVENTED** rows on the
  right (your Block, allies' Block by giver, an ally's Tank or Intercept, Intangible, Osty, Wuppy,
  Tungsten Rod, Beating Remnant, Buffer, Regen as a note) and the total: `You lose X`, the
  prevented total and `HP a to b`. Incoming minus prevented is the guaranteed loss. The row
  behind the last change is highlighted. The hover stays hidden when there is nothing to list.

Model: `Forecast/ForecastLedger.cs` (rows and credits, pure), `Forecast/ForecastChange.cs`
(what changed it, pure), `Forecast/ForecastLayout.cs` (where things go, pure); all unit-tested
(`tests/Forecast/ForecastLedgerTests.cs`, `tests/Design/LayoutRulesTests.cs`).

## The forecast model

Computed fresh each `Tick` for the local player. Sources of HP loss:

| Source | Blockable? | Timing | Counts toward |
| --- | --- | --- | --- |
| Enemy attack intents | yes (block + Osty) | this turn | min (revealed) |
| Player DoTs: Constrict, Magic Bomb | yes (block) | end of turn | min |
| Player Poison | no | start of next turn, after the enemy turn | min |
| Infection cards held in hand | no | end of turn if held | min (guaranteed) |
| Self-damage cards ("take/lose … HP") | no | only if played | max only (conditional) |
| Hidden / unreadable intents | — | unknown | raises a `+?` flag, no fake number |

The player's own buffs never count as damage to them (The Bomb's number is turns left, not damage).

**After block and Osty**, in the game's order: Intangible caps each hit at 1, then Tungsten Rod
(1 less per hit) and Beating Remnant (at most 20 HP lost per turn, counting HP already lost this turn)
in relic-bar order, then Buffer cancels the next hit that still costs HP. Regen heals before the
enemy turn. If the turn is lethal but a Fairy in a Bottle or an unused Lizard Tail would revive the
player, the panel names it instead of pulsing.

**Mitigation.** Enemy attacks are absorbed by a combined pool of **player block + Osty
(block + HP)** — Osty is a damage sink standing in front of the player; overflow past the pool
reaches your HP. DoTs, Infection, and self-damage bypass this pool. The loss total is
order-independent, so the pool is applied as a single subtraction:

```
attackLoss   = max(0, totalAttackDamage − playerBlock − ostyPool)
minLoss      = attackLoss + guaranteedUnblockable        (DoTs + Infection)
maxLoss      = minLoss + conditional (self-damage-if-played, conditional attacks)
```

Hidden intents can't be bounded numerically, so they never inflate `max`; they only raise the
`+?` flag (and keep the turn from reading as `Safe`).

## Architecture

Four focused files, following the mod's existing patterns (all `static`, single instance):

- **`DamageForecast.cs`** — the pure calculator (`ForecastKind`, `ForecastItem`, `ForecastInputs`,
  `ForecastResult`, `DamageForecast.Compute`). Zero Godot/game dependencies, so it is the one
  unit-tested piece (`tests/DamageForecastTests.cs`, run with `dotnet test`).
- **`ForecastReader.cs`** — reflection-only reader that turns live combat state into a plain
  `ForecastInputs`. Never throws; anything it can't read degrades to "unknown" (hidden flag)
  rather than crashing combat.
- **`DamageForecastView.cs`** — the threat bar (draggable, poll-based mouse/hover).
- **`ForecastLedgerView.cs`** — the hover breakdown tooltip.

`DamageChartsMod.Tick` computes the forecast (in combat, non-blocking) and drives the views.

## Game-internal reflection map (the hard-won part)

All game access is by name via reflection so a game rename degrades gracefully. These are the
actual paths, discovered against the shipped `sts2.xml`/`sts2.dll` and confirmed at runtime — the
"obvious" guesses were mostly wrong, so they are recorded here to save the next person the dig.

- **Player HP / block:** `player.Creature` → `CurrentHp`, `MaxHp`, `Block`.
- **Enemy attack intent & damage:**
  `enemy.Monster` (a `MonsterModel`) → `NextMove` (a `MoveState`) → `Intents` (array of
  `AbstractIntent`; `SingleAttackIntent` / `MultiAttackIntent`). Filter by `IntentType == Attack`
  or type name containing `Attack`. Hit count is **`Repeats`** (not `Hits`/`Amount`).
  - **Damage is NOT a plain field.** `DamageCalc` is a `Func<>` that returns the *base* damage
    (`Decimal`), which under-reports once Strength/Vulnerable apply. Instead call
    **`intent.GetIntentLabel(targets, self)`** where `targets = enemy.CombatState.PlayerCreatures`
    and `self = enemy`; it returns a `LocString` whose formatted text is the exact on-screen number
    (modifiers baked in). Parse the first integer out of it.
- **Osty:** `player.IsOstyAlive`, `player.Osty` (a `Creature`) → `Block` + `CurrentHp` = the
  absorption pool.
- **Player DoTs:** `player.Creature.Powers` — match Bleed/Burn/Poison/Regret/Constrict-style names,
  amount from `Amount`/`Stacks`.
- **Hand:** `player.PlayerCombatState` (not `CombatState`, which is null on the Player) → `Hand`
  (a `CardPile`) → `.Cards`.
- **Card damage / self-harm:** card model `Damage`/`HpLoss`/`CalculatedDamage` are all `0` on the
  in-hand instance — the value only resolves in context. Use
  **`card.GetDescriptionForPile(PileType.Hand)`** to get the description with `{Damage:diff()}`
  resolved to a real number, then classify by text: `take/lose … damage/HP` is self-harm
  (attacks that "deal" are excluded); the number after take/lose is the amount.
- **Infection** (`MegaCrit.Sts2.Core.Models.Cards.Infection`) bites at end of turn while held
  ("At the end of your turn, if this is in your Hand, take N damage"), so it counts as guaranteed
  loss. Added to hand by `PhrogParasite`'s `INFECT_MOVE` (a `StatusIntent`, `IntentType=StatusCard`
  — no damage itself).

### Ally effects and where Block comes from (co-op)

Found against `sts2.dll` with ilspycmd; read in `Forecast/ForecastAllies.cs`.

- **The intent number already includes powers on you.** `AttackIntent.GetSingleDamage(targets, owner)` is
  `Hook.ModifyDamage(runState, combatState, target = the local player, dealer = the enemy, DamageCalc(),
  ValueProp.Move, null, null, ModifyDamageHookType.All, CardPreviewMode.None, out modifiers)`, floored at 0.
  `Hook.ModifyDamage` applies `ModifyDamageAdditive`, then `ModifyDamageMultiplicative` and
  `ModifyDamageMultiplicativeLate`, then `ModifyDamageCap`; `modifiers` lists the models that changed it.
  The reader reruns it with `Additive` only, takes each modifier's multipliers, and credits every
  `PowerModel` owned by you with a multiplier under 1 (and the cap) with what it took off, one at a time.
  If the rebuilt number differs from the game's, nothing is credited.
- **Tank:** card `Tank`, power `TankPower` on the tank; their allies get **`GuardedPower`**
  (`ModifyDamageMultiplicative` returns `DamageDecrease`, default 0.5, for powered attacks on its owner;
  `Applier` = the tank, removed if they die). Credited as "Tank" to the applier's slot.
- **Intercept:** card `Intercept` ("Redirect all incoming attacks that would be dealt to another player this
  turn to you"), power `InterceptPower` on the interceptor; the covered player gets **`CoveredPower`**
  (multiplier 0 for powered attacks; `Applier` = the interceptor; removed at the end of the enemy turn).
  The intent then shows 0 for you; the whole hit is credited to the interceptor. The reader reads an
  attack's reductions before deciding whether it counts, so an attack shown as 0 with something
  prevented is still listed (at 0) and credited (`IntentRules.Resolve(..., prevented)`).
- **Any other ally power** on you with a multiplier under 1 is credited the same way, by `Applier`.
- **Intangible:** `IntangiblePower`'s `ModifyDamageCap`.
- **Hibernate:** card `Hibernate`, `HibernatePower` ("This turn, your Frost grants ALL allies Block"). The
  ally's Frost orbs' end-of-turn Block (`FrostOrbBlock`: passive value with Focus) is counted toward you
  before the turn ends.
- **Lift / Demonic Shield / any ally card that gives you Block:** they call `CreatureCmd.GainBlock(target, …,
  cardPlay)`, so the combat history has a **`BlockGainedEntry`** (`Receiver`, `Amount`, `CardPlay`).
  Entries this turn (`HappenedThisTurn`) whose `CardPlay.Card.Owner` is an ally credit that ally, capped at
  your current Block.
- **Your own end-of-turn Block** is split by source: Plating, Feel No Pain (Ethereal exhausts), Orichalcum /
  Cloak Clasp / Ripple Basin and other relics, Frost orbs.
- Block is credited in order: your Block on hand, your end-of-turn sources, then allies', so an ally's row
  shows what their Block adds.

## Config (`STS2_DamageCharts.conf`)

- `forecast` (bool, default `true`) — enable the panel.
- `forecast_pos_x_frac` / `forecast_pos_y_frac` — persisted panel position.
- `forecast_debug` (bool, default `false`) — opt-in diagnostics: dumps the real intent / power /
  card member names and per-turn forecast values to the Godot log, for re-confirming the
  reflection map after a game patch.

## Gotchas & known limits

- **What the game doesn't tell us (hover credits).** Block from a relic, power or potion of an ally has no
  card in `BlockGainedEntry`, so it stays in "Your Block". Ally Frost Block under Hibernate is predicted from
  their orbs before the end of turn; if they evoke or channel later it changes. Attack rows name the enemy,
  not the move (the move's title isn't read). When the rebuilt intent number doesn't match the game's (a
  modifier that depends on more than target and dealer), Tank / Intercept / Intangible credits are dropped
  and the attack shows only the game's number.
- **Direct game calls.** The credits call a few game members by signature (`AttackIntent.DamageCalc`,
  `Hook.ModifyDamage`, `PowerModel.Owner` / `Applier`). They sit in `[NoInlining]` methods called inside a
  try (`SafeReductions`, `SafeAllyGivenBlock`), so a game update that renames one costs the credits, not the
  forecast. An enemy whose read throws marks the forecast hidden (`+?`) instead of dropping silently.
- **Rows keep their enemy.** Attack rows are keyed by the enemy's `Creature.CombatId`, so when one of two
  same-named enemies dies the change chip blames the right one. The chip reacts when either end of the
  loss range moves (MinLoss or MaxLoss).

- **Splitting enemies.** When a parent dies and spawns (e.g. Phrog Parasite → wrigglers) there is a
  frame with no living enemies. The mid-combat HUD hide uses a **live** fight-ending check (the
  game's own victory/defeat flags, or player-dead) rather than the sticky "all enemies dead"
  heuristic, so the overlay is not hidden for the rest of the fight. The sticky `_combatResolved`
  flag still drives the end-of-combat summary.
- **Multi-hit** damage is per-hit (from the label) × `Repeats`; verify occasionally against the
  on-screen number.
- **Self-damage attacks** ("Deal X. Take Y.") may pick the wrong number if `Y` isn't a literal in
  the resolved text — the common pure-self-harm cards (Infection, Offering-style) are correct.
- **Hidden intents** are surfaced honestly as `+?`, never guessed.
- The `GetDescriptionForPile` / `GetIntentLabel` calls are the same the game uses to render, so the
  forecast numbers should always match what the player sees on screen.

## Verification

No automated coverage for the game-coupled pieces (per the repo convention) — the calculator has
unit tests (`dotnet test tests/STS2_DamageCharts.Tests.csproj`); the reader and views are verified
manually: rebuild, copy the DLL into `mods/`, restart the game, and watch in combat (enable
`forecast_debug` to compare logged values against the screen).

See also `docs/superpowers/specs/2026-07-04-incoming-damage-forecast-design.md` (design) and
`docs/superpowers/plans/2026-07-04-incoming-damage-forecast.md` (implementation plan).

# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

A standalone damage analytics and incoming-damage forecast mod for **Slay the Spire 2** (a Godot/C#
game). In combat it shows a forecast of HP about to be lost (docked beside the player) and a hotkey-toggled
by-source breakdown; after combat, a summary right of the rewards list; out of combat, a run recap. The forecast
and a small always-on dealt/taken-per-round chart share one in-combat panel (`ForecastLayout.Combat`; the chart is
`DamageChartView` in embedded mode drawn over `DamageForecastView`'s frame, ending with the coming enemy turn from
`RoundChart.BuildCombat`); `show_bars`, `bars_style`, `forecast` and `combat_panel` ("merged" / "compact", toggled by
right-clicking the panel) remove sections. As the Necrobinder, a row under the HP bar shows what the turn costs Osty
(`ForecastResult.OstyHits` per attack; Bound Phylactery's icon as his badge), kept for the fight once he's known, and
the hover adds an AT OSTY section. Nothing in that panel may shift with the chip, a revive, "safe", lethal or
the forecast column (guideline P3). Every panel's frame is
`Ui/PanelFrame.cs` (flat, no game bevel). With `native_visuals` on (default) the game's own fonts and icons come via
`Ui/GameAssets.cs`. It reads game state directly and depends on no
other mod.

## Build & install

The build references the game's own assemblies (`sts2.dll`, `GodotSharp.dll`, `0Harmony.dll`) resolved
from your STS2 install — nothing proprietary is bundled. You must point `STS2GameDir` at the install;
the `.csproj` derives the platform-specific `data_*` subdir that actually holds the DLLs.

```bash
# macOS
GAME_DIR="$HOME/Library/Application Support/Steam/steamapps/common/Slay the Spire 2"
dotnet build STS2_DamageCharts.csproj -c Release -o out -p:STS2GameDir="$GAME_DIR"
cp out/STS2_DamageCharts.dll "$GAME_DIR/SlayTheSpire2.app/Contents/MacOS/mods/"
cp mod_manifest.json "$GAME_DIR/SlayTheSpire2.app/Contents/MacOS/mods/STS2_DamageCharts.json"
```

On Windows/Linux the `mods/` dir is directly under `$GAME_DIR`. See README.md for those paths.

For Steam Workshop publishing, `scripts/package-workshop.sh` builds Release, stages
`dist/workshop/content/`, and runs (or prints) MegaCrit's `ModUploader`. It must run locally with the
Steam client logged in — never CI. See the "Steam Workshop" section of README.md.

**Requires the .NET 9 SDK.** Unit tests cover the forecast calculator and the pure tooltip/run-aggregate logic (`tests/`, `dotnet test
tests/STS2_DamageCharts.Tests.csproj -p:STS2GameDir=...`); everything else is verified manually: rebuild,
copy the DLL into `mods/`, **restart the game** (mods load at startup), and watch in-game. Never overwrite
the DLL in place while the game runs (it is memory-mapped); stage it and `mv` it into place. `GD.Print("[STS2 Damage] ...")`
lines go to the Godot console/log; the mod self-disables after 5 consecutive per-frame exceptions.

## Architecture

Source layout: `DamageChartsMod.cs` at the root; feature folders `Tracking/`, `Charts/`, `Forecast/`, `Overlay/`,
`Stats/`, `Share/`, `Ui/`, `Common/`. Namespaces follow folders (`STS2_DamageCharts.<Folder>`); `tests/` mirrors them.

Entry point is `DamageChartsMod.Initialize()` (marked `[ModInitializer("Initialize")]`). It connects a
`SceneTree.ProcessFrame` callback (`Tick`), applies Harmony patches, and owns all global state. Everything
is `static` — this is a single mod instance.

**Two-signal capture model** (the central design idea — see the header comment in `DamageChartsMod.cs`):

1. **Amounts** come from subscribing to each `Creature.CurrentHpChanged` event (`OnHpChanged`). This is
   true post-block HP loss: player-creature drops = *taken*, enemy drops = *dealt*, heals ignored.
2. **Source attribution** comes from Harmony prefixes that run *just before* the HP change and stash a
   pending label/dealer/icon per target creature, consumed by `OnHpChanged`:
   - `DamagePrefix` on `CreatureCmd.Damage(...)` (the unique 6-param overload whose 2nd param is
     `IEnumerable<Creature>`, resolved by reflection in `ResolveDamageMethod`). Card hits use
     `cardSource.Title`; pet/summon hits credit the pet; otherwise falls back to the active-source stamp.
   - `PowerSourcePrefix` (`source_hooks`, on by default) patched onto the curated `DamageSourceHooks` list of
     damage-dealing power/relic/orb/potion hook methods (`TryApplyPowerSourceHooks`). It reads the model's
     own `Title`/icon and stamps `_activeSource` for the immediately-following `Damage` call. The stamp is only honored if
     "fresh" (`ActiveFresh()`, within ~1 frame) so a stale passive-relic stamp can't mislabel a later hit.
   - `DoomKillPrefix` pre-tags doomed creatures by reference, since Doom kills via an animation-delayed
     `CreatureCmd.Kill` where timing-based attribution would fail.

Unattributed non-card damage buckets as `"Unknown"` (`DamageChartsMod.UnknownSource`; `"Status"` before 1.7.6).

**Hotkey handling** is poll-based (`HandleHotkey` reads `Input.IsPhysicalKeyPressed`), not event-driven.
Because the game's `NHotkeyManager._UnhandledInput` would still open the deck on a bare `D`, two suppress
patches exist (`TryApplySuppressHook`): `SuppressPrefix` swallows the exact combo from the dispatcher, and
`DeckOpenPrefix` no-ops `NDeckViewScreen.ShowScreen` while our modifier is held. Hotkey spec is parsed from
config by `ParseHotkey` (default bare `c`; also accepts combos like `cmd+d` or bare `f9`).

**Data flow:** `DamageTracker` is the thread-safe accumulator — capture writes on the game thread under a
lock; the UI reads immutable `Snapshot()` (per-round bars) / `SourceSnapshot()` (by-source + combat log).
The views never touch tracker internals.

**Views** are pure Godot — they build native nodes on dedicated high-`Layer` `CanvasLayer`s and are driven
each `Tick`. Mouse interaction is poll-based (`UpdateMouse`/`TakeClick`/`TryGetHover`) because GUI input
doesn't reliably reach controls on these layers.
- `DamageChartView` — always-on draggable compact chart (position persisted as a viewport fraction).
- The per-round chart itself is shared: `Charts/RoundChart.cs` (pure, tested) lays it out (cells per player per round,
  70% bars stacked by source, taken below on one damage-per-pixel scale via `ChartScale`, peak gridlines, round
  numbers, hit cells) and `Charts/RoundChartPainter.cs` draws it through an `IRoundChartCanvas` over each view's
  pools. `DamageChartView` and the fight screen's sidebar both use it; change the look there, not in a view.
  Player colours come from `PlayerColors`: the website's class colours (`Ui/ClassColors.cs`), else the character's
  `NameColor`, else the seat palette, shaded for a repeated class; taken is `UiTheme.Red` (#FF5555).
- **Design tokens and rules**: every colour, type size, icon size and spacing value lives in `Ui/Design.cs` (pure:
  hex strings, `Type`, `Icon`, `Space`, `Split`) and `Ui/Design.Colors.cs` (the Godot colours); `UiTheme`,
  `LogPalette` and `ClassColors` read from it. The rules are `docs/superpowers/specs/2026-12-22-design-guidelines.md`
  (rule IDs C1, T3, B4, L1, G3 ...; its Status section lists what is not met yet). `tests/Design/DesignRulesTests.cs`
  scans the source (no colour literal outside `Ui/Design*.cs`, no "→" in drawn text, one log renderer, one per-round
  chart, font-size floors) and `tests/Design/LayoutRulesTests.cs` checks every surface's pure layout code
  (`SummaryLayout`, `CombatLogLayout`, `ScreenLayout`, `ClassicLayout`, `RoundChart`) at 1280×720, 1920×1080 and
  3840×2160: no overlaps, inside the panel and the window, text room. Labels are ellipsized, never shrunk, and never
  drawn below `Type.Small`.
- `DamageDetailView` — the hotkey-toggled breakdown. Two modes: a **full-screen takeover** when
  interactive, and a compact click-through **summary** over the rewards screen (wheel arrives through the
  `SuppressPrefix` input hook, not engine GUI callbacks). The summary (S3) is laid out by `Charts/SummaryLayout.cs`
  (pure; on the right, clear of the multiplayer player frames on the left, the top bar and the Proceed arrow; it scales
  like the Share button, gets shorter before it gets smaller; Share fight is a gold square in its title row, left of the close button): the Dealt and Taken columns as
  one-sided lists (bars from one x, the number left of the bar, names ellipsized with the full name in a hover card),
  potions as icons, then the same combat log as the fight screen, every round closed. The classic layout's
  log is that log too. The takeover draws the
  screens in `DamageDetailView.Screens.cs`, sized in mockup px (1440x810) times the viewport scale:
  - the **fight screen** (in combat, live on the last page; and a recap fight's click-through): sidebar split
    bars and the shared per-round chart (all rounds; rows from `FightRounds.ToChartRows`; rounds the log has scrolled
    away from dimmed), then the **combat log**: one column, a collapsible block per round in order, ending with the
    outcome line (`FightMeta.Outcome`, set at combat end, never written). A round's summary row has its taken | dealt
    split bar, the cards played (per player and source, edged in the class colour), the enemy hits and a line count;
    open, one line per merged hit with who / ability / target and a split bar on the same centre line. Every split
    bar (sidebar, summaries, lines) is `SplitAt`. The log is drawn by `Charts/CombatLogView.cs`, its columns by
    `Charts/CombatLogLayout.cs` (pure); the fight screen and the recap are placed by `Charts/ScreenLayout.cs` (pure). Stored fights open collapsed; live, the newest round is open and the
    log stays at its bottom. Hovering a chart round previews it open, clicking opens and highlights it; "Expand all" /
    "Collapse all" in the header; the wheel scrolls whole items, and only when the log overflows. The log's model is
    `Tracking/FightLog.cs` (pure: `RoundFold` fold state, items, windowed scrolling, summary groupings, the split
    scale, the outcome line) over `Tracking/FightRounds.cs` (pure): hits folded per round into icon rows keyed by
    (kind, who, ability, target), with ×N. Badges use the game's own art, resolved at runtime by
    `Ui/GameArt.cs` (pure path mapping mirroring the game's getters): a player is their class icon
    (`character_icon_<entry>`) in a ring of the class colour; an enemy (the game has no monster portraits) is the
    fight's room art, i.e. the boss's map icon (`EncounterModel.BossNodePath` + `.png`, else its `run_history` icon), the
    elite or the monster room icon; card sources show their portrait cropped to cover, a plain monster attack the
    attack intent. Every lookup falls back to the drawn badge (letter circle, initials square). `FightMeta` carries
    `EncounterId`/`BossNodePath` for this (never written to the runs file).
  - the **run recap**: player cards sized to their content (`RecapRows.FitCards`: top 8 sources with one or two
    players, top 4 with more, fewer only when space runs out) and the act chart below them (one slot per floor of
    the current act, `Tracking/ActChart.cs` + `ScreenLayout.ActChart`; fights fill their floor, other floors and
    floors ahead are dashed; boss / elite icons as markers), from `Tracking/RecapRows.cs` (pure: top N + "Everything else", share bars, the chart split,
    hover-card details). The mod passes `Run` (the
    `RunAggregate`), which now also keeps each fight's raw hits (`FightHits`), run-wide hit counts and
    potions, and `SourceByFight` for a source row's hover card.
  Hover regions and click targets are recorded while drawing (`_hot`) and read by `UpdateMouse`/`TryGetHover`;
  the mod shows the hover card via `ShowDetailTips`. `classic_detail: true` falls back to the old layout E
  (`RenderFull`: sidebar + scrolling round-card log).
- `DamageTooltipView` — hover popup near the cursor for a chart group: a round of the compact chart, or
  any `GroupDetail` the full view hands it (a round row, a recap source row or fight). It draws a `GroupDetail`
  (`Tracking/GroupDetail.cs`, pure: the model, per-round/per-fight builders and the group hit-test). Per-fight
  detail comes from `RunAggregate.FightDetail`, which keeps each fight's by-source breakdown plus a
  `FightMeta` (floor, encounter name, Elite/Boss, rounds) captured best-effort at combat start.

**Run stats file** (`Stats/RunStatsFile.cs`, pure; I/O in `TryWriteRunStats`): after each resolved combat
(single-player and co-op), the folded fight from `RunAggregate` is added to `<OS.GetUserDataDir()>/damage-charts/runs/<run_id>.json`
(format v1, spec in sts2-saves `docs/specs/2026-11-11-damage-stats-format.md`; the server rejects any key
not in the spec). `run_id` comes from `Stats/RunId.cs` (copied from the Run Library mod) over RunManager's private
`_startTime`, `RunState.Rng.StringSeed` and the players' `NetId`s. The same id keys the recap aggregate
(`RunAggregate.EnsureRun`), and a fight is written only if the run is unchanged at combat end.

**Live fight state** (`Live/`, pure; I/O in `BeginLive`/`ObserveLive`/`EndLive`): while a fight runs, `LiveWriter`
writes `<user dir>/damage-charts/live.json` (temp file + move, only when the round, side or numbers change; read
throttled by `LiveThrottle`) for the Spire Sync app to upload. The mod never makes network calls. Its `fight` is the
index the runs file will give the fight (`RunStatsFile.NextIndex`); "ended" is written only for a resolved fight the
runs file stored under that index (`LiveEnd.Stored`), since the server treats ended as final, and a failed ended
write is retried out of combat. Off with `run_stats_file`.

**Share button** (`Share/ShareButton.cs`; pure logic in `Share/ShareAction.cs` + `Share/AppStatus.cs`): a postfix on
`NGameOverScreen._Ready` (`TryApplyGameOverHook`) records the screen and picks its run id with `ShareRun.Pick`:
only when the screen's RunState is the live run (else no button; never the wrong run). `UpdateShare` in `Tick`
creates the button lazily and shows it while that screen is on top; a prefix on `NClickableControl.HandleMouse*`
keeps the game's buttons from reacting to presses over it. Pressing
it reads Spire Sync's status file (`spire-sync-status.json` in the user data dir, size-capped) and either opens
`spiresync://share/<run_id>` + copies `<server>/runs/<run_id>`, then re-reads the status file once a second
and follows its `share` entry for that run (`ShareAction.Follow`: waiting, shared, failed, 6 min timeout,
older app), or explains (app not running / signed out). No network calls of its own.
**Share fight** is the same class in a second mode (`ShareSpot.Summary`, in the end-of-combat summary's title row at
`DamageDetailView.SummaryShare`, its message inside `SummaryFrame`'s bottom) and a second button under Share run on the
game-over screen. Every Share button is an icon-only gold square with the share glyph (`ShareLayout.ShareGlyph`: an
open-top box with an arrow rising out of it) and a hover label with its name. It shares
`RunStatsFile.LastWritten` (the fight the last `AddFight` produced; cleared at combat start/end and on a failed
write), opens `spiresync://share/<run_id>?fight=<index>&floor=<floor>` (app needs `capabilities: ["share_fight"]`),
and copies `<server>/runs/<run_id>/fights/<index>` only when `ShareAction.FollowFight` sees the app confirm it
(polled about once a second, also while hidden, up to 5 minutes).

**Shared helpers:**
- `UiTheme` — palette matching the game's `StsColors`, font/panel-style capture from the live tree,
  resolution `Scale()`, and (gated by `debug_theme` config) diagnostic dumps of the game's UI nodes/styleboxes.
- `TextHelper.SafeGetText` — resolves the game's `LocString` getters to plain strings and strips rich-text
  tags; used everywhere a game title might be localized or might throw.

## Conventions & gotchas

- **The overlay must never break combat.** Capture hooks and `OnHpChanged` are wrapped in `try/catch` that
  swallow everything; `Tick` counts errors and tears down after 5 in a row rather than spamming Godot's logger.
- **Game internals are reached by reflection / `AccessTools.TypeByName` / name matching**, never hard
  references where avoidable — so the game can rename/move things without a hard crash. New "is a menu open?"
  checks go through `ResolveBlockers` + the `InstanceBool`/`InstanceMemberNotNull` helpers.
- The overlay hides itself when a game menu/modal/overlay is on top (`IsBlockingUiOpen`/`IsMenuOpen`/`IsMapOpen`).
- Config lives in `STS2_DamageCharts.conf` next to the DLL in `mods/` (auto-created on first run). Chart
  position and settings are written back by `SaveConfig` when the chart is dragged.
- Multiplayer: per-player slots throughout; the local player is found via `LocalContext.GetMe(runState)`.
- **Co-op Spectate** (`Forecast/SpectateLink.cs`): the forecast follows the watched teammate through the mod's public
  `SpectateBoard.IntentTarget(combatState)`, found by name (no reference; any failure leaves the forecast yours). The
  per-hit damage is always worked out here against the forecast's player (`ForecastReader.OwnIntentDamage`), never
  via `AttackIntent.GetSingleDamage`, which the mod patches to answer for the watched player. Watching: frame edged in
  their colour, their name on the HP line, the hover worded for them, the chart's coming-turn column in their row; the
  Osty row only ever comes from your own forecast (P3), and the forecast check measures your own turns only.
  Spectate raises the teammate's played card to ZIndex 3 under the game's NPlayerHand, and Godot sorts ZIndex
  across the canvas before tree order, so while the summary or the breakdown shows `Overlay/HandLayerGuard.cs` lowers
  the hand by its cards' highest ZIndex, at least 3 (restored when the view hides); nothing else is moved.
- Forecast self-damage powers come from `Forecast/SelfDamagePowers.cs`, a table mirroring each power's code (when it
  hits, stacks or damage value, blockable), not from their text. After a game update run
  `scripts/audit-self-damage-powers.sh`: it fails when a power that damages its owner is missing from the table (or a
  listed one is gone). Powers not in the table are still read from their text and logged once as
  `not in SelfDamagePowers`.

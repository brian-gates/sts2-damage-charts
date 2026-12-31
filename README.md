# Damage Charts — Slay the Spire 2 mod

A standalone damage analytics and incoming-damage forecast mod for [Slay the Spire 2](https://store.steampowered.com/app/2868840/).

**[Subscribe on the Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3753047703)** to install it.

- **Incoming-damage forecast** (always on in combat, docked beside your character): the HP you are
  about to lose this turn and what you'll be left at, as a range when something is uncertain. Counts
  enemy intents, damage over time, Infection and self-damage cards, Block, Osty and Wuppy, Buffer, Intangible,
  Tungsten Rod, Beating Remnant, Regen, and end-of-turn Block
  (Plating, Orichalcum, Cloak Clasp, Frost orbs, and an ally's Frost while their Hibernate is up); ignores enemies that will die to Poison before they act. A thin
  HP bar previews the loss. Shows a green heart when nothing can hurt you and pulses when the turn can kill
  you; when a Lizard Tail or Fairy in a Bottle would revive you, it names it instead of pulsing. Hover it for the per-round HP-lost history and an itemized list of sources.
  As the Necrobinder, a second, smaller bar under yours shows what the turn costs Osty ("Osty −8", his HP), red
  with a skull when it would kill him; the hover lists his hits by attacker.
- **Damage Out | In / Round**: a small always-on chart beside the forecast, in the same panel: damage dealt (up)
  vs taken (down, striped) for the most recent rounds that fit, ending with the coming enemy turn as a dashed bar
  at the same scale (its round number in gold). One small early round doesn't fill the chart: each side spans at
  least a tenth of your max HP. Click anywhere on the panel (the number, the HP line, the bar or the chart) for combat
  stats; drag it to move it (a press that travels a few px is a drag, never a click). Clicks the game handles, like a
  potion's Drink button over the panel, are left to the game. Right-click the panel to switch
  to the forecast alone (`combat_panel`). Hover a player's bar for that round's breakdown, the dashed bar for
  the forecast's breakdown. Players are drawn in the website's class
  colours (Ironclad, Silent, Defect, Regent, Necrobinder; other characters keep the game's own colour), a second
  player of the same class in a shade of it. `show_bars: false` leaves the forecast alone in the panel, `forecast:
  false` the chart alone; `bars_style: "full"` swaps in the larger chart in its own panel.
  With [Co-op Spectate](https://steamcommunity.com/sharedfiles/filedetails/?id=3808076656), watching a teammate
  shows their forecast, matching the intents the mod redraws for them: the panel's border turns their colour and the
  HP line starts with their name (`spectate_forecast: false` keeps it yours).
- **Combat stats** (hotkey, default **C**): a full-screen fight screen. A sidebar shows each player's damage
  taken | dealt as a split bar and the same per-round chart as in combat, over every round of the fight (hover a
  player's bar for the round's breakdown and to preview that round in the log, click it to open the round there). Beside it, the
  **combat log**: one column, a block per round from first to last, ending with how the fight ended ("Gremlin Nob
  dies · Victory in 6 rounds"). Each round starts as one summary row: the round's taken | dealt bar, the cards
  played (edged in the player's class colour), the enemy's hits (sword, target, amount) and how many lines it has.
  Click it to open the round: one line per hit with who (the player's class icon, or for an enemy the boss's map
  icon or the elite or monster room icon), the card art, power, orb or attack icon and the target, then the hit on
  the same centre line as the totals: HP lost in red to the left, damage dealt in blue to the right. Repeated hits
  merge into one line with ×N; hover a line to see the names and each hit. "Expand all" opens every round; the
  wheel scrolls the log when it is taller than the screen. In combat the current round is open at the bottom.
  Card and pet hits are always named, and so is much of the damage from powers (Poison, Thorns), relics and
  potions; the rest shows as `Unknown`. A hit your Buffer cancelled shows as its own line, with the HP it saved.
- **End-of-combat summary**: a compact version right of the rewards list after each fight (clear of the player frames on the left in multiplayer): dealt and taken by
  source, potions used, and the same collapsible combat log, every round closed (click one to open it). Hover a source or a log line
  for its card. C hides and shows it until you move on.
- **Run recap**: the same hotkey out of combat (e.g. on the victory/death screen) opens a run-wide recap,
  laid out like Spire Sync's run page. Each player gets a card with dealt / taken / healed / saved tiles,
  block (plus absorbed, when a pet like Wuppy or Osty took hits for you), the potions used as their icons ("×N" when
  used more than once, "+N" past the card's width; hover one for its name), and their top
  sources dealt and taken (8 each with one or two players, 4 with more) plus an "Everything else" row. Each bar shows that source's share of the
  player's total. Below that, the act chart has one slot per floor of the current act: each fight shows dealt above
  the line and taken below, boss and elite fights are marked with their icons, and floors without a fight or still
  ahead are dashed. Hover a source row, "Everything else" or a fight for details. Click a fight
  to open its fight screen (with arrows to the previous and next fight).
- **Share** (victory and death screens): a Share button (a gold square with the share icon; hover it for its
  name) that makes the run public on
  [Spire Sync](https://spiresync.app/) and copies its link. Works with Spire Sync 0.3.3 or later,
  running and signed in; otherwise the button says what to do (open Spire Sync, or sign in to it). The
  mod itself makes no network calls: it reads the status file Spire Sync keeps in the game's user data
  folder and hands the run to the app.
  **Share fight** shares a single fight: each fight has its own page on Spire Sync with its hit-by-hit
  log and a link preview. The button sits in the end-of-combat summary's title row, left of its close button
  (its messages show inside the summary), and on the victory and death screens under Share for the run's last fight. It copies the fight's link as soon as Spire Sync
  confirms the fight has reached the site (needs a Spire Sync version that shares fights; an older one
  is asked to update).
- **Game-native look**: uses the game's own fonts, icons, hover-tip frames, scrollbars and shaders
  (loaded from your install, never bundled). Optional **big-moment effects** reuse the game's own
  damage-number and flash VFX.
- Single-player and multiplayer (per-player colors). Reads game state directly — no dependency on any
  other mod.

## Screenshots

| | |
|---|---|
| ![Incoming forecast and the Out / In round chart beside the Ironclad](docs/screenshots/rounds.jpg) | ![Forecast warning that the next hit is lethal](docs/screenshots/lethal.jpg) |
| Forecast with its HP preview, and the round chart above it | A turn that can kill you: the forecast goes red |
| ![End-of-combat summary beside the rewards list](docs/screenshots/summary.jpg) | ![Forecast on turn 1 against two Nibbits](docs/screenshots/forecast.jpg) |
| End-of-combat summary: dealt and taken by source, potions, combat log | Turn 1 of a fight |

Taken with the settings of the time, before `source_hooks` was on by default: the summary's `Status`
row is the Fire Potion's damage, which is now named.

## Requirements

- A copy of **Slay the Spire 2** installed (the build references the game's own assemblies; nothing
  proprietary is bundled or redistributed here).
- The **.NET 9 SDK** to build the mod from source.

## How it works

- **Amounts** come from subscribing to each `Creature.CurrentHpChanged` event (true post-block HP
  loss). Player-creature drops = taken; enemy drops = dealt; a pet's drops from enemy hits = absorbed;
  heals and block are totaled separately.
- **Source attribution** comes from a Harmony prefix on the central `CreatureCmd.Damage(...)`: card
  hits use `cardSource.Title`, pet hits credit the pet. A curated list of the game's damage-dealing
  power/relic/orb/potion hooks (found by a static call-graph sweep of `sts2.dll`) stamps the source for
  the hit that follows (`source_hooks`, on by default); damage it can't place is labeled `Unknown`.
- **Potions used** come from a postfix on `CombatHistory.PotionUsed`.
- **The forecast** reads intents, powers, relics and the hand through reflection each frame, read-only.
- **Startup freeze workaround**: with any mod loaded, the game's Sentry shutdown can hang startup; the
  mod skips that native call (see [KNOWN_ISSUES.md](docs/KNOWN_ISSUES.md)).

## Build & install

The project resolves the game's DLLs (`sts2.dll`, `GodotSharp.dll`, `0Harmony.dll`) at build time
from your STS2 install. Point `STS2GameDir` at that install. The build is the same on every
platform; only the install path and the `mods/` location differ.

### macOS

```bash
GAME_DIR="$HOME/Library/Application Support/Steam/steamapps/common/Slay the Spire 2"
dotnet build STS2_DamageCharts.csproj -c Release -o out -p:STS2GameDir="$GAME_DIR"
MODS_DIR="$GAME_DIR/SlayTheSpire2.app/Contents/MacOS/mods"
cp out/STS2_DamageCharts.dll "$MODS_DIR/"
cp mod_manifest.json "$MODS_DIR/STS2_DamageCharts.json"
```

### Windows

```powershell
# Adjust to your Steam library; the .csproj defaults to D:\SteamLibrary\... if unset.
$GameDir = "C:\Program Files (x86)\Steam\steamapps\common\Slay the Spire 2"
dotnet build STS2_DamageCharts.csproj -c Release -o out -p:STS2GameDir="$GameDir"
copy out\STS2_DamageCharts.dll "$GameDir\mods\"
copy mod_manifest.json "$GameDir\mods\STS2_DamageCharts.json"
```

### Linux

```bash
GAME_DIR="$HOME/.steam/steam/steamapps/common/Slay the Spire 2"
dotnet build STS2_DamageCharts.csproj -c Release -o out -p:STS2GameDir="$GAME_DIR"
cp out/STS2_DamageCharts.dll "$GAME_DIR/mods/"
cp mod_manifest.json "$GAME_DIR/mods/STS2_DamageCharts.json"
```

Then launch the game and enable **Damage Charts** in **Settings → Mods** (accept the consent dialog
on first launch). Restart the game after replacing the DLL — mods load at startup.

## Steam Workshop

### Players

Subscribe to **Damage Charts** on the [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3753047703) and it installs automatically — no manual file
copying. Enable it in **Settings → Mods** and restart the game.

### Maintainers (publishing)

Publishing uses MegaCrit's official [`sts2-mod-uploader`](https://github.com/megacrit/sts2-mod-uploader),
which talks to Steam directly — so it runs **locally with the Steam client open and logged in**, never
in CI. The workspace lives in `dist/workshop/` (`workshop.json`, `image.png`, and the gallery in `previews/`, each under 1 MB); built content is staged
into `dist/workshop/content/` (git-ignored).

```bash
# One-time: download the uploader (osx-arm64) from the sts2-mod-uploader releases page,
# place the binary at ./tools/ModUploader (git-ignored), or set $MODUPLOADER.

# On Apple Silicon the downloaded binary is unsigned and macOS will SIGKILL it ("Killed: 9").
# Ad-hoc sign it once:
codesign --force --sign - tools/ModUploader

# Build, stage content/, and upload (or print the upload command if the CLI isn't found):
./scripts/package-workshop.sh
```

First run **creates** the Workshop item with the visibility set in `workshop.json` (starts `private`)
and writes `dist/workshop/mod_id.txt` — **commit that file** so later runs update the same item.
After the first publish, subscribe in-client and verify the overlay loads in a run, then flip
`visibility` to `public` (in `workshop.json` or on the Workshop page) and re-run the script.

## Config — `STS2_DamageCharts.conf` (next to the DLL in `mods/`)

```json
{
  "enabled": true,
  "hotkey": "c",
  "forecast": true,
  "native_visuals": true
}
```

- `hotkey`: a bare key like `c` (the default) or `f9`, or modifier+key, e.g. `cmd+d`, `shift+d`, `alt+d`, `ctrl+d`.
- `forecast`: set `false` to hide the incoming-damage forecast.
- `spectate_forecast`: set `false` to keep the forecast yours while Co-op Spectate watches a teammate.
- `forecast_anchor`: `"player"` (default) docks the forecast beside your character; dragging it switches
  to `"free"` and remembers the spot.
- `summary_on_combat_end`: set `false` to skip the end-of-combat summary.
- `run_recap`: set `false` to disable the out-of-combat run recap (the hotkey then only toggles the
  in-combat breakdown).
- `classic_detail`: set `true` to use the pre-1.8 full view (source columns plus a scrolling combat log)
  for combat stats and the recap, instead of the fight screen and player cards.
- `show_bars`: **default `true`.** Set `false` to hide the always-on Damage Out | In / Round chart.
- `bars_style`: `"compact"` (default), the chart inside the in-combat panel beside the forecast, or `"full"` for the
  larger one in its own panel (dragged freely).
- `combat_panel`: `"merged"` (default) shows the forecast and the compact chart in one panel; `"compact"` shows the
  forecast alone: the number (a loss reads "−9 HP") and the HP bar in a small panel (hover it for what changed and any revive). Right-click the panel in combat to switch; the choice is saved. In either mode a left click on the panel
  opens combat stats (compact has no chart, so this is its way in). The forecast card's footer reminds you of both
  ("Click: combat stats · Right-click: compact").
- `bars_anchor`: no longer used. The compact chart is part of the in-combat panel, which goes where the forecast
  goes; the full chart is always placed freely. Old values are kept in the file and ignored.
- `bars_scale`: a number (default `1.0`, range `0.75` to `2.5`) that sizes the full chart on top of `ui_scale`.
  Dragging the grip in its bottom-right corner sets it and remembers it. The compact chart follows the panel's size.
- `ui_scale`: a number (default `1.0`) that scales every panel (text and spacing) on top of the automatic
  resolution scaling. Bump it (e.g. `1.25`) if text reads too small.
- `native_visuals`: **default `true`.** Set `false` for the original flat look.
- `vfx_moments`: **default `false`.** Set `true` for the game's own VFX on a new biggest hit, a fully
  blocked enemy turn, and a new top damage source.
- `source_hooks`: **default `true`.** Attributes damage-over-time and relic/orb/potion hits by name
  (Poison, Doom, Thorns, …) instead of the generic `Unknown`, via a curated set of patched hooks.
  Some effects that deal their damage after an animation still show as `Unknown`. Set `false` to turn
  the hooks off.
- `run_stats_file`: **default `true`.** After each finished combat (single-player and multiplayer) the
  mod saves that fight's stats (floor, encounter, rounds, and per player: damage dealt and taken by source, healing,
  Block, damage your pet absorbed, HP your Buffer saved, potions) to `damage-charts/runs/<run id>.json` in the game's user data folder
  (`~/Library/Application Support/SlayTheSpire2` on macOS, `%APPDATA%\SlayTheSpire2` on Windows), for
  Spire Sync to upload. The file also notes rounds where the incoming-damage forecast was off, and the game version,
  so the forecast can be improved. Set `false` to stop writing the file.
  While it is on, the mod also writes the current fight's live state to `damage-charts/live.json` for the Spire
  Sync app: each player's character, HP, Block and damage totals and the enemies' HP and intents (in co-op, your
  teammates' Steam IDs and numbers too, so the group can watch). Turning the setting off stops that too, and
  hides the Share run and Share fight buttons, since both link to pages built from this file. The mod never goes
  online itself. (Spire Sync can still upload the game's own run history; that is the app's own setting.)

Changes to `hotkey`, `show_bars`, `vfx_moments` and `run_stats_file` are picked up live (within about half a second);
the rest apply the next time the game starts.

## License

MIT — see [LICENSE](LICENSE).

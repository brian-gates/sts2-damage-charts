#!/usr/bin/env bash
# Lists every power in the game whose code damages its owner (CreatureCmd.Damage / LoseHp / LoseMaxHp aimed at an
# "...Owner" creature) and checks each against the forecast's table, Forecast/SelfDamagePowers.cs. Run it after a game
# update: it fails when a power hurts its owner but is neither in the table nor in LEFT_OUT below, and when a table
# entry no longer exists in the game. Needs ilspycmd (dotnet tool install -g ilspycmd).
#
#   scripts/audit-self-damage-powers.sh [path/to/sts2.dll]
set -euo pipefail

repo="$(cd "$(dirname "$0")/.." && pwd)"
dll="${1:-$HOME/Library/Application Support/Steam/steamapps/common/Slay the Spire 2/SlayTheSpire2.app/Contents/Resources/data_sts2_macos_arm64/sts2.dll}"
[ -f "$dll" ] || { echo "sts2.dll not found: $dll" >&2; exit 2; }
ilspy="${ILSPYCMD:-$(command -v ilspycmd || echo "$HOME/.dotnet/tools/ilspycmd")}"
# Homebrew's .NET may be newer than the tool targets.
export DOTNET_ROLL_FORWARD="${DOTNET_ROLL_FORWARD:-Major}"

out="$(mktemp -d)"
trap 'rm -rf "$out"' EXIT
"$ilspy" -p -o "$out" "$dll" >/dev/null

python3 - "$out/MegaCrit.Sts2.Core.Models.Powers" "$repo/Forecast/SelfDamagePowers.cs" <<'PY'
import glob, os, re, sys

powers_dir, table_file = sys.argv[1], sys.argv[2]

# Powers whose code damages an "...Owner" creature that the forecast deliberately leaves out, and why.
LEFT_OUT = {
    "StranglePower": "hurts per card the player plays (like a self-damage card); not forecast yet",
    "GalvanicPower": "an enemy's buff; hurts the player per Galvanized card they play; not forecast yet",
    "SleightOfFleshPower": "the player's buff; hurts the enemy (power.Owner) the player debuffs",
}

table = set(re.findall(r'\["(\w+)"\]\s*=\s*new\(', open(table_file).read()))

def bodies(src):
    # Every method (hooks and the helpers they call, such as Poison's Trigger).
    for m in re.finditer(r'(?:public|private|protected|internal)\b[^;{}=()]*?\b(\w+)\([^)]*\)\s*\{', src):
        depth, i = 1, m.end()
        while depth and i < len(src):
            depth += {'{': 1, '}': -1}.get(src[i], 0)
            i += 1
        yield m.group(1), src[m.end():i]

found = {}
for path in sorted(glob.glob(os.path.join(powers_dir, '*.cs'))):
    src = open(path).read()
    for hook, body in bodies(src):
        for call in re.finditer(r'CreatureCmd\.(Damage|LoseHp|LoseMaxHp)\(((?:[^()]|\((?:[^()]|\([^()]*\))*\))*)\)', body):
            args = [a.strip() for a in re.split(r',(?![^()]*\))', call.group(2))]
            # The target is the owner itself ("base.Owner", "power.Owner", "cardPlay.Card.Owner.Creature"), not
            # something reached through it ("base.Owner.CombatState.HittableEnemies").
            if len(args) > 1 and re.search(r'\bOwner(?:\.Creature)?$', args[1]):
                found.setdefault(os.path.basename(path)[:-3], f"{hook}: {call.group(1)}({', '.join(args[1:4])})")

unknown = sorted(t for t in found if t not in table and t not in LEFT_OUT)
gone = sorted(t for t in table | set(LEFT_OUT) if t not in found)

for t, what in sorted(found.items()):
    status = "table" if t in table else "left out" if t in LEFT_OUT else "NEW"
    print(f"{status:9} {t:28} {what}")
for t in unknown:
    print(f"\nNEW: {t} damages its owner but is not in SelfDamagePowers or LEFT_OUT; read its code and add it.")
for t in gone:
    print(f"\nGONE: {t} is listed but no longer damages its owner in this game version; check and remove it.")
sys.exit(1 if unknown or gone else 0)
PY

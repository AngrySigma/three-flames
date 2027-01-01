# Godot scene checks

Use Bash on Linux from the repository root with the [build prerequisites](../../DEVELOPMENT.md#build-from-source). Set `GODOT` to the Godot 4.5.1 .NET editor executable. Run setup once, then any section in the same shell. On the shared VM, put setup and the selected checks in one script and queue it once through `scripts/jobq` in the workspace.

Each Godot check must exit cleanly and print `PASS`. **Use fresh temporary saves.** The scripts commit actions and overwrite checkpoints. Run each section in order, including reloads. The menu and header tests require separate Linux profiles under `/tmp`.

```bash
set -eu
game="$PWD/src/Tavern.Game"
tests="$PWD/tests/Tavern.Game.Tests"
export XDG_DATA_HOME="$(mktemp -d /tmp/flames.XXXXXXXX)"
unset HEADER_PREFIX MENU_SHOTS RABER_PREFIX
"$GODOT" --headless --path "$game" --import
dotnet build "$game/Tavern.Game.csproj"

run_godot_check() {
    local scenario=$1
    shift
    "$GODOT" --headless --path "$game" --audio-driver Dummy \
        --script "$tests/$scenario.gd" "$@"
}
```

## Watches and music

Use real time for mixer checks. The delayed case deliberately crosses both chalkboard cues in one frame. Check [effect timing and music routing](../../src/Tavern.Game/audio/README.md) when changing transitions.

```bash
scratch="$(mktemp -d)"
run_godot_check watch --max-fps 60 -- --save "$scratch/town.json"
run_godot_check watch --max-fps 60 -- --load "$scratch/town.json"
run_godot_check watch --fixed-fps 1 -- --save "$scratch/delayed.json" --delayed

save="$scratch/music.json"
run_godot_check music --max-fps 60 -- --save "$save"
run_godot_check music --max-fps 60 -- --load "$save.preparing"
run_godot_check music --max-fps 60 -- --load "$save"
run_godot_check music --max-fps 60 -- --load "$save.before"
run_godot_check music --max-fps 60 -- --save "$save.news" --world-news-preview
run_godot_check music --max-fps 60 -- --load "$save.news" --check-news-save
run_godot_check music --max-fps 60 -- --load "$save.news" --check-news-history
```

The music script selects resumed preparation and interrupted dispatch by filename suffix. For a mixer stress run, repeat the first two watch calls on a fresh save with `--max-fps 90 --time-scale 1.4`.

## Desktop menu

Run both launches without game arguments. The second verifies saved audio settings, Continue, recovery and shutdown.

```bash
export XDG_DATA_HOME="$(mktemp -d /tmp/flames-menu.XXXXXXXX)"
MENU_RELAUNCH=0 run_godot_check menu --fixed-fps 20
MENU_RELAUNCH=1 run_godot_check menu --fixed-fps 20
```

## Notice letter

These graphical launches capture the read and unread states. Check the [frame clearances](../../src/Tavern.Game/art/town/chrome/README.md) at each size.

```bash
for size in 1280x720 2560x1440 2880x1800
do
    export XDG_DATA_HOME="$(mktemp -d /tmp/flames-header.XXXXXXXX)"
    printf 'Captures in %s\n' "$XDG_DATA_HOME"
    for pass in 0 1
    do
        HEADER_RELAUNCH="$pass" HEADER_PREFIX="$XDG_DATA_HOME/$size" \
            "$GODOT" --path "$game" --audio-driver Dummy --fixed-fps 20 \
            --resolution "$size" --script "$tests/header.gd"
    done
done
```

## The inherited inn

The second run advances 34 watches and saves a pending visit. The last two verify history and resuming Raber without advancing time.

```bash
save="$(mktemp -d)/inn.json"
run_godot_check inn --fixed-fps 20 -- --save "$save"
run_godot_check inn --fixed-fps 20 -- --load "$save"
run_godot_check inn --fixed-fps 20 -- --load "$save" --history
run_godot_check inn --fixed-fps 20 -- --load "$save.raber" --raber
```

## Rumours in the Great hall and Library

```bash
scratch="$(mktemp -d)"
run_godot_check rumours --fixed-fps 20 -- --seed 18 --save "$scratch/porter.json"
run_godot_check rumours --fixed-fps 20 -- --load "$scratch/porter.json"
run_godot_check rumours --fixed-fps 20 -- --seed 8 --save "$scratch/baggage.json"
run_godot_check rumours --fixed-fps 20 -- --seed 3 --save "$scratch/market.json"
```

## Adventurer traits

The second run forces four traits to exercise wrapping and scrolling on Katryne’s sheet.

```bash
scratch="$(mktemp -d)"
run_godot_check traits --max-fps 60 -- --layout-fixture --save "$scratch/base.json"
python3 - "$scratch" <<'PY'
import json
from pathlib import Path
import sys
folder = Path(sys.argv[1])
save = json.loads((folder / "base.json").read_text())
save["state"]["personalities"]["fighter"] = (1 << 6) | (1 << 8) | (1 << 21) | (1 << 25)
(folder / "four.json").write_text(json.dumps(save))
PY
run_godot_check traits --max-fps 60 -- --layout-fixture --load "$scratch/four.json"
```

## Spell availability

Keep the checkpoint basenames. The script uses them to select the expected spells, load limits and information visible while away.

```bash
scratch="$(mktemp -d)"
dotnet run --project "$tests/SpellFixtures" -- "$scratch"
for stage in known study away
do
    run_godot_check spells --max-fps 60 -- --load "$scratch/$stage.json"
done
run_godot_check spells --max-fps 60 -- --layout-fixture --save "$scratch/cleric.json"
```

## Beneath Sterzing

Seed 6 checks discovery. The two generated saves provide reproducible routes for revisits. Run the crossing check on the returned Adit party’s save.

```bash
scratch="$(mktemp -d)"
run_godot_check beneath --fixed-fps 20 -- --seed 6 --save "$scratch/rumours.json"
dotnet run --project "$tests/BeneathFixtures" -- "$scratch"
run_godot_check beneath --fixed-fps 20 -- --load "$scratch/adit.json" --expedition
run_godot_check beneath --fixed-fps 20 -- --load "$scratch/adit.json"
run_godot_check beneath --fixed-fps 20 -- --load "$scratch/adit.json" --crossing
run_godot_check beneath --fixed-fps 20 -- --load "$scratch/reed.json" --expedition --reed
run_godot_check beneath --fixed-fps 20 -- --load "$scratch/reed.json" --reed
```

## Reifenstein

```bash
save="$(mktemp -d)/castle.json"
run_godot_check reifenstein --fixed-fps 20 -- --seed 4 --save "$save"
run_godot_check reifenstein --fixed-fps 20 -- --load "$save"
```

For targeted checks, append one of these flags to the reload command with a disposable copy of the indicated checkpoint.

| Flag | Required checkpoint |
| --- | --- |
| `--overdue` | Overdue quarry party, mobile hire and stored rope |
| `--warned` | Pending departure that will deliver a warning |
| `--warning` | Delivered warning, available hire and supplies. Add `--lead` if the report named the Lime yard |
| `--ending` | Authorized departure that will trigger the final release on entry |

## A watch at The Three Flames

Copy the checkpoints before playing. Each case immediately rereads its own saved conversation history in a new process. The reread must use zero watches.

```bash
scratch="$(mktemp -d)"
dotnet run --project "$tests/PersonaFixtures" -- "$scratch"
cp "$scratch/roster.json" "$scratch/dance.json"
cp "$scratch/roster.json" "$scratch/kitchen.json"
cp "$scratch/combined.json" "$scratch/bench.json"
check_conversation() {
    local path="$scratch/$1.json"
    shift
    run_godot_check personas --fixed-fps 20 -- --load "$path" "$@"
    run_godot_check personas --fixed-fps 20 -- --load "$path" "$@" --reread
}
check_conversation roster
check_conversation pair --pair
check_conversation combined --combined
check_conversation dance --dance
check_conversation kitchen --dance --alternate
check_conversation bench --combined --alternate
```

## Visual review

For captures, omit `--headless` in the helper and use an existing output directory. Set `MENU_SHOTS` to that directory for menu captures. Use a unique filename prefix within it for `RABER_PREFIX` (inn), `HEADER_PREFIX` (rumours), or `--output PREFIX` after the game arguments (personas and Reifenstein).

For outfit checks, compare an ordinary female adventurer, marksman or polearm hire using portrait 2 across recruitment, roster, party, departure and memorial. Relaunch with `THREE_FLAMES_ALTERNATE_OUTFITS=1` to see portrait 3. Portrait 1 and the named cast should stay unchanged.

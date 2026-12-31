# Godot watch checks

Run with the Godot 4.5.1 .NET editor from the repository root. Set
`GODOT` to the editor executable. The tests commit actions and overwrite
their temporary saves.

```sh
set -eu
game="$PWD/src/Tavern.Game"
testfile="$PWD/tests/Tavern.Game.Tests/watch.gd"
save="$(mktemp -d)/town.json"
"$GODOT" --headless --path "$game" --import
dotnet build "$game/Tavern.Game.csproj"
for mode in save load
do
    "$GODOT" --headless --path "$game" --audio-driver Dummy --max-fps 60 \
        --script "$testfile" -- "--$mode" "$save"
done
"$GODOT" --headless --path "$game" --audio-driver Dummy --fixed-fps 1 \
    --script "$testfile" -- --save "$(mktemp -d)/delayed.json" --delayed
```

All three runs should print `PASS watch`. The first checks preparation, cumulative
inn earnings, repeated pointer, keyboard and controller input, and the first
dawn payment. It closes with the ledger pending. The second resumes the
ledger, checks a visit, rumours and recruitment, then pages through two days
in Notices → Daily accounts. The last run simulates a one-second frame that
crosses both board cues while the action is still playing. Both cues must
start once on that frame after the action stops. The [music regression](../../src/Tavern.Game/audio/README.md)
also exercises dispatch, rejection and the separate illustrated news queue.

All six actions play at normal pitch at 0 seconds and last at most 0.45
seconds. The visual wipe starts at 0.20 seconds. Chalk and dust still move
at half speed. The wipe sound starts at 0.47 seconds and writing starts
with the new lettering at 0.84 seconds. Both recordings play at normal
pitch and may overlap each other. Each run checks that the action has
stopped before the board sounds and all effects stop before the next
watch. The vignette fades out by 1 second. Controls unlock when lettering
finishes around 1.64 seconds.

The save and reload runs measure the sample gap on separate action and
board buses. Music stays outside the capture and no recording is saved.
Godot fades a stopped player through the next mixer block. If an effect
is still playing when its slot ends, the following cue starts on schedule
with a 25 ms silent lead-in to keep that fade clear of the new recording.
For a stress check, repeat save and load with a fresh path and replace
`--max-fps 60` with `--max-fps 90 --time-scale 1.4` to outrun the audio
driver and exercise consecutive stops.

For visual review, open The Three Flames in a fresh campaign. Run the inn
twice and watch the tray settle and the chalk lettering change. The second
watch also brings the evening light. Pass twice and read the first day's
ledger before continuing. Opening notices and reading past accounts leaves
the clock unchanged.

## Adventurer traits

Use the editor and build above. These checks use the seed 5 layout fixture
in a fresh temporary directory. The first inspects Katryne's assigned
trait. The second loads a copy with four traits, checks the wrapped effects,
scrolls to the last row below equipment and closes the sheet. No player
save is needed.

```sh
set -eu
game="$PWD/src/Tavern.Game"
testfile="$PWD/tests/Tavern.Game.Tests/traits.gd"
scratch="$(mktemp -d)"
"$GODOT" --path "$game" --headless --audio-driver Dummy --max-fps 60 \
    --script "$testfile" -- --layout-fixture --save "$scratch/base.json"
python3 - "$scratch" <<'PY'
import json
from pathlib import Path
import sys
folder = Path(sys.argv[1])
save = json.loads((folder / "base.json").read_text())
save["state"]["personalities"]["fighter"] = (1 << 6) | (1 << 8) | (1 << 21) | (1 << 25)
(folder / "four.json").write_text(json.dumps(save))
PY
"$GODOT" --path "$game" --headless --audio-driver Dummy --max-fps 60 \
    --script "$testfile" -- --layout-fixture --load "$scratch/four.json"
```

Both runs should print `PASS traits`. For visual review, launch with
`-- --layout-fixture --load "$scratch/four.json"` and open The Three Flames
→ Rooms → Katryne Blome. Check Night Owl, Afraid of the Dark, Superstitious
and Thrifty, then scroll through equipment and wages. The portrait,
attributes and Close and Talk buttons stay fixed. A taller window or
shorter typeface can fit the details without a scrollbar.

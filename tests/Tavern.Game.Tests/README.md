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
```

Both runs should print `PASS watch`. The first checks preparation, cumulative
inn earnings, repeated pointer, keyboard and controller input, and the first
dawn payment. It closes with the ledger pending. The second resumes the
ledger, checks a visit, rumours and recruitment, then pages through two days
in Notices → Daily accounts. Each transition checks its three sound players,
the chalk shader and vignette timing. The [music regression](../../src/Tavern.Game/audio/README.md)
also exercises dispatch, rejection and the separate illustrated news queue.

The wipe starts at 0.20 seconds. The chalk animation, dust and both chalk
sounds run at half speed. The new text starts at 0.84 seconds and controls
unlock when the lettering finishes around 1.64 seconds. The action sound,
tray bounce, vignette and landscape keep their original pace. The vignette
fades out by 1 second while writing continues.

For visual review, open The Three Flames in a fresh campaign. Run the inn
twice and watch the tray settle and the chalk lettering change. The second
watch also brings the evening light. Pass twice and read the first day's
ledger before continuing. Opening notices and reading past accounts leaves
the clock unchanged.

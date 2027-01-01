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

All three runs should print `PASS watch`. The first checks free cancellation, cumulative
inn earnings, repeated pointer, keyboard and controller input, and the first
dawn payment. It closes with the ledger pending. The second resumes the
ledger, checks a visit, rumours, recruitment and a one-watch dispatch, then pages through two days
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

For visual review, acknowledge the opening and enter The Three Flames. Run the inn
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

## Spell availability

After the Godot import and build above, run from the repository root.
Use a fresh scratch directory each time. Entering preparation changes the
study save. SpellFixtures uses the shallow pointcrawl fixture, a funded
market and seed 357. Only the study copy starts with five long poles in storage.

```sh
set -eu
game="$PWD/src/Tavern.Game"
testfile="$PWD/tests/Tavern.Game.Tests/spells.gd"
scratch="$(mktemp -d)"
dotnet run --project tests/Tavern.Game.Tests/SpellFixtures -- "$scratch"
for stage in known study away
do
    "$GODOT" --path "$game" --headless --audio-driver Dummy --max-fps 60 \
        --script "$testfile" -- --load "$scratch/$stage.json"
done
"$GODOT" --path "$game" --headless --audio-driver Dummy --max-fps 60 \
    --script "$testfile" -- --layout-fixture --save "$scratch/cleric.json"
```

Expect four `PASS spells` lines. To inspect fresh copies at either
2560 × 1440 or 2880 × 1800, launch with `-- --load "$scratch/known.json"`
or the corresponding study or away file. Open The Three Flames → Rooms →
Lucia Zetl. Both spells are known at tick 2. At tick 5 Detect Magic has one
copy ready and Enlarge is unprepared. At tick 7 the sheet awaits a report
and omits copy counts and readiness. Scroll from traits to equipment and
wages. The attributes, portrait and Close button should stay fixed.

From the tick 5 tavern, prepare an expedition with Lucia alone. In Supplies,
add Long poles. The manifest shows Detect Magic ready with two, blocked by
load with three or four, and an unavailable casting preview with five.
Remove three and review departure to see readiness restored. For the
cleric check use `-- --layout-fixture` and open Mogens Pedersen in Rooms.
Check Protection, the Bless balance, holy water and the level requirement
for miracles.

## Beneath Sterzing

After import and build, run these six checks in order from the repository
root under the shared job queue. The discovery check uses a fresh campaign.
The other checks replay two disposable pre-depth campaigns, matching the
legacy journeys in MegadungeonTests. Modern parties can return from an
initial visit without any deep route to revisit.

```sh
set -eu
scratch="$(mktemp -d)"
beneath_sterzing_check() {
    "$GODOT" --path "$PWD/src/Tavern.Game" --headless --audio-driver Dummy \
        --fixed-fps 20 --script "$PWD/tests/Tavern.Game.Tests/beneath.gd" -- "$@"
}
beneath_sterzing_check --seed 6 --save "$scratch/rumours.json"
dotnet run --project tests/Tavern.Game.Tests/BeneathFixtures -- "$scratch"
beneath_sterzing_check --load "$scratch/adit.json" --expedition
beneath_sterzing_check --load "$scratch/adit.json"
beneath_sterzing_check --load "$scratch/adit.json" --crossing
beneath_sterzing_check --load "$scratch/reed.json" --expedition --reed
beneath_sterzing_check --load "$scratch/reed.json" --reed
```

Expect six `PASS Beneath Sterzing` lines. The first run gathers rumours until
both entrances appear in the Library and regional map. Neither discloses
underground geography. Each expedition run starts over with one rumour,
offers improved terms to the first two applicants, sends the mobile hires
with nine torches and eight rations from the fixture's stores, and saves after
departure. The manifest shows nine watches of light. For lamps see Reifenstein.
Reloading waits for the account and opens the reported routes. Both parties
should have reached Engine Cradle. Each then follows a reported route to
Kiln Bank in fewer watches. Expect 15 then 8 watches via Trestle Adit and
12 then 6 via Reed Mouth. The latter dispatch crosses dawn, so dismiss the
daily account before passing another watch. The crossing check
uses the returned Trestle Adit party's save. Reed Mouth shares its reports
but offers no onward target until the connection is known. Switching there
must clear a Kiln Bank order.

## Notice letter

Run two normal launches against a fresh profile for each window size. The
second launch inserts two pending reports and an older quiet note into
that disposable profile. Never use a player save.

```sh
set -eu
for size in 1280x720 2560x1440 2880x1800
do
    export XDG_DATA_HOME="$(mktemp -d)"
    for pass in 0 1
    do
        HEADER_RELAUNCH="$pass" HEADER_PREFIX="$XDG_DATA_HOME/$size" \
            "$GODOT" --path "$PWD/src/Tavern.Game" --audio-driver Dummy \
            --fixed-fps 20 --resolution "$size" --script "$PWD/tests/Tavern.Game.Tests/header.gd"
    done
done
```

Look for six `PASS header` lines. Each profile contains a read and a new
letter screenshot. The letter should clear the rope and date, and Menu
should clear the currency. The checks exercise mouse input, N, Enter,
Escape, closing history, pending popups and opening Menu.

## The inherited inn

Use the combined campaign build with the five Keeper notices. Follow
the import and build steps above, then run from the repository root.

```sh
set -eu
game="$PWD/src/Tavern.Game"
testfile="$PWD/tests/Tavern.Game.Tests/inn.gd"
save="$(mktemp -d)/inn.json"
inn_check() {
    "$GODOT" --path "$game" --headless --audio-driver Dummy --fixed-fps 20 \
        --script "$testfile" -- "$@"
}
inn_check --save "$save"
inn_check --load "$save"
inn_check --load "$save" --history
inn_check --load "$save.raber" --raber
```

Expect four `PASS inn` lines. The first run leaves the welcome pending.
The second reloads it and passes 34 watches in the Great hall, continuing
through each morning account. The third checks history after acknowledgement.
The last reload resumes a copy saved during Raber's visit. It starts at the
receipt, retains the date and files all seven lines once on End conversation.
No cast member is recruited by this route.

To inspect the trial dates at 2560 × 1440 and 2880 × 1800, start a fresh
campaign. Check the opening before the first watch and enter The Three
Flames. Pass watches until Raber visits on day 2 in the afternoon and
Paracelsus on day 4 in the afternoon. The plays arrive in the evenings
of days 5 and 9. Raber has three selectable replies and End conversation.
Each other card opens at its first line with one OK button.
Reading and acknowledging leave the date unchanged. After the
second performance, N opens the five entries in reverse order alongside
any other notices. Scroll back to the beginning and check the exchange
about the linen. None of these five scenes should offer a hire.

## Rumours in the Great hall and Library

Run this on disposable saves from the repository root.

```sh
scratch="$(mktemp -d)"
rumours_check() {
    "$GODOT" --path "$PWD/src/Tavern.Game" --headless --audio-driver Dummy \
        --fixed-fps 20 --script "$PWD/tests/Tavern.Game.Tests/rumours.gd" -- "$@"
}
rumours_check --seed 18 --save "$scratch/porter.json"
rumours_check --load "$scratch/porter.json"
rumours_check --seed 8 --save "$scratch/baggage.json"
rumours_check --seed 3 --save "$scratch/market.json"
```

The first run opens the porter lead, an empty result and three hearings
including a repeat. The fourth watch hands off to the dawn ledger and a
visitor before showing the result. Check all five hearings again on reload.
The last two runs exercise the other castle lead and market gossip without
a map grant. Reading history and changing pages never advance the clock.

## Reifenstein

After importing and building the game, run both steps in order from the
repository root under the shared job queue. The second step advances the
disposable save and finishes with an ordinary quarry dispatch.

```sh
set -eu
scratch="$(mktemp -d)"
reifenstein_check() {
    "$GODOT" --path "$PWD/src/Tavern.Game" --headless --audio-driver Dummy \
        --fixed-fps 20 --script "$PWD/tests/Tavern.Game.Tests/reifenstein.gd" -- "$@"
}
reifenstein_check --seed 4 --save "$scratch/town.json"
reifenstein_check --load "$scratch/town.json"
```

Look for two `PASS Reifenstein` lines. The first run checks that only Thuins
appears in the Library, map and orders. It hires at improved terms, checks
empty stores, buys two flasks at the Market, gathers a castle rumour and
buys lanterns, a torch and rations on separate visits. Cancelling a loaded
draft must preserve the campaign. Check empty lantern, torch fallback,
oil alone, stock limits and reserves before reviewing each entry watch.
It checks the timed order across changes of goal, rejects premature disclosure
and dispatches for a morning entry. The second reads the saved forecast and
waits for the dated account, checks the witnessed camp and entry, reopens
Orders via the notebook, then sends a party to Thuins without castle orders.
Library → All journals includes both trips, newest first. Library → destination
→ Journals shows that destination alone. Back to Library restores the site.
The save must stay unchanged throughout this reading.

An optional legacy search check uses `reifenstein_check --load COPY --overdue`
with a disposable copy of the old quarry tick 7 capture fixture. It needs one
overdue expedition, one mobile hire and a rope in storage. The test cancels
from the packed search, opens the same journal entry again and confirms a
dark search in one watch.

On a graphical run, add `--output /path/to/prefix` to each step with a distinct
prefix to capture the reviewed screens. Use a disposable save with a delivered
warning, available hire and supplies for the optional `--load SAVE --warning`
check. It exercises explicit authorization, withdrawal, destination reset and
a second dispatch. `--warned` on a copy of the first pending departure stops
the second step after the Library if the scenario is set up to deliver that
warning.

For controlled fixtures only, add `--lead` to `--warning` when the report
also named the Lime yard. Use `--load SAVE --ending` on a pending authorized
departure set up to trigger the final release on entry. These options check
the UI for a reported goal and campaign closure. They do not generate or
alter the fixture.

## A watch at The Three Flames

Use the import and build steps above, then run from the repository root.
Generate the checkpoints in a fresh temporary directory. Each first play
overwrites its own checkpoint and the reread starts a new Godot process.

```sh
set -eu
game="$PWD/src/Tavern.Game"
tests="$PWD/tests/Tavern.Game.Tests"
saves="$(mktemp -d)"
dotnet run --project "$tests/PersonaFixtures" -- "$saves"
conversation_check() {
    checkpoint="$saves/$1.json"
    shift
    "$GODOT" --headless --path "$game" --audio-driver Dummy --fixed-fps 20 \
        --script "$tests/personas.gd" -- --load "$checkpoint" "$@"
}
cp "$saves/roster.json" "$saves/dance.json"
cp "$saves/roster.json" "$saves/kitchen.json"
cp "$saves/combined.json" "$saves/bench.json"
conversation_check roster
conversation_check roster --reread
conversation_check pair --pair
conversation_check pair --pair --reread
conversation_check combined --combined
conversation_check combined --combined --reread
conversation_check dance --dance
conversation_check dance --dance --reread
conversation_check kitchen --dance --alternate
conversation_check kitchen --dance --alternate --reread
conversation_check bench --combined --alternate
conversation_check bench --combined --alternate --reread
```

Expect twelve `PASS conversations` lines. The watch counts for the six
plays are 5, 1, 1, 2, 2 and 1. Each reread uses zero. The roster and pair
checkpoints use ordinary bundled seed 36. The combined checkpoint uses
funded seed 88 and the four fixed recruit traits from
`TavernSceneTests` to queue all four volunteers across successive mornings. All introductions,
departures, conversations and returns use application commands.

- **roster** opens Rooms → Juliana. Talk twice on the same morning,
  spend five watches together and talk freely at the cap. Device changes
  from 13 (+1) to 12 (+2) for the new Juliana profile. Older rosters with
  Intelligence 12 retain 14 (+0) to 13 (+1). Read the last shared watch under Library → All journals →
  Conversations. Check that the eight entries survive reload.
- **pair** checks that Juliana is unavailable while away. Run the inn
  for a watch. Mogens and Juliana return with a friendship exchange.
  Their effect should precede the dawn accounts and return report.
- **combined** spends one watch with Mogens while Katryne and Juliana
  return. The last line leads straight to the rivalry through Next
  conversation. Both exchanges should be available on reload.
- **dance** and **kitchen** start from roster, pass two watches,
  acknowledge The Judge’s Donkey and talk to Juliana in the evening.
  Check both reply buttons, cancel
  with Cancel or Escape and try a stale answer before reopening. The
  first path dances in the hall. The alternate path goes to the kitchen.
  Each costs zero extra watches. Only the chosen path appears in history.
- **bench** takes the second reply to Mogens in the combined case.
  The two replies each grant one level before the same pair scene.

The test reads the expected lines from the checkpoint's own book. It
compares opening, selected answer and continuation in order and checks
for italic narration in play and in the Journal. To check a v1 campaign,
use fresh roster, pair and combined checkpoints from `cea443c` with
the first six calls. Those saves play linear dialogue without a menu.

For private visual review use a fresh checkpoint, omit `--headless`,
set `--resolution 2560x1440`, `2880x1800` or `1280x960` and append
`--output /path/to/existing/directory/prefix` to the play arguments.
The script saves JPEGs at the sheet, dialogue, effect and history steps.

## Desktop menu

After import and build, run both launches together on Linux from the repository
root under the shared job queue. The test only runs with disposable user data
under /tmp. Leave game arguments empty to take the ordinary desktop route.

```sh
set -eu
export XDG_DATA_HOME="$(mktemp -d /tmp/three-flames-menu.XXXXXXXX)"
for MENU_RELAUNCH in 0 1; do
    export MENU_RELAUNCH
    "$GODOT" --path "$PWD/src/Tavern.Game" --headless --audio-driver Dummy \
        --fixed-fps 20 --script "$PWD/tests/Tavern.Game.Tests/menu.gd"
done
```

Look for two `PASS desktop menu` lines. The first launch exercises empty
saves, the looping title, Settings from both menus, keyboard adjustments,
separate mute and levels, New Game, the opening notice, save, Resume, Esc,
advance, cancel, load and confirmed replacement. The second launch checks
restored levels, Continue, a pending notice and recovery of the previous afternoon. Both
window close and the menu Quit button must exit cleanly. For a
graphical check, omit `--headless` and export `MENU_SHOTS` pointing to an
existing output directory to capture the eight menu screens.

## Ordinary hire outfits

With a female Fighter, Cleric, Magic-User, Specialist, Marksman or Polearm
using portrait 2 or the former 3, check that the applicant, roster, party,
departure and memorial use the same second portrait. Repeat with
`THREE_FLAMES_ALTERNATE_OUTFITS=1` in the launch environment to show
outfit 3. This local preference leaves portrait 1 and the named cast
unchanged. Unset the variable to return to the default on the next launch.

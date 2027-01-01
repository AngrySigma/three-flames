# Title and town music

The title, six location themes and two world news recordings loop
from the start of each file. The expedition theme repeats during preparation.

| Location or event | Recording |
| --- | --- |
| Title and its submenus | embers_on_the_flagstone.ogg |
| Sterzing by day, including shops and the Rathaus | the_wind_blows_softly.ogg |
| Sterzing during the Night watch, including town visits | midnight.ogg |
| The Three Flames and ordinary rooms | lively_tavern.ogg |
| Graveyard and memorial accounts | memories_of_the_hill.ogg |
| Library, journals and conversation history | mystery.ogg |
| Regional map in the Library | harbor_after_dusk.ogg |
| Prepare expedition, review and departure | the_adventure_begins.ogg |
| A Stranger on the Pass | old_mansion.ogg |
| The Keep Beneath the Snow | ghost.ogg |

[TownMusic.cs](../adapters/TownMusic.cs) plays at the original speed and a
linear music level of 0.5. A full transition takes 1.5 seconds. When the
destination changes during a fade, the incoming theme gains power while
the other voices keep their current proportions. Silent loops pause until
the next visit. Moving between rooms with the same theme keeps the same
playback position.

Entering preparation starts The Adventure Begins. The player loops the
full recording from zero through changes to the draft, review and rejected
dispatches. Confirmation disables looping on that same player. The last
1.5 seconds of the current pass blend into the Library journal, with a shorter
fade if confirmed near the end. Cancelling spends no time and starts the
fade back to the room where preparation opened.
Changing musical locations or opening a scored report interrupts departure.
Loading a preparation save starts the expedition theme. Loading after
dispatch plays the current location. No music state is saved.

## Main menu recording

[Embers on the Flagstone (Full version) by kaazoom](https://pixabay.com/music/celtic-embers-on-the-flagstone-full-version-medieval-tavern-rpg-music-616112/)
was supplied under the [Pixabay Content License](https://pixabay.com/service/terms/).
The 48 kHz stereo loop lasts 121.684 seconds. Its 1.4-second crossfade
brings the opening strings in under the final bass note. The mix matches
the tavern at −20 LUFS. Keep the recording within the game.

## Volume controls

Open Settings on the title or in the town menu. Music and Sound effects
have independent sliders. Use Left and Right for one percentage point,
Tab to move focus and Back or Esc to return. The Music bus carries all
themes, departure and news. The Effects bus carries all action, wipe and
chalk recordings. At 100% each bus has unity gain. At 0% it is muted.
Adjusting a slider leaves the playback position and crossfade untouched.

The game reads `user://audio.json` before playback and saves changes
immediately. Each key (`Music`, `Effects`) accepts an integer from 0 to
100. A missing or invalid level defaults to 100. Changing towns or
loading an earlier snapshot leaves these local preferences in place.

## Illustrated reports

[KeeperViews.cs](../adapters/KeeperViews.cs) maps each world event key
to a picture and an optional cue. Omit the cue for an illustration that
leaves the current music playing. Opening a scored notice starts its cue
at zero and cancels any departure. OK blends into the next score or the
current location. Reading history leaves the music alone. Reloading a
pending notice starts its cue again.

For a local walkthrough after import and build, run
`"$GODOT" --path src/Tavern.Game -- --world-news-preview`. Acknowledge
A Stranger on the Pass, The Keep Beneath the Snow and an ordinary road
notice in order. Press N to review all three. Both the opening report and
its history entry keep the stranger’s name, profession and destination
private. The original pass illustration and Old Mansion still use the same
event key. No watch is spent and the preview adds no campaign dates.
To test persistence, add `--save /path/to/fresh.json`, dismiss the
first notice, quit and launch with just `--load /path/to/fresh.json`
after the separator.

## Playback regression

Run [music.gd](../../../tests/Tavern.Game.Tests/music.gd) from the repository
root with Godot 4.5.1 .NET. Set GODOT to the editor executable. Use only a
fresh temporary directory since the test commits actions to its saves.

```sh
set -eu
game="$PWD/src/Tavern.Game"
testfile="$PWD/tests/Tavern.Game.Tests/music.gd"
save="$(mktemp -d)/town.json"
"$GODOT" --headless --path "$game" --import
dotnet build "$game/Tavern.Game.csproj"
run_music_check() {
    "$GODOT" --headless --path "$game" --audio-driver Dummy --max-fps 60 --script "$testfile" -- "$@"
}
run_music_check --save "$save"
run_music_check --load "$save.preparing"
run_music_check --load "$save"
run_music_check --load "$save.before"
run_music_check --save "$save.news" --world-news-preview
run_music_check --load "$save.news" --check-news-save
run_music_check --load "$save.news" --check-news-history
```

Each run should print `PASS music`. The first run checks the preparation
fade, a loop during review, a rejected empty draft, cancellation and
uninterrupted dispatch. It saves copies during preparation and before
reopening it. The next three runs check a late dispatch from a resumed
preparation, Night after dispatch and interruption by navigation.
The last three runs cover a mid-fade dismissal, reloading the pending keep,
looping Ghost, restoring the town and reading the acknowledged history.
Listen through the boundaries on a sound device to judge the mix.

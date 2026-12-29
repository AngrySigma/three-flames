# Town music

These seven Ogg Vorbis recordings are supplied by the owner. The six location
themes loop from the start of the file. The departure cue plays once.

| Location or event | Recording |
| --- | --- |
| Sterzing by day, including shops and the Rathaus | the_wind_blows_softly.ogg |
| Sterzing during the Night watch, including town visits | midnight.ogg |
| The Three Flames, ordinary rooms and expedition preparation | lively_tavern.ogg |
| Graveyard and memorial accounts | memories_of_the_hill.ogg |
| Library | mystery.ogg |
| Regional map in the Library | harbor_after_dusk.ogg |
| Committed expedition departure | the_adventure_begins.ogg |

[TownMusic.cs](../adapters/TownMusic.cs) plays at the original speed and a
linear music level of 0.5. A full transition takes 1.5 seconds. When the
destination changes during a fade, the incoming theme gains power while
the other voices keep their current proportions. Silent loops pause until
the next visit. Moving between rooms with the same theme keeps the same
playback position.

A successful dispatch starts the departure cue from the beginning. Its
last 1.5 seconds crossfade back to the location theme. Changing musical
locations interrupts it. Loading a save selects the appropriate location
theme without replaying the departure. No music state is saved.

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
run_music_check --load "$save"
run_music_check --load "$save.before"
```

Each run should print `PASS music`. The first run saves a copy just before
departure. The next two runs exercise the Night watch after dispatch and
a departure interrupted by navigation. The checks use real players and
UI signals, including a rejected empty draft. They seek near the end of
the departure and Midnight recordings to check completion and looping.
Listen through the boundaries on a sound device to judge the mix.

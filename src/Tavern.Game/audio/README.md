# Game audio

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

**Main menu recording**

[Embers on the Flagstone (Full version) by kaazoom](https://pixabay.com/music/celtic-embers-on-the-flagstone-full-version-medieval-tavern-rpg-music-616112/)
was supplied under the [Pixabay Content License](https://pixabay.com/service/terms/).
The 48 kHz stereo loop lasts 121.684 seconds. Its 1.4-second crossfade
brings the opening strings in under the final bass note. The mix matches
the tavern at −20 LUFS. Keep the recording within the game.

[TownMusic.cs](../adapters/TownMusic.cs) routes these Ogg recordings to Music. [Watch effects](watch/README.md) use the separate Effects bus.
<!-- The desktop packager copies everything before the TownMusic link and all of watch/README.md into Licenses/Music.txt. -->

Keep imported loops at offset zero and pitch at 1. Only the expedition recording has import looping disabled. Preparation and review enable looping on the player. Dispatch releases the current pass and blends its end into the Library. Cancellation, navigation and scored reports can interrupt it. Music uses linear gain 0.5 and a 1.5 s crossfade.

[KeeperViews.cs](../adapters/KeeperViews.cs) maps world events to illustrations and optional scores. A pending scored notice restarts its track on reload. History leaves the current music playing. After import and build, preview both events with `"$GODOT" --path src/Tavern.Game -- --world-news-preview` from the repository root.

[AudioSettings.cs](../adapters/AudioSettings.cs) saves `Music` and `Effects` independently in `user://audio.json`. Values are integer percentages from 0 (muted) to 100 (unity). Missing or invalid values default to 100. Preferences persist across campaigns.

[WatchTransition.cs](../adapters/WatchTransition.cs) starts one action at 0 s, the wipe sound at 0.47 s and chalk at 0.84 s. Actions end by 0.445 s. Only wipe and chalk may overlap. Both must finish by 1.64 s. A forced stop adds a 25 ms lead-in to the next cue for the mixer fade. Keep 44.1 kHz mono 16-bit PCM, unity gain and normal pitch. Disable normalization and looping.

Run the [watch and music checks](../../../tests/Tavern.Game.Tests/README.md#watches-and-music) for timing and the [desktop menu checks](../../../tests/Tavern.Game.Tests/README.md#desktop-menu) for settings. Listen on a sound device to judge the mix.

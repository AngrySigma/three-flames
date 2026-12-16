# Placeholder music

Both pieces come from OpenGameArt under [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/).

| File | Source | WAV loop | Gain before encoding |
| --- | --- | --- | --- |
| `general.ogg` | [Mystical RPG Maker Town Theme](https://opengameart.org/content/mystical-rpg-maker-town-theme) by symphony | `symphony - mystical town 01.wav` | −2.3 dB |
| `tavern.ogg` | [Medieval: The Bard’s Tale](https://opengameart.org/content/medieval-the-bards-tale) by RandomMind | `Loop_The_Bards_Tale.wav` | −6 dB |

To replace either track, overwrite the corresponding Ogg Vorbis file, keep its
`.ogg.import` file with Loop enabled, and let Godot reimport it. Update the credit
above. The current files use stereo 44.1 kHz Vorbis at quality 3 and about
−18 LUFS each. Use seamless loops with similar loudness.

[TownMusic.cs](../adapters/TownMusic.cs) sets the playback level and the 1.5-second
crossfade. The tavern track continues across rooms. Each track pauses when silent
and resumes where it left off.

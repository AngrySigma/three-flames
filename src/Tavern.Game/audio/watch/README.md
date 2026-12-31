# Watch transition sound effects

All eight effects allow use in a commercial game. The six recordings below
are [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/). The
other two were synthesized for this project. None requires third-party
attribution or a fee. These notes cover only the eight watch effects.

## Playback

Use 44.1 kHz mono 16-bit PCM, unity gain, normal pitch, no normalization or
loop. One action plays at 0.00 s. All actions end by 0.445 s. Keep the action
silent before and throughout the wipe and lettering. Play the wipe at 0.47 s
and the chalk at 0.84 s. Those two can overlap. Both finish before the 1.64 s
transition ends. The WAVs incorporate the intended timing of the slower chalk
animation, so pitch scaling would make the strokes last too long.

## Recorded sources

Freesound licences checked on 31 December 2026. Voluntary credits and original
source pages are listed below. All extracts were converted to mono, band-pass
filtered, faded at the edges, levelled and exported to PCM. Times identify the
cuts in the original recordings. Only the sand was slowed, to 5/7 of its source
speed, to soften the high-frequency rattle.

| File | Source and author | Source seconds | Output ms |
|---|---|---:|---:|
| inn.wav | [MugClinks.wav by sidequesting](https://freesound.org/people/sidequesting/sounds/547489/) | 6.875–7.311 | 436 |
| prepare.wav | [Belt Buckle by IndigoRay](https://freesound.org/people/IndigoRay/sounds/331719/) | 0–0.445 | 445 |
| visit.wav | [Coins35.wav by doudar41](https://freesound.org/people/doudar41/sounds/573374/) | 0.115–0.560 | 445 |
| pass.wav | [sandclock time by SamcoSound](https://freesound.org/people/SamcoSound/sounds/817302/) | 24.000–24.300 | 420 |
| wipe.wav | [13 Blackboard cleaning.wav by 15FPanska_Hecl_Filip](https://freesound.org/people/15FPanska_Hecl_Filip/sounds/461151/) | 7.990–8.450 | 460 |
| write.wav | [blackboard1.wav by lezaarth](https://freesound.org/people/lezaarth/sounds/232420/) | 3.830–4.520 | 690 |

## Synthesized sources

[render.py](render.py) is the original source for these two files. The Three
Flames Music & Audio workflow created them with OpenAI Codex using only
Python's standard library. No external samples or recorded voices were used.
The project may use the output under the applicable [Terms of Use](https://openai.com/policies/terms-of-use/)
or [Services Agreement §4.1](https://openai.com/policies/services-agreement/).
No claim of exclusive copyright is made.

| File | Function | Output ms |
|---|---|---:|
| rumours.wav | `rumours` shapes noise and breath pulses with moving vocal resonances. | 440 |
| hire.wav | `hire` combines a hammer impact with wood resonances and a soft rebound. | 355 |

Run `python3 render.py` here to check those two files byte for byte. Use
`python3 render.py --output /path/to/new-directory` to make separate copies.
Reference environment is CPython 3.11.9 on Linux x86-64.

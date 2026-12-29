# Watch transition sound effects

**All eight effects can be used, edited and distributed in a commercial game.**
There are no third-party sample licences, fees, attribution requirements or
required credits for these effects. This statement covers only the eight WAVs
listed here. It does not cover the separate music recordings.

## Source and rights

Created for The Three Flames on 29 December 2026 by the project's Music & Audio
workflow using OpenAI Codex. [The original synthesis code](render.py) is the
primary source for every file. The renderer uses only Python's standard
library, fixed random seeds and arithmetic. It reads no input audio. No
recordings, voice performances, speech models, music, sample packs or
third-party impulse responses were used. There is no upstream material to
credit or license. None of these files is presented as a CC0 dedication.

The commercial-use basis is original project output. OpenAI assigns its rights
in output, if any, to the user or customer to the extent allowed by law.
See the ownership provisions in the applicable [Terms of Use](https://openai.com/policies/terms-of-use/),
[Europe Terms of Use](https://openai.com/policies/eu-terms-of-use/) or
[Services Agreement §4.1](https://openai.com/policies/services-agreement/).
No claim of exclusive copyright is made.

## Render and playback

All times are in milliseconds from the start of the transition. Start one
action at zero, then the wipe and chalk once each. Play at normal speed and
unity gain without looping or normalizing on import.

| File | Start | Length | Source function and construction |
|---|---:|---:|---|
| inn.wav | 0 | 445 | `inn` models mug contacts, a softer second clink and the tray settling. |
| rumours.wav | 0 | 605 | `rumours` shapes noise and breath pulses with moving vocal resonances. No words. |
| hire.wav | 0 | 355 | `hire` combines a hammer impact with wood resonances and a small rebound. |
| prepare.wav | 0 | 419 | `prepare` combines leather friction, strap creaks and buckle clicks. |
| visit.wav | 0 | 454 | `visit` combines a purse rustle with irregular decaying metal impacts. |
| pass.wav | 0 | 525 | `pass_watch` scatters individual sand impacts over filtered noise. |
| wipe.wav | 200 | 275 | `wipe` layers two bands of cloth friction. |
| write.wav | 520 | 362 | `write` shapes granular noise into four dry chalk strokes. |

All effects received short simulated reflections, low and high frequency
filtering, edge fades and individual peak scaling before 44.1 kHz mono
16-bit PCM export. No further edits were made.

From this directory, run `python3 render.py` to regenerate the audio in memory
and compare every byte with the adjacent WAVs. It prints a SHA-256 digest
for each match. Use `python3 render.py --output /path/to/new-directory` to
make separate copies. Reference environment is CPython 3.11.9 on Linux x86-64.

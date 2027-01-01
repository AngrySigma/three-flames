# Morning visitors

Edit the UTF-8 JSON file for the volunteer, keep its `id` equal to the filename stem, then rebuild the game. Core embeds these files. Qualification, queue order and hiring rules live in [Introductions.cs](../../../src/Tavern.Core/Town/Introductions.cs).

| File | Visitor | Qualifies after |
| --- | --- | --- |
| [specialist.json](specialist.json) | Juliana | A reported return with a survivor |
| [fighter.json](fighter.json) | Katryne | A reported victory against a foe with at least 3 hit dice |
| [scholar.json](scholar.json) | Lorenzo | Knowledge of three sites or two major sites |
| [cleric.json](cleric.json) | Mogens | The first funeral |

Write every field. The visitor named by `name` speaks the `opening`. The keeper clicks `question`, the visitor makes a `request`, and the keeper chooses `welcome` or `decline`. Leave the Accept and Decline labels to the interface. [terms.json](terms.json) supplies the common offer description on the introduction and volunteer sheet. Editing that text leaves the actual pay rules unchanged.

A waiting introduction is saved by ID and uses the rebuilt script. Accepted volunteers keep their saved profile name. Later [persona conversations](../personas/README.md) are edited separately.

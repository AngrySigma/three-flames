# Expedition journal sentences

Edit the UTF-8 JSON files and rebuild the game. The Application embeds all JSON files directly in this folder. [JournalSentences.cs](../../src/Tavern.Application/JournalSentences.cs) lists required action IDs. Each must occur exactly once across the files, with the original spelling and case. You may move a whole action to another file here.

| Subject | File |
| --- | --- |
| Travel and discoveries | [010-travel-and-signs.json](010-travel-and-signs.json) |
| Spells | [020-spells.json](020-spells.json) |
| Bay dog and tally recess | [030-bay-and-tally.json](030-bay-and-tally.json) |
| Wolf and patrol | [040-wolf-and-patrol.json](040-wolf-and-patrol.json) |
| Equipment | [050-equipment.json](050-equipment.json) |
| Doors and chambers | [060-doors-and-chambers.json](060-doors-and-chambers.json) |
| Scouts and flight | [070-scouts-and-flight.json](070-scouts-and-flight.json) |
| Combat and gear | [080-combat-and-gear.json](080-combat-and-gear.json) |

Each action has a list of distinct, nonblank, single-line alternatives. Keep at least one. Use `[Name]` at the start of a sentence and `[name]` within it. Both insert the actor’s name when known. The fallbacks are “One of us” and “one of us”. Square brackets are reserved for these two substitutions.

The departure and observation order select a variant deterministically. Edit a sentence in place to keep the selection stable. Adding, removing or reordering alternatives can change which sentence appears for a past event. Reading an existing journal renders saved observations with current wording. These changes leave the simulation and its random choices alone.

[JournalProse.Lines.cs](../../src/Tavern.Application/JournalProse.Lines.cs) handles conditional descriptions and witnessed text supplied directly by a location or encounter.

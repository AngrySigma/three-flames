# Editing road encounters

Edit the JSON in this folder. [pack.json](pack.json) lists the sources. A normal build regenerates `content/region/basin-road-encounters.json`, overwriting direct edits to that file.

## Find a scene or rumour

Open [encounters](encounters/) and choose a territory. Each filename contains the encounter ID. The [shared](encounters/shared/) folder holds scenes that can occur across territories. From the game repository root, search filenames by place or search the text of tracked scenes.

```sh
python3 tools/content.py list stange --root content/region
git grep -in 'woodcutters' -- content/region/basin-road-encounters/encounters/
```

For example, the [Stange timber sorters](encounters/stange-footslope/010-road-stange-timber-sorters.json) have three kinds of text.

| What the player reads | Where to edit |
|---|---|
| First sight of the woodcutters | The encounter’s `cue` |
| What the party did | The chosen action’s `result.report`, or `success.report` and `failure.report` for a check |
| Directions to Reed Mouth | Follow the talk choice’s `rumour_table` to [road-talk-stange-timber.json](rumours/road-talk-stange-timber.json). The entry without a report gives no news. |

Keep the rumour’s `learn_waypoint` and `learn_connection` effects together when editing the prose. Both identify the destination on return. A change to [road-talk-common.json](rumours/road-talk-common.json) affects several territories.

## Add or tune an encounter

1. Copy a similar encounter into the same territory. Give it a new ID unique across all territories and a filename such as `040-road-stange-new-scene.json`. Use one object per file. The `$list` in the pack reads every matching file in filename order. Append to keep existing entries in order. Array order and weights affect seeded decisions.
2. Keep choice IDs unique within the encounter. Set integer weights from 1 to 10000. Use `when` for conditions such as daylight and `once_per_expedition` to limit repeats. A `when.connections` filter checks the watch’s anchor connection.
3. If adding a rumour table, put its ordered array in [rumours](rumours/), register its ID under `rumour_tables` in the pack with `$include`, then use that ID in the talk choice. Keep unused examples and backup JSON outside this folder.

In [profiles.json](profiles.json), `check_percent` is the chance of checking for an encounter each watch. Zero skips the check. When both pools have eligible encounters, `local_percent` is the chance of using the territory named by `biome` instead of the shared pool. The game then rolls by weight within the selected pool.

[connection-profiles.json](connection-profiles.json) lists the map connection IDs and their profiles. [routes](routes/) groups connections into outbound watches by destination. Each watch has its own explicit profile and an anchor within its connections. Keep connection IDs in their original spelling even when travelling the other way.

The quarry uses its watch list directly. For Trestle Adit and Reed Mouth, keep the lists in sync with [MegadungeonEntrances](../../../src/Tavern.Core/World/MegadungeonEntrances.cs). [ExpeditionTravel.RoadWatch](../../../src/Tavern.Core/Expeditions/ExpeditionTravel.cs) defines the live castle approach separately. Its first watch uses `moos-south` through the parish to the castle foot, while [the stored Reifenstein list](routes/reifenstein.json) starts with `safe-road` to the parish. Editing that list alone will not change castle travel.

## Check changes

From the game repository root, check the source structure and rebuild just the road pack.

```sh
python3 tools/content.py check --root content/region
python3 tools/content.py build --root content/region
```

For road rules and cross-references, run the focused Application tests. On the shared VM, submit this command through the workspace CPU queue.

```sh
dotnet test tests/Tavern.Application.Tests -m:1 --disable-build-servers --filter "FullyQualifiedName~BasinRoadEncounterTests|FullyQualifiedName~RegionalMegadungeonTests"
```

[RoadEncounterPack](../../../src/Tavern.Core/Expeditions/RoadEncounterPack.cs) defines the accepted conditions, checks, delays and effects. Start a fresh campaign to try the edited tables. Existing saves carry their own road data.

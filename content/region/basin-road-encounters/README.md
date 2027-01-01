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

## Which route controls travel?

| Destination | Edit | How the game reads it |
|---|---|---|
| Thuins Old Quarry | [Quarry route](routes/thuins-old-quarry.json) | One watch from the road pack. |
| Trestle Adit and Reed Mouth | [Trestle route](routes/trestle-adit.json) and [Reed route](routes/reed-mouth.json) | Core reads these files directly. The road pack also includes them. |
| Reifenstein | [Live castle approach](../../world/reifenstein-approach.json) | Core reads these two outbound watches directly. Leave [the older Reifenstein list](routes/reifenstein.json) intact for the serialized road book. It has a different watch split and does not control travel. |

For the castle, keep a continuous route from `sterzing` to `reifenstein` without repeated waypoints. The first watch goes through the parish to the castle foot using `moos-south`. The second climbs to the castle using `castle-spurs`. Each watch needs a known profile and its last connection as the anchor. The return reverses both the watches and the connections within each watch, retaining the same anchors and profiles. An explicit campaign profile override still takes precedence.

The map draws the existing three castle connections. Changing the path itself would also require updating [the regional map](../../../src/Tavern.Application/RegionalMapView.cs). Rebuild after edits to any directly embedded route. These routes apply to ongoing trips too, while the saved campaign retains its own road profiles and encounters. Use a fresh campaign for tuning.

## Check changes

From the game repository root, check the source structure and rebuild just the road pack.

```sh
python3 tools/content.py check --root content/region
python3 tools/content.py build --root content/region
```

Check the rebuilt campaign to catch unknown castle connections and profiles. The focused tests also exercise both directions, profile overrides and save replay. On the shared VM, submit each command through the workspace CPU queue.

```sh
dotnet run --project src/Tavern.Cli -- check-content
dotnet test tests/Tavern.Core.Tests -m:1 --disable-build-servers --filter FullyQualifiedName~ReifensteinApproachTests
dotnet test tests/Tavern.Application.Tests -m:1 --disable-build-servers --filter "FullyQualifiedName~BasinRoadEncounterTests|FullyQualifiedName~RegionalMegadungeonTests|FullyQualifiedName~ReifensteinTests"
```

[RoadEncounterPack](../../../src/Tavern.Core/Expeditions/RoadEncounterPack.cs) defines the accepted conditions, checks, delays and effects.

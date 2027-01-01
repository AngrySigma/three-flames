# Editing Sterzing, the castle approach and the two entrances

These files are plain JSON. Edit the source and rebuild the game. Core reads the embedded records when it first uses each catalogue. Keep array order and IDs stable for menu order, seeded rumours and saved campaigns.

| To change | Edit | Keep in mind |
|---|---|---|
| City menu names | [city-sites.json](city-sites.json) | A `watch_cost` of 0 allows free inspection. A cost of 1 opens a visit. Keep the tavern free and the Rathaus at one watch. Service offers and saved visits rely on those costs. |
| Rathaus notices | [rathaus-petitions.json](rathaus-petitions.json) | Edit `title` and `requirement` together. The game checks a mapped location in a returned report. Existing claims must still match `reward_silver` and the target. |
| Map positions, entry regions and opening hints | [megadungeon-entrances.json](megadungeon-entrances.json) | Keep Trestle Adit first. The first entry matches the primary approach in [Beneath Sterzing](../dungeons/beneath-sterzing/pack.json). Keep x and y within the map dimensions, starting at zero. |
| The live road to Reifenstein | [Castle approach](reifenstein-approach.json) | Keep the two watches and use profiles from the [regional book](../region/basin-road-encounters/README.md). The party follows the reverse route on the way home. |

## Petition targets

For `site` set to `quarry`, use `fork` or `bay` as the location. The game looks up that role in the campaign's [Thuins Old Quarry](../dungeons/thuins-old-quarry.json). For `dungeon`, use a room ID from [the Old Quarry](../dungeons/keep-them-at-table/pack.json). Both destination IDs come from the save. The campaign catalogue requires both sites. The Small Site test fixture stays in code.

## Directions and travel

For opening directions, edit the entrance's `rumour.text`. Set `weight` from 2 to 10000 and `repeat_weight` from 1 to one less than the weight. Hearing the rumour grants the destination and its approach. For directions heard on the road, use the [regional guide](../region/basin-road-encounters/README.md).

Core and the road pack share the [Trestle Adit](../region/basin-road-encounters/routes/trestle-adit.json) and [Reed Mouth](../region/basin-road-encounters/routes/reed-mouth.json) routes. Connect Sterzing continuously to each entrance. Each outward watch uses its last connection as the anchor. Core reverses the watches and their connections for the return. Test edits in a fresh campaign.

## Check edits

These tests pin campaign order, IDs, weights, visit costs, locations and rewards.

```sh
dotnet test tests/Tavern.Core.Tests -m:1 --disable-build-servers --filter FullyQualifiedName~WorldDataTests
dotnet test tests/Tavern.Application.Tests -m:1 --disable-build-servers --filter "FullyQualifiedName~WorldContentTests|FullyQualifiedName~RegionalMegadungeonTests|FullyQualifiedName~RathausTests|FullyQualifiedName~PublishedMapUnlocksOneClaim|FullyQualifiedName~PaidVisitClosesOneWatch"
```

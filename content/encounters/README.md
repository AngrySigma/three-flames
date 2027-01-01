# Editing quarry furnishings

The three rooms in Keep Them at Table use two kinds of records. Edit [quarry-furnishings.json](quarry-furnishings.json) for the ordinary pictures and figures and [quarry-specials.json](quarry-specials.json) for named discoveries and find descriptions. For living opponents and their offerings see the [statue guide](../monsters/README.md).

Change a sentence in place, keep its punctuation and rebuild. Core embeds these files directly. The pack assembler does not rewrite them. The generator inserts spaces between sentences. Leave off leading and trailing spaces and use nonempty strings. A living statue uses the whole subject and material in the return messages. Keep the existing tokens `{job}`, `{subject}` and `{material}` on their respective lines. Other braces are invalid.

## Which entry appears?

A save holds one-based rolls. **Keep the rows in order.** An edit changes future descriptions of existing assignments. Recorded journal lines stay as written.

| Roll | Table and effect |
| --- | --- |
| A | Six jobs, picture subjects and statue subjects. Keep all three lists aligned. |
| B | Six materials in each list. The sixth statue entry has a loop. |
| C | Six picture activities. The four statue fragments follow either `figure` or `practice`. Occupied figures use `working` or `held` and the sweep warning. |
| D | Six examination lines. A material can redirect an incompatible raw result to face one. |
| E | Six empty and six occupied reactions. A shut loop replaces occupied results 1, 2 and 6 with the three `closed_reaction` entries in that order. On first sight, face 2 on occupied statues has a separate tick for either loop position. Face 3 has separate first flakes for empty and occupied figures. |
| F | Faces 4, 5 and 6 give the payment, clasp and pieces respectively. Their 7, 14 and 21 silver amounts identify historical reports. The special deposit has its own claim at 7 silver. |

The `choices` pairs map odd and even special rolls to a result in that room. The cloakroom uses 4 (attendant) and 3 (number strip), baths use 1 (bell) and 2 (horse), and laundry uses 1 and 5 (missing stitch). Once assigned, the bell cannot recur. Room compatibility is checked on load. Swapping the two choices changes seeded results and can invalidate existing room assignments. Keep these pairs in their original order for existing campaigns. Older saves also support the generic swatch.

## Check an edit

From the repository root, run the bundled content check to load all six tables, then run the focused Core checks. In the shared workspace use the CPU queue described in AGENTS.md.

```sh
dotnet run --project src/Tavern.Cli -- check-content
dotnet test tests/Tavern.Core.Tests --filter 'FullyQualifiedName~QuarryTableTests|FullyQualifiedName~LivingStatueTests|FullyQualifiedName~DungeonContactTests'
```

For returned reports, combat, old rooms and save checks use the `DungeonFurnishingTests` filter in `tests/Tavern.Application.Tests`. Invalid fields or missing text fail when the relevant tables first load. Check the innermost error for the file and row. Some regression tests deliberately pin original prices, wording or results.

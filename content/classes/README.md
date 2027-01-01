# Class progression

Each JSON file is a class used by the game. Keep the file name and the exact `name`, including the hyphen in `Magic-User`. Rebuild after editing. [Recruitment and starting kits](../characters/README.md) live separately.

* `base_wounds` is the starting maximum. Give a positive integer.
* `stamina_die` is the number of faces on the die for starting Stamina, level gains and recovery. Warrior uses 0 for no Stamina die. All others need a positive integer.
* `experience` gives the five cumulative totals for entering levels 2, 3, 4, 5 and 6 in that order. Use strictly increasing positive integers. The game applies the expedition cap after adding eligible XP.
* `wound_levels` gives the levels that add one Wound to both current and maximum. Use increasing level numbers from 2 through 6, with no repeats.
* `saves` contains the target numbers before modifiers. Each row applies from `from_level` until the next row. Begin at level 1, use increasing levels, and give every target from 1 through 20.

Linkboy, Labourer and Warrior stay at level 0. Their two advancement lists are empty and their saving throws begin at 0.

For example, to move the Fighter’s first promotion to 2,100 XP, change only the first number of `experience` in [fighter.json](fighter.json) to `2100`. Higher thresholds keep their explicit values.

Rebuild the client you play. To check the tables from the repository root, run `dotnet test tests/Tavern.Core.Tests --filter FullyQualifiedName~GameDataTests`. Run the Application class advancement checks with `dotnet test tests/Tavern.Application.Tests --filter FullyQualifiedName~ClassAdvanceTests`. Tests for the shipped balance may need new expected values after an intentional rules change.

These tables are embedded in Core. A rebuilt game uses the new rules for later rolls, saves and promotions in existing towns too. Stored wounds, XP and level awards stay on the original records. Compare balance edits in a fresh town and keep the original build for reproducing an older campaign.

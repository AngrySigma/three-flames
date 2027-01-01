# Starting characters and hiring

Rebuild after editing these embedded Tavern.Core files. Preserve case, required keys, IDs and array order. The loader rejects unknown or duplicate keys. Character class rules live in [classes](../classes/README.md). Weekly pay is in [balance](../balance/README.md).

## Which file to edit

* [named.json](named.json) sets the six ability scores and training for Ingrid and the four named volunteers. Each ability is an integer from 3 to 18. Keep `training` empty except for the Specialist. Values count points spent above the base chance. Distribute exactly four points among `Architecture`, `Bushcraft`, `Climb`, `Doors`, `Languages`, `Search`, `SleightOfHand`, `Stealth`, `Tinkering` and `SneakAttack`. Omit untrained skills and use positive counts. Applying these profiles leaves the caller’s starting equipment and class in place.
* [applicants.json](applicants.json) lists six ordered templates. Their IDs link to saved characters. The first and second are the melee and ranged Fighter templates. Generated adventurers inherit role and equipment but roll their own scores and receive generated names. Linkboy also supplies the support template for occupation searches. Names here label templates. In play, the name tables and introductions supply personal names.
* [retainers.json](retainers.json) covers the Labourer and three mercenary kits. Labourer uses six ability scores. The save format fixes all mercenary scores at ten, so omit their `abilities` field. Class, hire kind and role must match the existing identities.
* [class-weights.json](class-weights.json) maps each class to all six exact ability names. The three highest abilities contribute three, two and one times their weights. Ties compare those individual weights in order, then file order. Keep the four classes reachable in the top two for at least one ordering. This prevents a general search from rerolling forever. Each weight is an integer from 0 to 10,000.
* [recruitment.json](recruitment.json) controls search costs and probabilities, Specialist training weights and retainer places. See below.

## Equipment

Within `equipped` keep an item’s `id` stable. Use lowercase letters, digits and hyphens. Keep IDs unique across all six applicant kits and within each additional retainer kit. Generated recruits receive their own prefix. Choose `load` from `Ordinary`, `Oversized`, `MetalArmour` and `HeavyArmour`. Optional `melee_weapon` accepts `None`, `Dagger`, `Sword`, `Mace` or `Polearm`. Existing weapon names such as Longbow and Sling are recognized by combat. Keep their spelling.

## Search settings

* `call_fee_sechser` and `advertised_fee_sechser` are positive fees for ordinary and improved searches. Keep the improved fee at least as high as the ordinary fee.
* `target_chances` gives successes on a six-sided die for each named class or occupation, from 1 to 5. Advertising adds one. These values also weight the particular roles in a general search. A target with ordinary chance 1 produces at most one applicant.
* `any_class` and `any_occupation` use `first` for the first applicant and `more` for each additional one. Advertising uses `advertised_first` and `advertised_more`. Improved odds must cover at least as many faces as ordinary odds. The first chance is 1–6, always 6 for occupations. Extra chances are 0–5 so the search can stop. The opening general call retains the four original adventurer slots.
* `preferred_faces` on a die of `class_draw_faces` selects the higher-ranked class. Leave at least one face for each choice and use at most 100 faces. `fighter_archer_one_in` gives the denominator of the chance a Fighter uses the archer kit, at least 2.
* One Specialist skill’s weight is `specialist_base_weight` plus `specialist_repeat_bonus` times the points already spent on that skill. The base is 1–10,000 and the bonus is 0–10,000. Each awarded point updates the next draw.
* `base_retainer_places` is the allowance before Leadership, from 0 to 100. Saved expedition receipts check this rule. Changing it can invalidate old receipts.

To make a third adventurer less likely on a later ordinary general call, reduce `any_class.more` from 2 to 1. This also reduces the chance of a second adventurer. To adjust only the improved call, change `advertised_more`.

## Check an edit

From the repository root run `dotnet test tests/Tavern.Core.Tests --filter "FullyQualifiedName~GameDataTests|FullyQualifiedName~NamedStartingProfileTests"` and `dotnet test tests/Tavern.Application.Tests --filter FullyQualifiedName~GeneratedRecruitmentTests`. The latter includes fixed-seed examples for the shipped values.

Use fresh towns when changing rules. Existing generated hires store their profiles. Later searches, new volunteers and training use the rebuilt books. Older scripted towns reconstruct applicants from the current templates. The original build is the reference for seeded replay. Recruitment acceptance, morale, point counts and the opening slot count remain game rules in C#.

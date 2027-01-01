# Spell catalogue

The game reads [Wizard tier 1](wizard-1.json), [tier 2](wizard-2.json), [tier 3](wizard-3.json) and [Cleric miracles](cleric-1.json) directly from embedded JSON. Rebuild the client after editing. No generated book is needed.

Each object has two required fields.

* `name` is the exact ID used by saved spellbooks, research, preparations and encounter handlers. Keep the existing spelling, spaces and capital letters.
* `context` is the short, single-line description displayed for that spell. For example, change the context on Floating Disc to describe the heavy loads it can carry. Leave the name unchanged. The words have no effect on casting.

The numbered Wizard file determines research tier. A starting Wizard draws twice from the first file without replacement. Keep at least two records in that file and at least one in each later tier. The second and third tiers are provisional Vogelfrei selections for levels 3–6. An eligible level grant draws at random from the ordered records of the matching tier after removing known and previously granted spells. Cleric miracles share the first tier. Their array order affects prayer choices.

To change a Wizard’s research tier for a new campaign, move the entire entry to another Wizard file. Keep each ID exactly once within its tradition. Moving a spell changes the level and library needed to learn it. It can also invalidate existing saves with a prepared spell or research grant. Reordering entries changes outcomes for some seeds. Use the original build for replay. To keep saved campaigns and their seeded draws intact, edit only context text.

## What stays in code

Spell effects, preparation slots, spell-specific conditions, and blocked-reason messages use game state. Identify is a town activity. Dispel Magic and Water Breathing remain research subjects without a supported preparation in these sites. Moving a spell does not add an encounter use.

The loader compares a fingerprint of each tradition’s supported names against the engine. A missing, renamed, duplicate or unimplemented spell fails validation. The fingerprint covers the exact names sorted in ordinal order, separated by a single newline with no trailing newline, encoded in UTF-8 and hashed with SHA-256. It excludes tier, array order and text. Adding an ability requires engine support, save review and updated checks before changing that list.

## Verify

From the repository root run `dotnet test tests/Tavern.Core.Tests --filter FullyQualifiedName~SpellCatalogueTests` and `dotnet test tests/Tavern.Application.Tests --filter "FullyQualifiedName~Spell|FullyQualifiedName~ClassAdvanceTests|FullyQualifiedName~HolyWaterTests"`. These tests check the shipped tier layout, starting draws, save/reload behavior, spell use and research. Intentional tier or ordering edits may require new expectations in the fixed examples.

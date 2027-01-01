# Editing living statues

Edit a subject, weapon or line in place. Rebuild and run the [quarry checks](../encounters/README.md#check-an-edit) for these four tables and the two furnishing tables. Keep names lowercase where they follow an article. The description picks “a” or “an” from the first letter. Avoid braces outside the indicated templates.

**Preserve order for existing campaigns.** Saves store rolls and wounds. Changing a description can affect future observations. Replacing rows, changing hit dice or repricing loot can change existing encounters or prevent a save from validating. Use a fresh campaign to test such changes.

For changes to statue behavior, check [combat](../../src/Tavern.Core/Expeditions/DungeonStatueCombat.cs) and the [furnishing tests](../../tests/Tavern.Application.Tests/DungeonFurnishingTests.cs).

## [Subjects](statue-subjects.json)

| Subject roll | Table | Row choice |
| --- | --- | --- |
| 1–8 | servants | d12 |
| 9–16 | specialists | roll minus 8 |
| 17–18 | animals | d10 |
| 19 | grotesques | d8 |
| 20 | abominations | d6 |

Every row needs a unique name, a weapon and a damage die of 4, 6, 8, 10 or 12. Defaults are one blow (1–4), defence zero (0–8) and style `Ordinary`. Style names match the exact `StatueAttack` names in [LivingStatue.cs](../../src/Tavern.Core/Expeditions/LivingStatue.cs). Keep `Astrologer` at specialist 7 and `Reflect` at abomination 3. Those rolls control extra spell dice and mirror handling. The code controls special attacks, damage and regeneration.

## [Materials and sizes](statue-materials.json)

The twelve material rows cover rolls 1, 2, 3–4, 5–6, 7–10, 11–12, 13–14, 15, 16, 17, 18 and 19. A 20 rolls again on six precious rows. Material names must be unique. Armour is 0–5, with room for a knight's extra point. Keep the existing plaster on face 2 (halved wounds), obsidian splinters and rock crystal on precious face 4 (extra defence) aligned with the combat rules.

The six sizes cover rolls 1–2, 3–5, 6–16, 17–18, 19 and 20. Each needs a name, hit dice (1–8) and damage adjustment (−1 to +3). Wound dice and the treasure bonus follow hit dice.

## [Offerings](statue-offerings.json)

Eight inclusive maxima increase from at least 6 through 140. Read the first row covering d100 plus five per hit die. The silver values must be positive and unique because returned observations identify an offering by price. Exactly one band marks `magic_sword`. Its price is also the equipment lookup key. Only the last row supplies the alternate `baths` and `laundry` names. Preserve these meanings when changing the prose.

## [Descriptions](statue-text.json)

Keep `{size}`, `{material}`, `{subject}` and `{detail}` in the description and `{weapon}` in the weapon line. Both size and subject already include an article. A matching attack style in `details` overrides the fallback. Other humans use the weapon line and other creatures use `other_detail`.

Inspections follow subject rolls 1–8, 9–13, 14–16, 17–18 and 19–20. Six signs follow regeneration, fire, haste, mirror, invulnerability and reassembly. An unenchanted statue shows no sign.

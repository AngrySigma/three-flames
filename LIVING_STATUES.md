# Living statues in Old Quarry

The cloakroom, baths and laundry each roll **1d6** on first illumination. The result belongs to the room for the rest of the campaign. Each room uses its own dice stream derived from the campaign seed.

| d6 | Result |
|---|---|
| 1–2 | Picture. Uses the original six rolls for subject, material, activity, magic, reaction and contents. |
| 3–5 | Living statue. Use the tables below. |
| 6 | Special. Uses the existing room restrictions and fallback. See [the special encounter follow-up](https://github.com/AngrySigma/three-flames/issues/10#issuecomment-8068371118). |

The party can discover treasure by examining the statue or successfully searching it. The journal describes the figure, any sign of enchantment and the risk of taking the treasure. Only a delivered report reveals those observations to the keeper.

**Every living statue is bound by its treasure.** Inspection is safe. Theft starts a fight immediately, even during withdrawal. The party can leave the treasure behind. A wounded statue remains hostile and can fight again on the next visit. Only the original theft awards the find. A reconstructed statue cannot grant a second combat award.

## Crossing in darkness

Contact is checked once on arrival or passage, including on the way home. These odds are provisional. A missed roll gives no information. A collision with a dormant statue reveals neither the room layout nor the offering.

| Situation | Contact on d6 | Outcome |
|---|---|---|
| Untouched statue | 1–2 | Bump the plinth. The figure stays still. |
| Robbed statue still standing | 1–5 | Fight with its remaining wounds. |
| Shattered statue | Never | A reassembling statue returns after four watches, even in darkness, then uses the standing statue roll. |
| Fox guarding the aisle | 1–5 | Resolve the existing fox encounter with available actions. |
| Gap in the laundry floor | 1–4 | The lead mobile adventurer falls and takes 1d4 ordinary damage. The fall grants no treasure. |

In light, the party sees the gap and can choose to inspect the frame. An awakened, surviving statue always engages on entry. An untouched statue only fights when robbed. The new generated forms replace the old wrist restraints. Existing saves keep their embedded site tables.

For authored entry and approach triggers, set `requires_light` to false and use `dark_contact_in_six` (1–6) for uncertain contact. Omitting the roll keeps eligible triggers automatic. Use `dark_only` for hazards avoided in light. Individual responses can still require light.

## Subject

| d20 | Roll | Forms in die order |
|---|---|---|
| 1–8 | d12 | Cook, kitchen boy, maid, butler, cupbearer, laundress, barber, tailor, cobbler, musician, stablemaster, jester |
| 9–13 | Direct | Guard, man-at-arms, knight, archer, executioner |
| 14–16 | Direct | Priest, astrologer, witch |
| 17–18 | d10 | Hound, cat, goose, boar, horse, stag, serpent, bear, lion, raven |
| 19 | d8 | Two-headed servant, headless knight, six-armed woman, hand-walker, human-faced hound, winged child, choir of faces, hollow giant |
| 20 | d6 | Malformed cube, knot of limbs, perfect sphere, folding staircase, copy of the party, unfinished creature |

The subject determines the attack and damage die. A goose makes an extra noise check. A hound goes for the bearer. A cube can roll over up to four people in one exchange. A folding staircase takes its victim out of the next exchange. An unfinished figure grows a new attacking limb each round up to four.

Casters open with a spell. The priest casts Cause Light Wounds, the witch casts Curse and the astrologer rolls a d3 at generation for Sleep, Magic Missile or Shield. These effects last at most one fight. They are local to statue combat.

## Material

| d20 | Material | Armour on d6 |
|---|---|---|
| 1–2 | Wax, plaster | 0 |
| 3–4 | Wood | 0 |
| 5–6 | Terracotta | 1 |
| 7–10 | Limestone | 1 |
| 11–12 | Sandstone | 1 |
| 13–14 | Marble | 2 |
| 15–19 | Granite, basalt, obsidian, bronze, iron | 2, 3, 1, 3, 4 |
| 20 | Roll d6 for ivory, silver, jade, rock crystal, gold or black metal | 1, 2, 2, 1, 1, 4 |

Plaster halves rolled wounds, rounded down to at least one. Maces deal double damage to terracotta. Shattering obsidian deals 1d4 ordinary damage to the first party member still able to fight. Rock crystal adds two defence. A knight adds one armour.

## Size

| d20 | Size | HD | Wounds | Damage adjustment |
|---|---|---:|---|---:|
| 1–2 | Miniature | 1 | 1d4 | −1 |
| 3–5 | Half-sized | 2 | 2d6 | 0 |
| 6–16 | Human-sized | 3 | 3d6 | 0 |
| 17–18 | Oversized | 4 | 4d6 | +1 |
| 19 | Enormous | 6 | 6d6 | +2 |
| 20 | Monumental | 8 | 8d6 | +3 |

All statues have 0 stamina and morale 12. Size rolls are independent. The expected count of monumental statues is one per 20 statues. With three eligible rooms there are 1.5 statues on average and a 7.31% chance of at least one monumental figure across the three rolls. The same campaign can have several.

## Extra enchantment

On a 1 on d6, roll another d6. Otherwise use only the ordinary traits.

| d6 | Enchantment | Effect |
|---|---|---|
| 1 | Regeneration | Mend one wound at the start of each subsequent round. |
| 2 | Burning heart | Add d4 fire damage to weapon and natural attacks. |
| 3 | Haste | Make one additional attack. |
| 4 | Mirror | Return the first penetrating missile to its shooter. A perfect sphere already does this and gains regeneration instead. |
| 5 | Invulnerability | Only a readied magic sword can inflict weapon damage. |
| 6 | Reassembly | On a visit at least four watches after destruction, the figure reforms at full wounds. |

## Bound treasure

Roll **d100 + 5 per HD**. The modifier affects the table result only. All amounts are Sechser.

| Modified roll | Treasure | Value |
|---|---|---:|
| Up to 35 | Pierced silver penny | 10 |
| 36–55 | Silver crescent clasp | 20 |
| 56–75 | Chain of silver rings | 35 |
| 76–90 | Gilt medallion | 60 |
| 91–105 | Garnet brooch | 100 |
| 106–115 | Golden reliquary | 160 |
| 116–125 | Enchanted sword, retained as common property for later expeditions | 240 |
| 126–140 | Cloakroom ruby, silver chariot of the bath races or pearl robe from the laundry | 400 |

The mean generated value is **57.7 Sechser per statue**, including swords at their assessed value. The cash portion averages **54.1 Sechser** before losses and division of shares. The three rooms together add an expected 86.55 Sechser in statue finds to the authored parcels, assuming all three rooms are generated. No treasure is guaranteed to reach town.

## Playtest

Start a fresh campaign. Saved packs without `living_statues` keep their old probabilities and silver-loop interactions. For the seed 41 regression, recruit the first four level-one applicants on improved terms. Explore Thuins, then Old Quarry twice with a lantern. The cloakroom holds a human-sized marble goose with 11 wounds and a silver crescent clasp worth 20 Sechser.

[Generation](src/Tavern.Core/Expeditions/LivingStatue.cs) · [Combat](src/Tavern.Core/Expeditions/DungeonStatueCombat.cs) · [Encounter tests](tests/Tavern.Application.Tests/DungeonFurnishingTests.cs)

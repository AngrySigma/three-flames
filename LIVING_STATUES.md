# Living statues in Old Quarry

The cloakroom, baths and laundry each roll **1d6** on first illumination. The result belongs to the room for the rest of the campaign. Each room uses its own dice stream derived from the campaign seed.

| d6 | Result |
|---|---|
| 1–2 | Picture. Uses the original six rolls for subject, material, activity, magic, reaction and contents. |
| 3–5 | Living statue. Use the tables below. |
| 6 | Special. Cloakroom rolls the service reply or the deposit jeton. Baths roll the bell or a bearing on the original silt deposit. Laundry rolls the bell or a repairer’s warning about the line. Each pair is equally likely until the bell is claimed by one room. Then the other gets its own result. |

The party can discover treasure by examining the statue or successfully searching it. The journal describes the figure, any sign of enchantment and the risk of taking the treasure. Only a delivered report reveals those observations to the keeper.

**Every living statue is bound by its treasure.** Inspection is safe. Theft starts a fight immediately, even during withdrawal. The party can leave the treasure behind. A wounded statue remains hostile and can fight again on the next visit. Only the original theft awards the find. A reconstructed statue cannot grant a second combat award.

## Crossing in darkness

On each eligible entry or approach, including the return journey, roll 1d6 once per encounter in darkness. In light the normal encounter applies. A miss reveals nothing. A wandering encounter still needs its usual appearance check first. A missed wandering creature remains eligible for a later meeting. The contact rolls have their own reproducible dice stream independent of the party’s route choices.

| Contact kind | Roll in darkness | Outcome |
|---|---|---|
| `creature` | 1–5 | Meet the creature. Use its known intent or roll its reaction. |
| `regular` | 1–3 | Notice something by touch or sound. Inspection may still need light. |
| `hazard` | 1–5 | Resolve the authored consequence, including any saves or damage. |

An untouched statue is a regular object. Brushing it reveals neither its offering nor its full appearance. Taking its treasure immediately awakens it. A surviving, robbed statue counts as a hostile creature on subsequent crossings. A reassembling statue recovers after four watches even if the party misses it. The new generated forms replace the earlier wrist restraints. Existing campaigns keep the site definitions embedded in their saves.

### Authoring contacts

Attach a `contact` object to an entry, approach or wandering result. Set `requires_light` to false for an automatic response in darkness, including all approach encounters and hazards. Give the cue a `dark_text` for what the party can actually perceive. An optional interaction or an entry such as the scullery shelf can still require light to act on it. The party can feel a cup without being able to inspect it. A reaction table belongs on an automatic encounter, since the creature can act before the party chooses a response.

Set the same `contact.group` on room triggers that describe one encounter. They share one roll per arrival, including on a miss. For example, the strongbox and its lock share the regular roll. Aelia's order, the wine station and her song share a creature roll. Each follow-up still has its own prerequisites. A return to the same room starts a fresh roll.

A fixed opening such as the awakened statue or a skeleton needs only `{"kind":"creature"}`. Add reaction stages for an uncertain meeting. The following example would require these stage IDs in the pack.

```json
{
  "kind": "creature",
  "reactions": {
    "modifier": 0,
    "hostile": "attack",
    "talkative": "exchange-news",
    "helpful": "offer-guidance"
  }
}
```

Roll 2d6 once on contact, add the encounter modifier and subtract 2 in darkness. At 2 or less use hostile, 3–5 unfriendly, 6–8 indifferent, 9–11 talkative and 12 or more helpful. An omitted band uses the normal stage. The fox attacks on hostile, yields on talkative or helpful, and otherwise leaves the party its ordinary choices. The spoil picker in the small quarry adjusts the chance of conversation according to attitude.

For a hazard use `{"kind":"hazard"}` with the trigger's ordinary stage, or add `"dark_stage":"fall"` to replace the visible choices on dark contact. Use `dark_only` on a trigger avoided automatically in light. The laundry gap deals 1d4 ordinary damage to the lead mobile adventurer. The stone arm attempts its existing grab when stumbled into. The demonstration ward's sweeping elbow uses the existing device save and deals 1d4 damage on failure without taking the cuff.

A creature's fixed task can replace a social roll. The supper guests keep their scripted openings. A fallen adventurer's skeleton is hostile, and the same adventurer immobilized in a relief would be a regular discovery. Room descriptions, exits, individual loot records and follow-up stages do not roll independently.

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

Start a fresh campaign. Saved packs without `living_statues` keep their old probabilities and silver-loop interactions. In the original seed 41 regression, recruit the first four level-one applicants on improved terms. Explore Thuins, then Old Quarry twice with a lantern. On the current build, pack a flask of lamp oil for each trip. The original seed may play out differently. The cloakroom holds a human-sized marble goose with 11 wounds and a silver crescent clasp worth 20 Sechser.

[Generation](src/Tavern.Core/Expeditions/LivingStatue.cs) · [Combat](src/Tavern.Core/Expeditions/DungeonStatueCombat.cs) · [Encounter tests](tests/Tavern.Application.Tests/DungeonFurnishingTests.cs)

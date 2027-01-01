# Living statues in Old Quarry

The cloakroom, baths and laundry each roll **1d6** on first illumination. The result belongs to the room for the rest of the campaign. Each room uses its own dice stream derived from the campaign seed.

| d6 | Result |
|---|---|
| 1–2 | Picture. Uses the original six rolls for subject, material, activity, magic, reaction and contents. |
| 3–5 | Living statue. Use the [statue tables](../monsters/README.md). |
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

## Statue traits

The [statue guide](../monsters/README.md) covers subjects, weapons, materials, sizes and offerings. For the other two room results see [quarry furnishings](../encounters/README.md).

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

## Verification

Use the [furnishing tests](../../tests/Tavern.Application.Tests/DungeonFurnishingTests.cs) to check generation and repeat visits. Inspect [generation](../../src/Tavern.Core/Expeditions/LivingStatue.cs) and [combat](../../src/Tavern.Core/Expeditions/DungeonStatueCombat.cs) when changing the tables. Test in a fresh campaign.

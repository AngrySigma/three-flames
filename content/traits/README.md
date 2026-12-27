# Expedition quirks

Every new applicant, retainer and accepted volunteer starts with one equally likely entry from [the catalogue](quirks.json). The roll uses campaign seed and persistent character ID. It spends no recruiting, bargaining or expedition dice. Names, abilities, class, skills, spells and equipment play no part in it.

The numeric flags in `TownState.Personalities` preserve the five original bit values. Keep those bits stable and append new ones. The loader accepts up to four distinct known bits per identity. It keeps existing combinations and fills missing or zero entries on older characters from the seeded roll. The applicant and hire views expose the flags. Acquiring, removing and replacing quirks during play is outside this change.

## How to read a vote

Each row names one trait and its favoured actions. Every listed action is an alternative. Optional contexts restrict the row to one of the listed decisions. Optional watch and light conditions must also match. Night refers to the watch in progress when the expedition acts. Light refers to the actual local illumination. Unknown illumination matches neither light condition.

Use the exact action ID, with two conventions for object interactions. For `take:<item>`, `identify:<remains>` and `journal:<remains>`, use the verb alone. For `furnishing:<object>:<verb>`, use the final verb.

A matching trait adds one ticket per distinct present voter to an already selectable action. Two quirks may support the same choice. A Thrifty caster favours saving a spell. A Hasty caster favours using it. A caster with both adds one ticket to each. Neither creates a spell slot or makes an invalid target legal. The developer trace records each vote as `Trait:<id>:<trait>`. Witness journals still describe what happened.

## Coverage in this build

- In the linked quarries the party votes on routes, staged encounters, searches, finds, decisions to hold or withdraw, and responses to a wandering encounter. Individual decisions use the companion striking at a restraint, the porter’s receiver or the caster. Only actions in the catalogue receive votes.
- The example small site uses the same votes at its stuck door. The separate door examples accept explicit force and lockpicking preferences from any class. Availability still determines whether picking is possible.
- Keeper orders, relative danger, condition, light, equipment, resources and known threats retain their effects. The last light warning uses the final onward weights when setting the minimum odds of going home. Class, skill and spell requirements still govern access and resolution. A spell name grants no extra casting tickets.
- Encounter generation, reactions, rumours, skill rolls, opponent behaviour, random escape directions and damage never use this catalogue. Older isolated combat and equipment fixtures, road choices and automatic actions have no general quirk pass. The keeper controls town equipment. This adds no town actions.

To extend coverage, check the exact context and available alternatives in an expedition trace. Add a row only for a new enum bit, otherwise extend the actions on the existing row. Test an eligible choice, a disallowed choice and a replay.

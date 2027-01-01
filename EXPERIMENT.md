# Sterzing · December playtest

Start a fresh save to try the current campaign. The playable sites are Thuins Quarry, Old Quarry (Split Block), the entrance to Keep Them at Table, and the Icehouse of the Blue Wren above Wiesen. Town prices, treasure distribution and exploration weights remain provisional.

## Try it

Use the Godot .NET or terminal instructions in [the development guide](DEVELOPMENT.md) with the default campaign. Press F11 to change window mode. Buy supplies at the Market first. Enter The Three Flames, recruit and pack rations. For light, take torches or pack a lantern and a separate flask of lamp oil. Dispatch to Thuins. Old Quarry becomes known when witnesses bring the Cart Fork marker back. At the Rathaus, ask about work before and after that discovery.

- **Sterzing** has provisional paid contacts, repeat-visit discounts, dialogue, four mapped-evidence commissions, inn work, lodging expansion, cellar, brewery agreement, two reference books and scheduled medical care. Confirm the order to spend money. Browsing during an open visit does not consume another watch. The ledger, eligibility and treatment schedule persist. Godot supports grouped booking. The terminal shortcut books a single patient.
- **Wiesen** appears after the dairymaid’s rumour, independently of the Cart Fork. Try **Gather rumours** on the first watch with seed 4. Check the Library map, then pack light, a rope and a crowbar for the Icehouse. Returning accounts turn the dashed approach solid. The five prizes can each pay out once.
- **The quarry** has alternate approaches including combinations of equipment, counted requirements, spent supplies, trained checks and actions lasting a round. A party can distract the bay dog without defeating it, pay a ration for a temporary passage at the vixen, loosen a stiff lock before picking it, or drop the laundry by cutting the cord. These are autonomous party actions. Their weights do not multiply when several recipes match.
- **Route policy** is in the new pack's `route_weights`. Cautious Gold earns return weight at new 50-silver steps per cash share. Get the Gold can retrace toward an open fork. Pickup choices consider lost pace. Older packs without this field keep the earlier route policy. Late recovery preserves one physical journal per expedition.
- **Presentation** uses one fixed panoramic painting per location behind the original 30/40/30 panels. Dialogue and departure reveal the same painting. The tavern conversation with Katryne is a layout test accessible with `--layout-fixture` through Rooms, Katryne Blome and Talk to Katryne. In Sterzing use M to expand the map or return, Escape to close, and F11 to change window mode. The nine site pins work in either view. The 293 provisional item slots use 268 still lifes. Silver weapons have a silver rim, and 25 share a painting with their ordinary counterpart. The book dealer uses the corrected transparent portrait.
- **Review typography** uses the local JSL Ancient, Eraser and journal fonts. Set `THREE_FLAMES_REVIEW_FONTS` to an existing review font directory or put the approved local files in `.review-fonts` at the repository root. Those files stay outside Git. Without them the game uses its bundled fallback fonts. F11 was tested on a virtual display with the physical window size staged separately.

## Replay the campaign player

The light kit requests one reusable lantern and one flask of lamp oil when both are available. The utility kit requests a second flask for a refill or another use. Both kits pack backup torches when available. For repeatable trials the automated player still buys any shortfall on dispatch. In the interactive campaign the keeper must buy supplies at the Market before packing. Compare `packed_supplies` and `supply_purchases` in each `trip_result` to see which items it bought again.

From this checkout, supply a new path each time. The separate tool needs a .NET 8 SDK. The main game does not call a model.

```sh
dotnet build tools/Tavern.CampaignPlayer
dotnet run --no-build --project tools/Tavern.CampaignPlayer -- --seed 4 --starter-trips 3 --trips 7 --save seed4.json > seed4.jsonl
dotnet run --no-build --project tools/Tavern.CampaignPlayer -- --seed 5 --starter-trips 1 --trips 10 --max-watches 180 --save seed5.json > seed5.jsonl
```

The driver stops for unapproved warnings. Supply `--confirm-warnings yes` for unattended runs that may authorize a payment or interrupt research. The run log records these decisions.

The driver recruits, shops, packs, dispatches, searches when indicated and reloads after every trip. It scores gross silver, explored rooms (+20), passages (+15), new destinations (+100), finds (+10), confirmed deaths (−200), missing people (−100) and wounds (−10). Treasury changes are separate. A utility kit favors a lantern, backup torches, food, rope, a pole and available market tools. Repeat parties try two additional tool types by policy seed. Every fourth pointcrawl visit favors a survey avoiding added loads. Three empty visits can end exploration at a site. See [Strategy](tools/Tavern.CampaignPlayer/Strategy.cs) for the provisional policy.

Optional `--advice-dir PATH --advice-limit 2 --advice-wait-ms 1500` writes compact public choices. A local adviser may return `response-<ID>.json` with `{"request_id":"<ID>","action_id":"<one listed id>"}`. Use a separate directory per run. Unknown choices, malformed replies, absent advisers or timeouts fall back to local policy. No credentials, automatic remote calls or paid service are included. A curated decision can also be replayed offline. In the reviewed seven-trip sample one Luna choice on trip five agreed with local policy.

The simulation is preliminary. Full spells, moving sealed containers, general-purpose fire damage, persistent pet relationships and compulsory overcrowding rules remain outside this build. The nominal 10,000 silver of fixed finds is separate from generated furnishings. A visited room is not evidence that every branch was solved.

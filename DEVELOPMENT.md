# The Three Flames · Development and playtesting

A desktop tavern-management game set in Sterzing in 1540. Recruit adventurers, manage the inn and send parties to explore two linked quarries and an icehouse above Wiesen. See [the playtest guide](EXPERIMENT.md) for the town services, exploration rules and automated campaign player.

## Edit game data

See the [editing guide](content/README.md) for dialogue, equipment, dungeons and balance. A source build needs Python 3.10+ on PATH to assemble the campaign. Linux defaults to `python3`, Windows to `python`. Set the MSBuild property `CampaignPython` to the interpreter path to override it. The desktop archives are self-contained.

## Play a desktop archive

Extract the entire archive and keep the files together. On Windows x64 double-click `ThreeFlames.exe`. On Linux x64 open a terminal in the extracted folder and run `./ThreeFlames.x86_64`. Both versions include Godot, .NET and the campaign. See `PLAY.txt` inside the folder for first steps and the save location.

Choose **New Game** to start a town or **Continue** to resume the current autosave. The game recognizes an existing `town.json` from the previous desktop build.

Open **Settings** on the title screen or press **Esc** in town and choose **Settings**. Adjust music and sound effects separately. Changes take effect immediately and carry over to other towns. Set either slider to zero to mute it.

Before a first expedition, visit the **Market** for torches, or buy a **lantern** and a separate supply of **lamp oil**. Each purchase ends a market visit and takes one watch. Buy several of the same item in one visit. The lantern comes empty. Each flask gives 24 exploration turns or two watches beneath Sterzing. A torch gives six turns or one watch. A spare flask can also lubricate a lock or serve as a fire weapon. Once used, that flask is gone. Pack the lantern again when it comes home and check your unopened flasks before leaving.

In town, open **Menu** or press **Esc**. Choose **Save Game** to keep a separate copy of the current day and watch. Choose **Load Game** to return to a saved copy. Neither action takes a watch. The game continues to autosave as you play. Starting over or loading another save preserves the town you leave as a separate copy.

For a backup, close the game and copy the whole save folder, including `town.json`, any `town.json.bak` and the saved copies. The default locations are

- Windows · `%APPDATA%\Godot\app_userdata\The Three Flames`
- Linux · `~/.local/share/godot/app_userdata/The Three Flames`

## Package the desktop playtest

On Linux x64 install Python 3.10+, Git, the .NET 8 SDK (8.0.4xx), the Godot 4.5.1 .NET editor and its matching .NET export templates. The first build needs NuGet access. From the repository root run

```sh
python3 tools/package-desktop.py --godot /path/to/Godot_v4.5.1-stable_mono_linux.x86_64 --out ../dist
```

The tool copies working versions of tracked sources to a temporary directory, imports assets and builds both release presets. Add any new game files to Git before packaging. The output directory receives `ThreeFlames-windows-x64.zip` and `ThreeFlames-linux-x64.tar.gz` once both builds succeed. Send the archive for the player's system. Each contains the launcher, resource pack, runtime, credits and play guide.

The tool opens each exported resource pack and loads IM Fell English for dialogue and menus, Cabin Sketch Bold for dates and money, and TeX Gyre Pagella for missing glyphs. Both archives include the font licenses in `Licenses/`. IM Fell English and Cabin Sketch use the SIL Open Font License 1.1. [IM Fell English](https://github.com/google/fonts/tree/main/ofl/imfellenglish) · [Cabin Sketch](https://github.com/google/fonts/tree/main/ofl/cabinsketch)

## Open the projects

Use Godot 4.5.1 .NET and a .NET 8 SDK in the 8.0.4xx feature band. The [solution](src/Tavern.Game/Tavern.Game.sln) lives next to the [Godot project](src/Tavern.Game/project.godot) so the editor and terminal use the same projects. Import `project.godot` and run the main scene to open Sterzing.

From the repository root, with NuGet access for the initial restore, run:

```sh
dotnet build src/Tavern.Game/Tavern.Game.sln
dotnet test tests/Tavern.Core.Tests
dotnet test tests/Tavern.Application.Tests
dotnet run --project src/Tavern.Terminal
dotnet run --project src/Tavern.Cli -- check-content
```

The [town session tests](tests/Tavern.Application.Tests/TownSessionTests.cs) exercise the public API from a new morning through a provisioned party. Tavern.Cli checks bundled content and supports orders, previews, dispatch and decision traces.

## Play the Godot town

After the editor imports the project, run `godot --path src/Tavern.Game` from the repository root. Stock up at the **Market**, open **The Three Flames** from the city, recruit adventurers, then choose **Prepare expedition**. Fill the three draft pages, review the departure lineup, and confirm from the left pane. Use **Pass watch** until news arrives. In the **Library**, open **All journals** for every expedition, newest first. To read about one dungeon, choose its name and open **Journals**. In the **Graveyard**, select a name to open the memorial profile, then choose **Read expedition account** to read its source. The tavern rooms and graveyard are free to browse.

Open **Hire retainers** in the tavern. For **Characters**, choose a class or **Any class**. For **Mercenaries**, choose the employer by portrait, then an occupation or **Any occupation**. This pool includes soldiers, linkboys and labourers. Each requires a search. Select the employer’s portrait again to change employers before confirming.

Each search costs one watch and 5 Sechser, or 2 Gulden 5 Sechser total for an improved search. You pay even if nobody answers. If the opening search is **Any class**, four adventurers answer at the ordinary price. Otherwise general character searches find the first person on 5/6 and each additional one on 2/6. General mercenary searches find one, then each additional one on 3/6. Keep rolling until a miss. Improved search adds one to each threshold. General searches weight each role by its targeted chance.

| Target | Ordinary | Improved |
| --- | --- | --- |
| Fighter | 4/6 | 5/6 |
| Specialist | 3/6 | 4/6 |
| Cleric | 2/6 | 3/6 |
| Magic-User | 1/6 | 2/6 |
| Infantry, Linkboy, Labourer | 5/6 | 6/6 |
| Marksman, Polearm | 4/6 | 5/6 |

In a targeted search a natural 1 brings a second applicant. Roll again for each 1, adding another person each time. Targeted Magic-User searches always stop at one. Click an applicant to inspect their kit and offer terms once. Improved hiring terms affect acceptance separately. **Finish recruitment** ends the watch and dismisses any remaining applicants.

At the **Smithy**, open **View commissions**. Choose a weapon type with a count to see its list, or select a priced weapon directly under **Individual weapons**. Each weapon shows how many you have in tavern stores. Select it to see how many you can afford with credit. The seller keeps your receipt. When a commission is ready, a notice tells you where to collect it.

New campaigns start with 15 Gulden (150 Sechser). This amount is provisional and will be reviewed during balance testing. Existing saves keep their treasury balances.

Prices use 10 Sechser per Gulden and 60 Kreuzer per Sechser. Narrow menus abbreviate these as G, S and kr. An amount of 16 G 6 S 40 kr is worth 10,000 Kreuzer.

In Godot, click the letter in the header or press **N** to read notices. A sealed letter signals new mail. Acknowledging a popup marks that message as read and keeps it in history. Other unread messages stay unread. In the terminal, open **Notices** or choose **Read keeper notices** in numbered mode. Active decisions and the last 100 events survive saves. Reading them takes no time. A normal departure or rescue that interrupts research asks for confirmation. Cancel to revise the party without losing progress.

Contracts show advance warning, then require a renewal or release decision at home after the last covered watch. A late return earns a week even on release. Ordinary renewal is optional. The inn closes if a watch ends below −50 Gulden or a negative balance persists to its deadline 12 watches later. A closing balance of zero clears the deadline. The older fixture scenarios have their own rules.

In **Supplies**, choose quantities from the inn’s stores. Missing supplies require a visit to the **Market**. Cancelling preparation clears the draft at no cost and leaves everything in storage. Confirming an expedition or rescue spends one watch and can extend contracts. Open the departure under **Library → All journals** to see what the party bought and carried.

Run `godot --path src/Tavern.Game -- --layout-fixture` to begin with the four named adventurers and Mogens's linkboy already hired. In **Rooms**, select a character and use **Talk** on their sheet to open small talk. A retainer's sheet lets you assign them to an available adventurer in town. Their assignment appears in the roster, departure manifest, and journal receipt, and the expedition travels as one party.

Select Market, Smithy, Armory or Builders’ yard to search that seller’s catalogue before committing a visit. Choose **Visit · 1 watch**, open the seller’s offers, and select an item and quantity. **Buy and finish visit** pays and closes the watch. **Order and finish visit** prepays a commission. Once it is ready, return to that seller, open **Outstanding orders**, and collect it. The tavern Armory shows your storage and other purchases. **Finish visit** advances the watch without placing an order.

Ordinary editor and desktop launches use the same menu. For an isolated test town, launch with `-- --save /absolute/path/to/town.json` after the Godot options. Resume with `-- --load /absolute/path/to/town.json`. A saved visit reopens at the same watch with its dialogue and service panel reset. Explicit development options bypass the title menu.

A saved search keeps its target when you reopen preparation. Select the party and supplies again. Use **Orders** to change the target or reselect it in a save made before targets were stored. The departure manifest warns about research that a departing wizard will lose.

Select collected fitted armour in supplies to send it on an expedition. The named wearer automatically uses the strongest available body protection. Other party members can transport the piece when the wearer stays home. The manifest distinguishes worn gear from cargo.

Select **Rathaus** on the city map to review known petitions for free. Open a visit to **Ask about new petitions** or **Claim reward** for an eligible petition, then choose **Finish visit**. The notice reports the result and paid rewards stay on the petition record. A loaded visit starts with its committed petition record and no action selected.

### Sterzing campaign

The Godot build embeds the standard campaign files listed in [CampaignContent.props](content/CampaignContent.props) in `Tavern.Application.dll`. Rebuild after editing their JSON. The built game can start the standard campaign without a separate checkout of `content/`.

The normal Godot and terminal starts share generated recruits, the Sterzing market and the same campaign sites. Only **Thuins Quarry** is known at the start. Send a lit expedition to the Cart Fork. When the marker comes back in a witness account, **Old Quarry (Split Block)** becomes available in Orders and the Library. This second entrance leads to *Keep Them at Table*. Both entrances share the regional approach.

Each **Gather rumours** watch shows what you heard that watch, even when there was no news. Open **Library → Rumours** to reread earlier accounts, or select a dungeon to find the stories about it. A rumoured approach can appear before anyone visits.

Use **Gather rumours** in the Great hall to hear about **The Icehouse of the Blue Wren**. The dairymaid’s account marks the lane above Wiesen on the Library map and makes the Icehouse available in Orders. Allow one watch for preparation and three more for the round trip, including the delve.

Hearing either the baggage story or the porter’s warning through **Gather rumours** unlocks **Reifenstein** on the map and in expedition orders. The road takes two watches each way. You can order the party to enter on arrival or wait for a particular watch.

Existing saves keep their original sites. Use a fresh save path to play the linked campaign. The `--content` and `--playtest` options still provide isolated test scenarios in the terminal.

In new Old Quarry campaigns the cloakroom, baths and laundry each roll once on their first lit visit. A d6 gives a picture on 1–2, a living statue on 3–5 or a special on 6. Only a returning account reveals the find to the keeper. A statue stays dormant until someone takes its treasure. A surviving statue can attack on a later expedition, with its wounds preserved. Older saves keep their original tables and silver loop rules.

See [Living statues](LIVING_STATUES.md) for generation, combat and treasure rolls.

The standard approach stays quiet. To exercise authored road encounters in Godot, start a new town with `-- --seed 8 --road-profile thuins-terraces`.

## Play the terminal town

From the repository root, run `dotnet run --project src/Tavern.Terminal` in an interactive terminal. The game opens on Town. Use **Tab** to move between the tabs, list and actions. Use **Left/Right** on the tab bar, **Up/Down** to select, **Enter** to act and **Esc** to go back. Use **Page Up/Page Down** to scroll the details and journal. Choose **Prepare expedition** in Town to open the Party draft. Select members and supplies, then press **Esc** to return from supplies. Choose the dispatch action or press **D** on Party to review the dispatch. **Back to draft** keeps the draft intact. **Confirm dispatch** sends the party and advances one watch. Cancelling preparation clears the draft without spending money or time. Buy missing supplies at the Market before you prepare a party.

To enter one menu number per line, run `dotnet run --project src/Tavern.Terminal -- --numbered`. Redirected input also opens the numbered menu. A new town opens on day 1, Morning, at tick 0.

Applicants, offer outcomes, purchases and departures appear in their own menus. Important events such as a returning party or a completed order pause play, even during bargaining. Press **Enter** in full screen or **1. OK** in numbered mode to acknowledge each in order. Acknowledging takes no time. If you quit before OK, the notice returns when you load that save. Reread previous notices in **Notices**.

The campaign shows the treasury balance and how much you can spend with credit. Check the projected balance before approving a payment on credit. Use **Y** to proceed or **Esc** to cancel in full screen, and **1** or **0** in numbered mode.

1. Choose **2. Search for applicants**, then **Characters**, **Any class** and **Ordinary search**. Choose an applicant, offer terms and read the result in the recruitment menu. Finish the search when ready. **1. Inspect town** shows the hires and their current condition.
2. Choose **3. Prepare party**, select members and light, and check the destination shown above the draft. After the second entrance is known, **Choose destination** switches between the two quarries.
3. Choose **Send to** followed by the destination and review the party. Use **0. Back to draft** to keep editing or **1. Confirm dispatch** to send them.
4. Pass watches until the party returns. Open **7. Read expedition journals and receipts** for the account.

When an expedition is overdue, prepare a search party in **Party**. Choose **Search for overdue expedition**, select its departure tick, and review the party. **Confirm search** sends the party and spends one watch. In numbered mode, use **3. Prepare party** and then **Search for overdue expedition** when it appears. Read the returning party's account in **Journal** or numbered option **7**.

When a group returns, the terminal shows its witnessed journal and settlement receipt. Each main or side account carries the day and watch it reached town. Choose **7. Read expedition journals and receipts** to reread the accounts without spending a watch. A recovered journal appears under its original expedition, dated when the finder delivered it. It names the last bearer and the finder. The finder's return roster and awards appear under the finder's own expedition. **1. Inspect town** shows all common property, the books reserved for the library and their credited research capacity.

For a recovered magic sword, the receipt shows the witnessed packing or equipping decisions and the blade's contribution to treasure XP. Choose **3. Prepare party** and select the returned blade by its item ID to include it in a later party draft.

Select **Shield** in the same packing menu to assign it to a carrier. On return from the quarry patrol encounter, the receipt shows any advance warning, gear changes, the withdrawal and the party's gear choices after breaking contact, in the order the party witnessed them.

Choose **1. Inspect town** to see a Wizard's personal purse and research. A project waiting for funds shows its planned duration and total price. Once the Wizard pays, its entry shows the start tick and the fee paid for that period.

### First playable mechanics test

Legacy fixtures without a town Market can still buy gear through the draft. The batch interface also supports automated resupply for repeatable test journeys. Both interactive clients use only owned stock in the Sterzing campaign.

Run `dotnet run --project src/Tavern.Terminal -- --playtest --save playtest.json` in an interactive terminal, or add `--numbered` for line input. Use a fresh save filename. Relaunch with `dotnet run --project src/Tavern.Terminal -- --load playtest.json` to continue. Loading an open preparation starts at the same watch with a blank party draft.

1. Hire the Fighter and Cleric on Improved terms in one search. Before each offer, compare the full treasure share and one week of prepaid lodging at 2 Gulden 5 Sechser on Standard or 5 Gulden on Improved. Finish the search at tick 1 with 40 Gulden in the treasury.
2. Open preparation, select the Fighter first and the Cleric second, and select Rope and Torch from the market. Review **Send to Small site** to see **Explore**, the market total of 3 Sechser and 5 Kreuzer, and the estimated return at tick 5. **Back to draft** leaves the watch and packing intact.
3. Confirm dispatch. At tick 2, **Journal** or numbered option **7** shows the committed formation, packing and estimated return.
4. Pass three watches. The party returns at tick 5. Read the bash through the stuck door, the settlement, and the newly reported chamber tag in **Journal**.

### December campaign

Run `dotnet run --project src/Tavern.Terminal -- --december-playtest --save december.json` from the repository root. Add `--numbered` for line input. Resume with `dotnet run --project src/Tavern.Terminal -- --load december.json`. Use a fresh filename when starting a campaign.

1. **Search for applicants**, hire an adventurer, then **Finish search** to advance one watch. For a mercenary search, change the target to an occupation and select an employer with an open place before spending another watch.
2. Visit **Market** and find **Rope**. In the full-screen terminal, type `rope` to filter, select Rope, and use **Increase quantity** to make it two. In the numbered terminal, choose **Buy or commission equipment** and enter item ID `rope` and quantity `2`. Confirm the purchase for 6 Sechser to close the visit and advance one watch. Town inspection shows both instances and the receipt. For a commission, come back to the same seller once the receipt says it is ready, then choose **Collect**.
3. Buy a lantern and a flask of lamp oil on separate Market visits. In **Prepare expedition**, include any mercenary’s employer, pack both supplies and confirm the trip to **Thuins Quarry**. Read the returned account to learn about the split block.

The default Thuins route is quiet. To exercise authored road encounters, start a fresh December campaign with `--seed 8 --road-profile thuins-terraces`. Use `--funded-market` for the large-commission fixture. Developer traces are available with `dotnet run --project src/Tavern.Cli -- decisions december.json <departure-tick>`. The command prints JSON from the saved expedition and leaves the save untouched.

### Authored pointcrawl test

Run `dotnet run --project src/Tavern.Terminal -- --content tests/Tavern.Application.Tests/Fixtures/pointcrawl-shallow.json --seed 63 --save pointcrawl.json`. Gather rumours, recruit Fighter, Cleric, Archer and Specialist on Improved terms in one search, then prepare them with one torch. Choose **Old Quarry** with the **Explore** order and depart at tick 3.

The Journal shows the rumoured entrance before departure and the mapped rooms, surveyed passages and witnessed finds as accounts arrive. Pass watches until tick 6 to read the stair satchel's recovery and settlement. From the repository root, `dotnet run --project src/Tavern.Cli -- decisions pointcrawl.json 3` includes the private `dungeon_delve` field, with turns, remaining light, checks and physical state after the delve is resolved.

## Headless expedition

The [application regressions](tests/Tavern.Application.Tests/ExpeditionSessionTests.cs) exercise both courses. Start in an empty town, bargain with two applicants during one search, then dispatch with orders to bring everyone back.

```csharp
using Tavern.Application;
using Tavern.Core.Town;

var game = GameSession.New(seed: 121);
await game.CommitAsync(new StartRecruitment(0));
await game.CommitAsync(new Offer(0, "fighter", OfferTerms.Improved));
await game.CommitAsync(new Offer(0, "archer", OfferTerms.Improved));
await game.CommitAsync(new FinishRecruitment(0)); // tick 1
var draft = new PartyDraft(["fighter", "archer"], ["rope", "torch", "rations"]);
await game.CommitAsync(new Dispatch(1, draft));   // tick 2, departure entry
for (int tick = 2; tick < 8; tick++)
    await game.CommitAsync(new Pass(tick));
var report = game.GetView().Library[0].Reports[0];
```

At tick 5 the party has escaped the wolf and reached the surface. To replay from there, call `SaveCopyAsync(path)` before passing again and resume with `GameSession.Load(path)`. At tick 8 both hires return. The archer brings back the fighter, who can walk after resting and still needs treatment. Use `CommandResult.Arrivals` for newly published reports and `GetView().Library` to reread past accounts.

With seed `164` and the same inputs, the archer's main report arrives at tick 7. The fighter's side report arrives at tick 9 and reveals the old kiln. Town inspection during travel exposes the departure roster and orders. Discoveries and conditions reach town with their witnesses.

These courses use fixture applicants, a two-watch safe road, a small quarry and one wolf guarding its den. Supply use, encounter values and decision weights are fixture parameters. The tavern divides recovered coins and jewels and keeps all other loot as common property. Returned books appear in `GetView().LibraryBooks`. Each returned book adds its full silver value to library strength. A qualifying book also earns treasure XP at that value. Version 9 reads versions 1–8 and values all settled books under this rule.

For the sword course, hire the fighter on Improved in the first search and dispatch at tick 1 with a lantern and a flask of lamp oil. In a lit, cleared quarry den she can find a 100-silver magic sword. At seed 35 she keeps it packed and earns its treasure XP on return. At seed 6 she equips it, then repacks it for the road and forfeits its treasure XP. Both runs return at tick 7. Select `quarry-magic-sword` in the next party draft’s supply IDs to issue the tavern’s blade. The later use preserves the original settlement.

To compare the fighter’s weapon choices on the same quarry course, use seed 36 and `GameSession.New(path, 36, quarrySword: new QuarrySwordConditions(FighterStartsWithDagger: true))` for the dagger branch. The default fighter has a serviceable sword. For the same good-looking, unfamiliar blade, the provisional equip and pack weights are 1 and 3 with the sword, or 9 and 3 with the dagger. The roll of 2 packs the find in the first case and equips it in the second. The private expedition record stores the weights, roll and sampled reason in `SwordChoice`. The return journal records the witnessed action.

### Settlement on return

Each arriving group's `ReturnReport.Settlement` lists individual treasure XP, combat XP and silver, the tavern's cash share, and recovered common property. The tavern currently takes three cash shares. Coins and jewels fund the cash split. A qualifying book earns XP and joins the tavern collection. The first group home to report its own victory claims that fight once.

`GetView().TreasurySilver` shows the tavern balance after payroll. A linkboy takes zero shares and receives a fixture wage of 4 silver a day on standard terms or 6 on improved terms. Payroll runs at dawn while the hire is employed, including days in town. Whole silver and XP use largest remainders with stable ID order for ties.

The [settlement regressions](tests/Tavern.Application.Tests/SettlementTests.cs) cover the four-adventurer party with a wage-only linkboy. For a live quarry recovery, start seed 6, hire only the fighter on Improved at tick 0, finish the search, and dispatch at tick 1 with an empty supply list. She returns at tick 7 with the quarry's single 140-silver fixture hoard and a victory over the 2 HD wolf.

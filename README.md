# The Three Flames

A desktop tavern-management game set in Sterzing in 1540. The headless session covers town recruitment, party preparation and a first expedition to the old quarry.

## Open the projects

Use Godot 4.5.1 .NET and a .NET 8 SDK in the 8.0.4xx feature band. The [solution](src/Tavern.Game/Tavern.Game.sln) lives next to the [Godot project](src/Tavern.Game/project.godot) so the editor and terminal use the same projects. Import project.godot to open the editor. A playable scene is future work.

From the repository root, with NuGet access for the initial restore, run:

```sh
dotnet build src/Tavern.Game/Tavern.Game.sln
dotnet test tests/Tavern.Core.Tests
dotnet test tests/Tavern.Application.Tests
dotnet run --project src/Tavern.Terminal
dotnet run --project src/Tavern.Cli
```

The [town session tests](tests/Tavern.Application.Tests/TownSessionTests.cs) exercise the public API from a new morning through a provisioned party. Tavern.Cli is the batch project and currently has a placeholder entry point.

## Play the terminal town

From the repository root, run `dotnet run --project src/Tavern.Terminal`. Enter one menu number per line. A new town opens on day 1, Morning, at tick 0.

1. Choose **2. Search and bargain**, then **1. Bargain with an applicant**. Select the fighter and offer standard terms. With the default seed the fighter refuses. Repeat for the same refusal, then offer improved terms to hire the fighter.
2. Choose **0. Finish the search**. All three offers together spend one watch. The town is now at tick 1. Each new search brings a fresh cohort.
3. Choose **3. Prepare party**, select the fighter and rope, then inspect the formation, equipment and pace. Returning to town leaves the clock at tick 1.
4. Choose **5. Save town to file** to export a copy or **6. Load town from file** to resume. After loading a file, commits autosave there.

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

For the sword course, hire the fighter on Improved in the first search and dispatch at tick 1 with a lantern. In a lit, cleared quarry den she can find a 100-silver magic sword. At seed 35 she keeps it packed and earns its treasure XP on return. At seed 6 she equips it, then repacks it for the road and forfeits its treasure XP. Both runs return at tick 7. Select `quarry-magic-sword` in the next party draft’s supply IDs to issue the tavern’s blade. The later use preserves the original settlement.

To compare the fighter’s weapon choices on the same quarry course, use seed 36 and `GameSession.New(path, 36, quarrySword: new QuarrySwordConditions(FighterStartsWithDagger: true))` for the dagger branch. The default fighter has a serviceable sword. For the same good-looking, unfamiliar blade, the provisional equip and pack weights are 1 and 3 with the sword, or 9 and 3 with the dagger. The roll of 2 packs the find in the first case and equips it in the second. The private expedition record stores the weights, roll and sampled reason in `SwordChoice`. The return journal records the witnessed action.

### Settlement on return

Each arriving group's `ReturnReport.Settlement` lists individual treasure XP, combat XP and silver, the tavern's cash share, and recovered common property. The tavern currently takes three cash shares. Coins and jewels fund the cash split. A qualifying book earns XP and joins the tavern collection. The first group home to report its own victory claims that fight once.

`GetView().TreasurySilver` shows the tavern balance after payroll. A linkboy takes zero shares and receives a fixture wage of 4 silver a day on standard terms or 6 on improved terms. Payroll runs at dawn while the hire is employed, including days in town. Whole silver and XP use largest remainders with stable ID order for ties.

The [settlement regressions](tests/Tavern.Application.Tests/SettlementTests.cs) cover the four-adventurer party with a wage-only linkboy. For a live quarry recovery, start seed 6, hire only the fighter on Improved at tick 0, finish the search, and dispatch at tick 1 with an empty supply list. She returns at tick 7 with the quarry's single 140-silver fixture hoard and a victory over the 2 HD wolf.

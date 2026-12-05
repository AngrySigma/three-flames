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

These courses use fixture applicants, a two-watch safe road, a small quarry and one wolf guarding its den. Supply use, encounter values and decision weights are fixture parameters. Version 2 saves preserve bargaining, expedition progress, private logs, RNG and published reports. Version 1 town saves retain their hires, negotiations and elapsed watches when loaded.

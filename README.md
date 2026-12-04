# The Three Flames

A desktop tavern-management game set in Sterzing in 1540. The first headless slice covers passing watches, hiring and preparing a party in town.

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

1. Choose **1. Inspect town** to see the applicants, empty hired roster and available supplies. The watch stays at Morning.
2. Choose **2. Make an offer**, **1. Fighter applicant**, then **1. Offer standard terms**. The fighter refuses. Repeat those three choices at tick 1 for a second refusal. At tick 2 use **2, 1, 2** for improved terms. The fighter joins the roster at Night, tick 3.
3. Choose **3. Prepare party**, **1. Fighter applicant**, then **2. Rope**. The preview places the fighter first, equipped with sword and harness and carrying the rope. Load is 2 and party pace is 90 feet per exploration turn. Choose **0. Back to town** to return at tick 3.
4. Choose **5. Save town to file**, enter a path in an existing directory, then **0. Quit**. Relaunch the terminal, choose **6. Load town from file**, and enter the same path. Inspect to see the fighter still hired at tick 3. Party selections are local to the planning screen and clear on load.
5. Choose **4. Pass one watch** to reach day 2, Morning, at tick 4. After loading a file, every committed watch autosaves there.

## Town session

Use `Tavern.Application.GameSession.New()` for an in-memory game, or supply a save path to write each committed boundary. `GameSession.Load(path)` resumes from a boundary. `SaveCopyAsync(path)` exports a copy. Use the tick shown in the view for each command.

```csharp
using Tavern.Application;
using Tavern.Core.Town;

var game = GameSession.New();
await game.CommitAsync(new Pass(game.GetView().Time.Tick));
await game.CommitAsync(new Offer(1, "fighter", OfferTerms.Standard)); // Refused
await game.CommitAsync(new Offer(2, "fighter", OfferTerms.Standard)); // Refused
await game.CommitAsync(new Offer(3, "fighter", OfferTerms.Improved)); // Hired
var prepared = game.PreviewParty(new PartyDraft(["fighter"], ["rope"])).Party!;
// Morning again. The fighter carries the rope at 90 feet per exploration turn.
```

The default seed, level 1 applicants, two offer terms and five stock items are fixtures. A valid offer spends one watch. The client owns the party draft and can preview edits freely. The preview gives formation order, equipped items, supply carriers, load points and exploration pace. Expedition dispatch belongs to a later slice.

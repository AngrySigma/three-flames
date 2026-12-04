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

The [town session tests](tests/Tavern.Application.Tests/TownSessionTests.cs) exercise the public API from a new morning through a provisioned party. The two console projects currently have placeholder entry points.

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

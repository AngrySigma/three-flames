# The Three Flames

A desktop tavern-management game set in Sterzing in 1540. This checkout is the preparation scaffold.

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

The test projects are empty. Each console entry point prints its project name. The content directories reserve space for authored data. Design documents, original art and disposable experiments live in the parent orchestration workspace.

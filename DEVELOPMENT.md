# Build and test The Three Flames

For a playable download and first steps, see the [game page](README.md). For writing and visual review, see the [content guide](content/README.md) and [standalone editor](tools/editor/README.md).

## Build from source

Use the .NET 8 SDK in the 8.0.4xx feature band, Godot 4.5.1 .NET and Python 3.10 or later. The initial restore needs NuGet access. Run from the repository root.

```sh
dotnet build src/Tavern.Game/Tavern.Game.sln
dotnet test src/Tavern.Game/Tavern.Game.sln --no-build
```

The build assembles campaign files from [authored sources](content/README.md) and embeds them in Tavern.Application. Linux uses `python3` and Windows uses `python`. Set the MSBuild property `CampaignPython` to override the interpreter.

Import [project.godot](src/Tavern.Game/project.godot) in the Godot .NET editor and run the main scene. After import, launch from the repository root with `godot --path src/Tavern.Game` if that executable is on PATH.

## Test a change

Use the [Godot checks](tests/Tavern.Game.Tests/README.md) for screen and input tests. To reproduce a campaign, choose a new absolute save path, then load the same file on a second launch.

```sh
godot --path src/Tavern.Game -- --seed 4 --save /absolute/path/to/town.json
godot --path src/Tavern.Game -- --load /absolute/path/to/town.json
```

Rebuild and start a fresh campaign after editing content. Older saves can keep their original definitions.

## Package the desktop game

On Linux x64 install Git and the matching Godot .NET export templates. Track new files in Git before packaging. The packager stages the working copies of tracked files, so review the working tree for unpublished edits first.

```sh
python3 tools/package-desktop.py --godot /path/to/Godot_v4.5.1-stable_mono_linux.x86_64 --out ../dist
```

The packager builds both presets, checks the fonts in each resource pack and includes the runtime, credits, licenses and play guide. Distribute the complete `ThreeFlames-windows-x64.zip` or `ThreeFlames-linux-x64.tar.gz`. Players need no separate development tools.

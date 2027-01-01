# Game implementation

In the orchestration workspace, read the [workspace instructions](../AGENTS.md) and [current handoff](../HANDOFF.md) for design sources and the selected task. For a standalone checkout, use the task brief supplied by the owner.

Keep game rules in Tavern.Core. Frontends use Tavern.Application for commands and player-visible queries. Keep Godot types in Tavern.Game. Place regression tests beside the corresponding suite in tests/.

Use the [development guide](DEVELOPMENT.md) for builds, desktop packaging, terminal commands and reproducible playtests. See [campaign experiments](EXPERIMENT.md) for simulations and [Godot tests](tests/Tavern.Game.Tests/README.md) for UI checks. Keep README.md focused on players and the current public release. Update its download links and instructions when a new release is published.

Use the [content guide](content/README.md) to locate authored data. Edit the source fragments under each pack directory. The corresponding combined JSON is regenerated on build. Preserve IDs and ordering unless changing the simulation is intentional. Check edits with `python3 tools/content.py check` and `dotnet run --project src/Tavern.Cli -- check-content`. New files must be tracked for desktop packaging.

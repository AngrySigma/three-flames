# Game implementation

In the orchestration workspace, read the [workspace instructions](../AGENTS.md) and [current handoff](../HANDOFF.md) for design sources and the selected task. For a standalone checkout, use the task brief supplied by the owner.

Keep game rules in Tavern.Core. Frontends use Tavern.Application for commands and player-visible queries. Keep Godot types in Tavern.Game. Place regression tests beside the corresponding suite in tests/.

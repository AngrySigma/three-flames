# The Three Flames

Use the assigned checkout. In the orchestration workspace, follow the workspace AGENTS.md for ownership, handoffs and the shared CPU queue. Run the commands below from the game repository root.

## Implementation and tests

- Keep rules in Tavern.Core. Expose commands, saves and player-visible queries through Tavern.Application. Godot in Tavern.Game is the only player client.
- Use [Development](DEVELOPMENT.md) for builds, tests and packaging. Put regressions beside the affected suite. For UI changes run the relevant [Godot checks](tests/Tavern.Game.Tests/README.md).
- Reserve Tavern.Cli for automation. Its [commands](src/Tavern.Cli/Program.cs) check content, inspect orders, preview or dispatch a party and trace decisions. Use disposable save copies. For repeat expeditions use [CampaignPlayer](tools/Tavern.CampaignPlayer/Program.cs) or [QuarrySurvey](tools/QuarrySurvey/README.md).
- Keep README.md focused on playing the published release. Keep private plans, agent reports and test exports outside the repository.

For a repeatable campaign, build `tools/Tavern.CampaignPlayer`, then run `dotnet run --no-build --project tools/Tavern.CampaignPlayer -- --seed 4 --starter-trips 1 --trips 3 --save PATH`. Use a new path outside the checkout. Record the revision, seed and JSONL output. The driver stops for unapproved warnings. Use `--confirm-warnings yes` only when testing automatic acceptance.

## Editing the campaign

Edit [authored sources](content/README.md) directly. Builds regenerate combined books. Preserve IDs and ordering unless the task changes them. For persona scripts use the [dialogue guide](tools/dialogue/README.md). For reviewed encounter actions update the [equipment index](docs/encounter-equipment.md) alongside the affected IDs and run DungeonEquipmentTests.

Use the [standalone editor](tools/editor/README.md) for visual review, branching dialogue and author handoffs. A hosted draft stays in the author's browser. Export changes before saving locally. A portable save updates its own copy.

For an exported editor patch, inspect the proposed paths and values against the assigned checkout. Run these steps in order, applying only requested changes.

1. Validate paths, revisions and structure with `python3 -B tools/editor/editor.py check changes.json`.
2. Load the candidate in a disposable game build with `python3 -B tools/editor/check_game.py changes.json`. On conflict, compare the affected records against the author's base and preserve concurrent edits. Never bypass revision checks.
3. Apply the validated patch with `python3 -B tools/editor/editor.py apply changes.json`. Inspect the diff and untracked files. Track new sources before packaging.

After direct edits or imports, run `python3 tools/content.py check` and `dotnet run --project src/Tavern.Cli -- check-content`. Rebuild and try the affected scene or route in a fresh campaign. Existing saves can retain older content. Report what changed, the checks run and any unverified behavior.

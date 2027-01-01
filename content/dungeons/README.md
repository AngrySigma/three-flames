# Edit a dungeon

Choose the folder for [Beneath Sterzing](beneath-sterzing/pack.json), [Keep Them at Table](keep-them-at-table/pack.json), [Reifenstein](reifenstein/pack.json) or [Wiesen](wiesen/pack.json). Each `pack.json` holds the site settings and points to its records. A build replaces the four large JSON files beside these folders. Edit and commit the files **inside** the folders. [Thuins Old Quarry](thuins-old-quarry.json) and its [wandering table](thuins-old-quarry-wandering.json) remain directly editable single files.

## Tune wandering encounters in Thuins Old Quarry

Edit [thuins-old-quarry-wandering.json](thuins-old-quarry-wandering.json) for the campaign. The `wandering` field in the main quarry file serves as the mouse-only fallback when the separate table is absent.

* **Frequency.** Set `gate.faces` to an integer from 1 to 20 and `gate.trigger` to one face from 1 through `faces`. Only an exact match draws a result. For example, `{"faces": 4, "trigger": 1}` gives a one-in-four chance per check. Changing the matching face alone keeps the same chance but can change seeded trips.
* **Results.** Give each of the six rows an integer `weight` from 1 to 10,000. The default mouse weight of 3 out of 12 gives it a quarter of the draws. Silence, an ineligible location or a spent encounter can use up a draw. There is no reroll.
* **Responses.** Bat and spoil picker response weights use the same range. They are relative to the other available responses for that encounter. Light, reactions and party preferences still matter. The two weights need not add to ten.

Keep IDs, row and response order, selectors, outcomes, limits and light requirements intact. Run `dotnet run --project src/Tavern.Cli -- check-content` from the repository root and start a fresh campaign to try the changes. Existing saves retain their own wandering table.

## Find the scene

From the repository root, search file names with `python3 tools/content.py list porter`. Search for an ID within a site's folder to find its references. For example, `git grep -n ktt-porter-unbound -- content/dungeons/keep-them-at-table/` shows both the choices that set the flag and the encounter that checks it.

| To change | Start here |
|---|---|
| Room description or description in darkness | Open a file in `rooms/` and edit `cue.text` or `cue.dark_text`. Room names appear in reports. |
| Route, distance or access | Find the edge ID in `edges/` or `edges.json`. Check direction, access flags and any approach trigger. |
| When something happens | Open `triggers/`. The file names include the location. The `stage` field identifies the first set of choices. |
| What the party can do | Open `stages/`. For a long scene follow the reference to `stages/options/<stage-id>/`. Follow `next` for later decisions. |
| Combat | Match `check.subject` to an ID in `opponents/`. Check who else uses that opponent before changing it. |
| Treasure | Look in `pickups/` or `pickups.json`. A hidden item needs an effect to expose it. Use the same ID when taking it. |
| Persistent changes and dispatch leads | Declare enduring facts in `flags.json` and temporary ones in `visit_flags.json` where present. Check the index for inline lists. Objectives refer to a room and a reported cue. |

Examples to follow through the files

* **Keep Them at Table** — [Carriers’ arcade](keep-them-at-table/rooms/0120-ktt-carriers-arcade.json) → [porter trigger](keep-them-at-table/triggers/0080-ktt-carriers-arcade-ktt-porter.json) → [release or strike the clasp](keep-them-at-table/stages/0100-ktt-porter-release-choice.json) → [porter combat stats](keep-them-at-table/opponents/0040-ktt-bale-carrier.json). The [revenge trigger](keep-them-at-table/triggers/0400-ktt-carriers-arcade-ktt-porter-revenge.json) uses the outcome of an earlier fight.
* **Wiesen** — [Ana at the door](wiesen/triggers/0010-wiesen-1-door-wiesen-ana.json) checks two flags before [recording her account](wiesen/stages/0010-wiesen-ana-stage.json).
* **Reifenstein** — [Bell gallery](reifenstein/rooms/0180-rf-18-bell-gallery.json) → [badge trigger](reifenstein/triggers/0870-rf-18-rf-act-bell.json) → [bell choices](reifenstein/stages/0870-rf-bell.json). The [gust roll](reifenstein/stages/0900-rf-crossing.json) is a later stage.
* **Beneath Sterzing** — Each region has a [wandering table](beneath-sterzing/wandering/0010-split-workings-watch.json) with ten groups of ten results. The [first group](beneath-sterzing/wandering/split-workings-watch/0010-001-010.json) opens with the [wind harvest](beneath-sterzing/stages/0340-bs-split-workings-wind-harvest-event.json). Follow a result's `stage` to change the response. Shared stages can affect several regions. Keep the 100 results and their order when replacing an incident.

## Add an encounter

1. Copy a trigger and its stage with the intended behaviour. Assign new site-wide IDs to the trigger, cue and stage. Set the trigger's `stage` to the new stage ID. Copy any external options into their own folder if the new stage should evolve independently.
2. Use a room ID for `entry` or `optional` and an edge ID for `approach`. Check light, requirements and repeatability. For a wandering event add a result to the table referenced by the room instead of adding a room trigger.
3. Give each option a unique ID within the stage. Set `weight`, `turns` and `result.effects`. An option with a check needs a `failure` outcome. Declare any new flags, items or opponents. Check both success and failure on a return visit. Keep stage continuations acyclic.
4. Save the new files with four-digit prefixes, for example `0015-my-scene.json` between `0010` and `0020`. Keep existing IDs and order stable for saves and seeded play. Prefixes sort files within one list. IDs connect the lists.

Each directive resolves relative to the file containing it. `$include` reads one JSON value, `$list` collects one value per matched file, and `$concat` joins arrays. Matching files sort by path. Adding a file that matches an existing pattern includes it automatically. Keep drafts outside the pack.

## Check the edit

Run these commands from the repository root with Python 3.10 or later.

```sh
python3 tools/content.py check --root content/dungeons
python3 tools/content.py build --root content/dungeons
```

The check validates assembly, including duplicate keys, missing files and repeated sibling record IDs. The build refreshes the runtime files. A normal game build also assembles them. Check game rules and cross-references with the relevant Application tests, for example `dotnet test tests/Tavern.Application.Tests --filter FullyQualifiedName~Wiesen`. Play a fresh trip and revisit with the relevant flags changed.

### Optional Reifenstein design comparison

The [v2 importer](../../tools/reifenstein/build.py) needs the separate designer directory containing the atlas graph, Markdown key and TSVs. Normal editing and builds need only this checkout.

```sh
python3 tools/reifenstein/build.py /path/to/design/reifenstein --check
python3 tools/reifenstein/build.py /path/to/design/reifenstein --diff
dotnet run --project tools/reifenstein/Check -- content/dungeons/reifenstein.json
```

The first two commands compare the imported design against the editable pack in memory. Both exit with status 1 on differences. The second prints the proposed changes, with the imported version on the plus side. Running the importer without a switch also checks. Use `--preview` for the imported JSON on standard output. Review changes and apply selected edits to the split files. The importer writes no files. The last command checks the **built** game pack, including freight permissions, task objects and the original treasure total. Run the content build first.

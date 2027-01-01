# Edit a dungeon

Choose the folder for [Beneath Sterzing](beneath-sterzing/pack.json), [Keep Them at Table](keep-them-at-table/pack.json), [Reifenstein](reifenstein/pack.json) or [Wiesen](wiesen/pack.json). Edit the settings and records listed in the site's `pack.json`. [Thuins Old Quarry](thuins-old-quarry.json) and its [wandering table](thuins-old-quarry-wandering.json) are standalone files.

## Tune wandering encounters in Thuins Old Quarry

The campaign uses the separate table. The main quarry's `wandering` field supplies the mouse-only fallback.

* **Frequency.** Set `gate.faces` to an integer from 1 to 20 and `gate.trigger` to one face from 1 through `faces`. Only an exact match draws a result. For example, `{"faces": 4, "trigger": 1}` gives a one-in-four chance per check. Changing the matching face alone keeps the same chance but can change seeded trips.
* **Results.** Give each of the six rows an integer `weight` from 1 to 10,000. The default mouse weight of 3 out of 12 gives it a quarter of the draws. Silence, an ineligible location or a spent encounter can use up a draw. There is no reroll.
* **Responses.** Bat and spoil picker response weights use the same range. They are relative to the other available responses for that encounter. Light, reactions and party preferences still matter. The two weights need not add to ten.

Keep IDs, row and response order, selectors, outcomes, limits and light requirements intact. Use a fresh campaign. Existing saves retain their wandering table.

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

For encounters in darkness, set `contact.kind` to `regular`, `creature` or `hazard`. Give related triggers the same `contact.group` to share one roll per arrival. Set `requires_light` to false for automatic encounters that can happen in darkness. Use `cue.dark_text` for what the party can perceive and `dark_stage` for an alternate outcome. Check both lit and unlit approaches.

### Examples

* **Keep Them at Table** — [Carriers’ arcade](keep-them-at-table/rooms/0120-ktt-carriers-arcade.json) → [porter trigger](keep-them-at-table/triggers/0080-ktt-carriers-arcade-ktt-porter.json) → [release or strike the clasp](keep-them-at-table/stages/0100-ktt-porter-release-choice.json) → [porter combat stats](keep-them-at-table/opponents/0040-ktt-bale-carrier.json). The [revenge trigger](keep-them-at-table/triggers/0400-ktt-carriers-arcade-ktt-porter-revenge.json) uses the outcome of an earlier fight.
* **Wiesen** — [Ana at the door](wiesen/triggers/0010-wiesen-1-door-wiesen-ana.json) checks two flags before [recording her account](wiesen/stages/0010-wiesen-ana-stage.json).
* **Reifenstein** — [Bell gallery](reifenstein/rooms/0180-rf-18-bell-gallery.json) → [badge trigger](reifenstein/triggers/0870-rf-18-rf-act-bell.json) → [bell choices](reifenstein/stages/0870-rf-bell.json). The [gust roll](reifenstein/stages/0900-rf-crossing.json) is a later stage.
* **Beneath Sterzing** — Each region has a [wandering table](beneath-sterzing/wandering/0010-split-workings-watch.json) with ten groups of ten results. The [first group](beneath-sterzing/wandering/split-workings-watch/0010-001-010.json) opens with the [wind harvest](beneath-sterzing/stages/0340-bs-split-workings-wind-harvest-event.json). Follow a result's `stage` to change the response. Shared stages can affect several regions. Keep the 100 results and their order when replacing an incident.

## Add an encounter

1. Copy a trigger and its stage with the intended behaviour. Assign new site-wide IDs to the trigger, cue and stage. Set the trigger's `stage` to the new stage ID. Copy any external options into their own folder if the new stage should evolve independently.
2. Use a room ID for `entry` or `optional` and an edge ID for `approach`. Check light, requirements and repeatability. For a wandering event add a result to the table referenced by the room instead of adding a room trigger.
3. Give each option a unique ID within the stage. Set `weight`, `turns` and `result.effects`. An option with a check needs a `failure` outcome. Declare any new flags, items or opponents. Check both success and failure on a return visit. Keep stage continuations acyclic.
4. Save the new files with four-digit prefixes, for example `0015-my-scene.json` between `0010` and `0020`. Prefixes sort files within a list. IDs connect the lists. See [pack directives](../README.md#source-files-and-generated-books).

## Check the edit

Use the [campaign checks](../README.md#edit-and-test-in-a-game-checkout) to catch missing references. To check just the dungeon sources for duplicate keys, missing files and repeated sibling IDs, run `python3 tools/content.py check --root content/dungeons`. Test the affected site, then try a fresh trip and a return visit with changed flags.

```sh
dotnet test tests/Tavern.Application.Tests --filter FullyQualifiedName~Wiesen
```

### Optional Reifenstein design comparison

The [v2 importer](../../tools/reifenstein/build.py) needs the designer's atlas graph, Markdown key and TSVs. Skip this comparison for ordinary edits.

```sh
python3 tools/reifenstein/build.py /path/to/design/reifenstein --check
python3 tools/reifenstein/build.py /path/to/design/reifenstein --diff
```

Both commands exit 1 on differences. `--check` is the default. `--diff` shows the import on the plus side. `--preview` prints the imported JSON. Apply selected changes to the source files yourself.

To verify freight permissions, task objects and the original treasure total, rebuild and check the generated pack.

```sh
python3 tools/content.py build --root content/dungeons
dotnet run --project tools/reifenstein/Check -- content/dungeons/reifenstein.json
```

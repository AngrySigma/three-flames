# Editing The Three Flames

Open the [standalone content editor](../tools/editor/README.md) from the extracted ZIP or run `python3 -B tools/editor/editor.py` from the game repository root (Python 3.10+). Open the address it prints. Press **/**, search for `juliana-one-dance` and try both replies in **Live preview**.

**Sharing a draft?** Choose **Review changes → Export changes** before **Save to checkout**. Saving clears the pending changes.

In a hosted editor, export the browser draft and import it locally to write files. The portable editor writes to its extracted `content/` folder. Running from a game checkout writes to that checkout. Published downloads keep the data they shipped with.

## Where to make a change

| What you want to edit | Source |
|---|---|
| A tavern conversation, its choices and endings | [Conversation guide](dialogue/personas/README.md) · [Add, import or export writing](../tools/dialogue/README.md) |
| The inheritance, visiting guests and plays | [Opening scenes](dialogue/opening/README.md) |
| An adventurer asking to join | [Introductions](dialogue/introductions/README.md) |
| Alternate journal lines for the same action | [Journal wording by topic](journal/README.md) |
| The first room, its exits, a monster, loot or an action | [Dungeon editing guide](dungeons/README.md) |
| Quarry statues, their offerings, pictures and furnishings | [Statue tables](monsters/README.md) · [Furnishing tables](encounters/README.md) |
| Road encounters and rumours | [Basin guide](region/basin-road-encounters/README.md) · [Entrance rumours](world/megadungeon-entrances.json) |
| Town locations, petitions and underground entrances | [World](world/README.md) |
| Prices and equipment properties | [Equipment guide](equipment/vogelfrei/README.md) |
| Starting money, work, services and pay | [Economy guide](balance/README.md) |
| Recruitment chances, starting abilities and kits | [Characters](characters/README.md) · [Name pools](town/sterzing_hiring_names.json) |
| Wizard research tiers, Cleric miracles and spell descriptions | [Spell catalogue](spells/README.md) |
| Wounds, saves and experience | [Class tables](classes/README.md) |
| Which actions a quirk favours | [Traits guide](traits/README.md) |
| Portraits, backgrounds and inventory art | [Godot artwork](../src/Tavern.Game/art/) |
| Music and sound effects | [Godot audio](../src/Tavern.Game/audio/README.md) |

## Edit and test in a game checkout

Edit UTF-8 JSON directly or save from the editor. Keep IDs stable for references and saves. Reordering entries can change seeded results.

Run from the repository root with Python 3.10+ and the .NET 8 SDK. On Windows use `python` for `python3`.

```sh
python3 tools/content.py find "rehearsals"
python3 tools/content.py list fox
python3 tools/content.py check
python3 tools/dialogue/dialogue.py check
dotnet run --project src/Tavern.Cli -- check-content
```

- `find` locates text and IDs, such as Elsbeth’s reply in [Raber’s visit](dialogue/opening/raber.json). `list` searches filenames. Both skip generated copies.
- The Python checks validate JSON, pack structure and dialogue. `check-content` builds the books and loads a fresh campaign through the game readers without writing a save.
- [Rebuild and restart the desktop game](../DEVELOPMENT.md) and play the affected scene in a new campaign. Saves retain dungeons, equipment and some conversations. Rebuilt balance rules can affect ongoing games.
- Review the diff and track new source files in Git before packaging. The desktop packager stages tracked files.

## Source files and generated books

For a folder with `pack.json`, edit the files **inside** it. The build replaces the sibling JSON file, such as `dialogue/personas.json`. See the [build manifest](CampaignContent.props) for all seven generated books. Run `python3 tools/content.py build` to refresh them separately.

References resolve from the file containing them.

| Example | What gets inserted |
|---|---|
| `{"$include":"rooms.json"}` | One JSON value |
| `{"$list":"scenes/*.json"}` | One entry per file, sorted by path |
| `{"$concat":"items/*.json"}` | The entries from several arrays, joined in path order |

Use padded prefixes and leave gaps for insertions. Keep drafts outside the pack. Matching JSON joins the book automatically and unreferenced JSON fails validation.

Small tables such as class rules and the opening purse load directly. New effects, simulation rules and destinations need engine support.

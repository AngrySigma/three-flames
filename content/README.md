# Editing The Three Flames

Start with a line you remember or an object you know. For example, to change what Vigil Raber says on his first visit, open [raber.json](dialogue/opening/raber.json). Each exchange has his speech and Elsbeth’s reply. Change one line, save in UTF-8 and check the campaign. To edit a different scene, search for a few words from it.

Run these commands from the game repository. On Windows, use `python` in place of `python3`.

```sh
python3 tools/content.py find "rehearsals"
python3 tools/content.py list fox
python3 tools/content.py check
dotnet run --project src/Tavern.Cli -- check-content
```

- **find** searches editable text and IDs, with a filename and line number for each match. **list** searches filenames. Both skip generated copies.
- **check** uses Python 3.10 or later, with no extra packages. It checks JSON and how the pieces fit together. For dialogue rules also run `python3 tools/dialogue/dialogue.py check`.
- **check-content** requires the .NET 8 SDK. It builds the books and loads a fresh campaign through the desktop game's readers, without writing a save. Some problems, such as a missing room reference, only appear here. This checks loading, not every possible action in play.

## Where to make a change

| What you want to edit | Source |
|---|---|
| A tavern conversation, its choices and endings | [One scene per file](dialogue/personas/scenes/) · [Add, import or export writing](../tools/dialogue/README.md) |
| The inheritance, visiting guests and plays | [Opening scenes](dialogue/opening/) |
| An adventurer asking to join | [Introductions](dialogue/introductions/) |
| Alternate journal lines for the same action | [Journal wording by topic](journal/) |
| The first room, its exits, a monster, loot or an action | [Dungeon editing guide](dungeons/README.md) |
| Quarry statues, their offerings, pictures and furnishings | [Statue tables](monsters/) · [Furnishing tables](encounters/) |
| A road encounter or a local rumour | [Basin guide](region/basin-road-encounters/README.md) · Dungeon leads also live under each site |
| Town locations, petitions and underground entrances | [World](world/) |
| Prices and equipment properties | [Equipment guide](equipment/vogelfrei/README.md) |
| Starting money, work, services and pay | [Economy guide](balance/README.md) |
| Recruitment chances, starting abilities and kits | [Characters](characters/) · [Name pools](town/sterzing_hiring_names.json) |
| Wizard research tiers, Cleric miracles and spell descriptions | [Spell catalogue](spells/README.md) |
| Wounds, saves and experience | [Class tables](classes/) |
| Which actions a quirk favours | [Traits guide](traits/README.md) |
| Portraits, backgrounds and inventory art | [Godot artwork](../src/Tavern.Game/art/) |
| Music and sound effects | [Godot audio](../src/Tavern.Game/audio/README.md) |

## How to edit safely

1. Change the smallest file that owns the value. Keep existing IDs and keys stable. Another file or a saved game may refer to them. Changing the *order* of entries can change the outcome of an adventure even with the same seed.
2. Run the checks above. Rebuild and restart the game you play. For a terminal playtest run `dotnet run --project src/Tavern.Terminal`. For the desktop game [build the Godot project](../DEVELOPMENT.md#open-the-projects). Use a new campaign to test changes. Existing saves carry their own dungeons, equipment catalogue and conversations. Some balance settings are read from the build and can affect ongoing games.
3. Review the diff and add new source files to Git before packaging. The [desktop packager](../DEVELOPMENT.md#package-the-desktop-playtest) stages tracked files. A published download only changes when you build another release.

### How the larger books work

A folder containing `pack.json` produces one generated file alongside it. For example, `dialogue/personas/pack.json` produces `dialogue/personas.json`. Changes to the generated file disappear at the next build. To regenerate without running the game, use `python3 tools/content.py build`.

The index uses ordinary JSON with three ways to refer to nearby files. Paths start from the file containing the reference.

| Example | What gets inserted |
|---|---|
| `{"$include":"rooms.json"}` | One JSON value |
| `{"$list":"scenes/*.json"}` | One entry per file, sorted by path |
| `{"$concat":"items/*.json"}` | The entries from several arrays, joined in path order |

Keep numbered prefixes padded to the same width. Use the gaps between numbers to insert a new entry. Keep drafts and backups outside the pack. An unreferenced JSON file fails the check, and a matching filename can add a draft to the game.

Small tables, such as a class or the opening purse, are read directly. Editing an existing value needs no C# change. New kinds of effects, new simulation rules and entirely new destinations still need engine support. The [build manifest](CampaignContent.props) lists the assembled books used by the game.

# Writing conversations for The Three Flames

Use the [standalone editor](../editor/README.md) to preview a conversation or apply an editor change file. The commands below work with individual scenes and dialogue books. Check the JSON shape before importing. Editor exports contain `changes`, while a dialogue book contains `dialogues`.

## Edit a scene

Open [personas/scenes](../../content/dialogue/personas/scenes). Each file contains one conversation, including its alternate endings. For example, [0360-juliana-one-dance.json](../../content/dialogue/personas/scenes/0360-juliana-one-dance.json) holds Juliana’s invitation. Edit the text in place and save as UTF-8. Leave the filename and ID intact. The four-digit prefix sets the reading and selection order. The [index](../../content/dialogue/personas/pack.json) includes the scene files automatically.

Use `unfinished` for every draft, including a revised scene. They play in the local review. Only the owner can decide a scene is `approved`. Keep that decision on the individual scene, even in a mixed file.

Run the following from the checkout root with Python 3.10 or later. No additional packages or game build are required. The first command checks the scene on its own. The second checks the whole persona collection, including IDs and duplicate pairs.

```sh
python3 tools/dialogue/dialogue.py check content/dialogue/personas/scenes/0360-juliana-one-dance.json
python3 tools/dialogue/dialogue.py check
```

## Bring in new writing

Copy [template.json](template.json) to `incoming.json` outside the source folder. The template is a complete example already in the game. Change its ID and lines for a new conversation. For a batch, put each additional object inside the same `dialogues` array, separated by commas. You can also send a single scene file directly. Keep exports, drafts awaiting import and backups outside the pack.

```sh
python3 tools/dialogue/dialogue.py check incoming.json
python3 tools/dialogue/dialogue.py import incoming.json --dry-run
python3 tools/dialogue/dialogue.py import incoming.json
```

The preview lists the paths that would change. Import validates the whole batch before writing. It updates changed scenes in place and appends new files in input order. Omitted IDs and identical scenes stay untouched. A conflicting edit stops the whole import. Add new scene files to Git when sharing a change.

To add a scene by hand, copy one scene file and give the copy a unique ID and a filename like `0630-juliana-new-song.json`. Use four digits, a hyphen and the exact ID. Import normally leaves a gap of ten between numbers. Put a scene into a gap only when you intend to change the order.

The next normal build regenerates `content/dialogue/personas.json`. You can also run `python3 tools/content.py build --root content/dialogue` to refresh it on its own. The editor reads the source scenes even when that generated file is missing or out of date. Rebuild and start a fresh linked campaign to play the new edition. Existing saves with a conversation book keep their own text and history. Import never edits a save.

## Export and review

```sh
python3 tools/dialogue/dialogue.py export all.json
python3 tools/dialogue/dialogue.py export juliana.json --speaker specialist --type plot
python3 tools/dialogue/dialogue.py export reading.md --markdown --status unfinished
```

Use a new filename each time. The speaker filter includes both sides of a pair. Use `--id juliana-two-buttons` for one exchange. Markdown is for reading. For edits, return the JSON with the same IDs.

```sh
python3 tools/dialogue/dialogue.py import juliana.json --replace --dry-run
python3 tools/dialogue/dialogue.py import juliana.json --replace
```

`--replace` changes the lines or review status in place. Keep the same speakers, type and trigger for an existing ID. Set changed drafts back to `unfinished`. For an owner-reviewed batch, mark only the accepted entries `approved` in JSON and add `--reviewed` to the import command. That flag permits explicit approvals and leaves other statuses alone.

## Work on a standalone book

Use `--book` before the command to work on a separate JSON book or a copy of the complete persona folder via its `pack.json`. For example, export first and then try an import against that copy.

```sh
python3 tools/dialogue/dialogue.py export copy.json
python3 tools/dialogue/dialogue.py --book copy.json import incoming.json --dry-run
python3 tools/dialogue/dialogue.py --book copy.json import incoming.json
python3 tools/dialogue/dialogue.py --book copy.json check
```

A standalone book needs only `dialogue.py`. The split source uses `tools/content.py` from the checkout. The editor refuses to use the generated game file as an import or export destination.

## Fields

| Speaker | ID |
| --- | --- |
| Elsbeth Leitner | `keeper` |
| Katryne Blome | `fighter` |
| Lorenzo Fasoli | `scholar` |
| Juliana Schlosser | `specialist` |
| Mogens Pedersen | `cleric` |

| `type` | `trigger` | What happens |
| --- | --- | --- |
| `minor` | `any` | Free tavern talk with Elsbeth. |
| `situational` | `morning`, `afternoon`, `evening` or `night` | Free talk during that watch. |
| `plot` | `level-1` through `level-5` | Spend a watch with Elsbeth to reach that level. The first matching entry plays. Edit that ID to change the playable scene. Additional drafts for that slot produce a warning. |
| `pair` | `friendship` or `rivalry` | Two adventurers talk after a shared dungeon trip. One entry per unordered pair. The trigger sets the kind of bond. |

Use lowercase letters, digits and single hyphens between words in each unique ID. Every exchange has exactly two distinct speakers. Either can start. List each line in speaking order with just `speaker` and `text`. Keep names out of the spoken text unless someone says them aloud. Version 2 accepts narration and optional keeper choices. The importer can still read a version 1 linear file. It writes version 2 on export or a changed merge.

## Narration and answers

The template is Juliana’s complete dance invitation. For a linear scene remove the entire `choices` field. For a choice, put all the lines leading up to it in the opening `lines` array, including speech from both participants. Give each option a different `text` for Elsbeth to say and a nonempty `lines` array for the rest of that path. Elsbeth’s selected reply becomes part of the transcript automatically. Each option ends the conversation. Replies change the scene, with the same time and level outcome on either path. Pair scenes play autonomously.

Insert an action anywhere in a lines array as `{"speaker":"narrator","text":"…"}`. Narration appears in italics where available. Leave out markup and speaker labels. The narrator is separate from the two participants. Markdown export shows every continuation for review.

Run the exchange checks with `python3 -B tools/dialogue/test_dialogue.py`.

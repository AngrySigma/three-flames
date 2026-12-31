# Writing conversations for The Three Flames

Copy [template.json](template.json) for a new file. Give the example a new `id`, replace the lines, then copy the whole object inside `dialogues` for each additional exchange. Separate objects with commas. Save as UTF-8. One file can mix characters and kinds of conversation. The [game file](../../content/dialogue/personas.json) has worked examples of every kind.

Use `unfinished` for drafts. They play in the local review. Only the owner can decide a scene is `approved`. Keep that decision on the individual scene, even in a mixed file.

## Bring in new writing

Run these commands from the game checkout with Python 3.10 or later. No packages are needed.

```sh
python3 tools/dialogue/dialogue.py check incoming.json
python3 tools/dialogue/dialogue.py import incoming.json --dry-run
python3 tools/dialogue/dialogue.py import incoming.json
```

The script validates the whole batch and merges it into `content/dialogue/personas.json`. New scenes append in order. Missing IDs in your batch leave the corresponding game scenes alone. Identical scenes do nothing. A conflicting edit stops the whole import. To try it on a copy, put `--book path/to/copy.json` before the command.

The build packages the game file. Rebuild and start a fresh linked campaign to play the new edition. Existing saves with a conversation book keep their own text and history. Import never edits a save.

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

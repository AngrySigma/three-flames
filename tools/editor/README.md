# The Three Flames content editor

Use the editor to write conversations, try replies and edit campaign records in a browser. The portable ZIP contains its own editable campaign. It needs Python 3.10 or later and a current browser. There is no game, Godot, .NET or package installation step for writers.

**Sending work back? Choose Review changes → Export changes before Save to checkout.** Send the downloaded JSON file. Saving clears the pending changes and makes the saved files the new starting point for your next draft.

## Open the portable editor

Extract the entire ZIP into a writable folder. Open **Three-Flames-Editor** and keep its contents together.

| System | Start the editor | Alternative from a terminal in this folder |
| --- | --- | --- |
| Windows | Double-click **Start Editor.cmd** | `py -3 -B tools/editor/editor.py` |
| Linux | Run `sh "Start Editor.sh"` | `python3 -B tools/editor/editor.py` |

If Windows has `python` instead of `py`, use `python -B tools/editor/editor.py`. Check the installed version with `python --version` or `python3 --version`.

Open **http://127.0.0.1:8876/** on the same computer. Use the exact address printed in the terminal. Leave the terminal open while editing. Press **Ctrl+C** there to stop. If the port is busy, append `serve --port 8877` to the Python command and use the new address. The server listens only on 127.0.0.1. Keep the writing service private.

## Try a conversation

1. Press **/** and search for `juliana-one-dance`. Open the scene from the library. You can also choose **New conversation** to start a scene.
2. In **Edit**, change Juliana’s first line. In **Live preview**, pick “Only if I get to lead.” Go back and try the other reply. On a smaller screen open **Preview**. Undo with **Ctrl+Z** and redo with **Ctrl+Shift+Z**.
3. For tables or dungeon data, use the form or **JSON**. Preserve IDs and value types. Fix any errors before leaving the JSON view.
4. Open **Review changes** and check the differences. **Export changes** downloads the pending records, including their original file hashes. **Import** opens a change file as a draft for review. Importing alone does not write files.

Drafts stay in this browser when storage is available. Export before switching computers, clearing browser data or changing editor copies. Use one editing tab at a time. Two copies served at the same address can share the browser's draft storage. If you export and save in several rounds, send all the change files in order so the recipient can apply each one against the matching version.

## Where saves go

| Mode | What happens |
| --- | --- |
| Hosted or static editor | Edit in the browser and export JSON. To write files, import that JSON into a local editor. |
| Extracted portable copy | **Save to checkout** validates and writes to the extracted `content/` folder. The original ZIP, installed game and other checkouts stay unchanged. |
| Local game checkout | Running the editor from the game repository writes to that repository's `content/` folder when you choose **Save to checkout**. Review the diff before committing. |

If a file changed since the draft began, the editor may reject it as stale. Keep your change file, reload the current source, compare the affected records and reapply the intended changes. Even a line-ending change can alter a file hash. Keep the hashes intact. If validation fails, fix the indicated record and try again. For a session token error, export the draft and reload from the current terminal address.

## Work with a change file

Run these commands from the extracted folder or the game repository root. Replace `changes.json` with the downloaded file path. On Windows substitute `py -3` for `python3`.

```sh
python3 -B tools/editor/editor.py check changes.json
python3 -B tools/editor/editor.py apply changes.json
```

`check` validates without writing. `apply` repeats validation and writes the changed sources on success. Use it only in the copy you intend to change. Both accept UTF-8 JSON up to 8 MiB. They check source revisions, record structure, pack assembly and dialogue rules. They cannot verify every gameplay reference or outcome.

To make a browser-only copy, run `python3 -B tools/editor/editor.py static preview` with a new or empty destination. Serve that folder over HTTP. The exported catalogue includes the authored material, so share it only with its intended readers.

## For game maintainers

Run the following from the full game repository with the .NET 8 SDK. The first command checks a proposed change file in a temporary build before applying it. The second checks the current checkout after applying or saving changes.

```sh
python3 -B tools/editor/check_game.py changes.json
dotnet run --project src/Tavern.Cli -- check-content
```

The game check loads the campaign through the game readers. Playtest the affected scene or route as well. Rebuild and restart the game and use a new campaign. Existing saves carry some old data. Track new source files before packaging a release. See `content/README.md` in the game repository.

To prepare a fresh writer copy, run `python3 -B tools/editor/portable.py Three-Flames-Editor.zip` from the full repository. Choose a new ZIP filename. It includes the current authored sources, including unpublished edits, and omits the generated books. The ZIP builder and game check are checkout-only tools.

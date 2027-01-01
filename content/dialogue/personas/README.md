# Tavern conversations

Edit one file in [scenes](scenes/). Each filename begins with four digits for ordering, followed by the dialogue ID. [Juliana’s dance](scenes/0360-juliana-one-dance.json) shows narration and two replies. Set drafts to `unfinished`.

Run `python3 tools/dialogue/dialogue.py check` from the checkout root. The game build combines the sources into `content/dialogue/personas.json` and replaces any manual edits to that generated file.

[Writing guide, template and import commands](../../../tools/dialogue/README.md)

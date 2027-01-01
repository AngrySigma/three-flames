# The inherited inn

Edit the UTF-8 JSON files here and rebuild the game. These are embedded Application resources. Start a new campaign to see the welcome again. For a later change, resume a save made before the visit arrived. The keeper keeps the exact title and transcript delivered to that save, even while the visit is unread.

| File | Earliest tick | Form |
| --- | ---: | --- |
| [inheritance.json](inheritance.json) | 0 | Arrival card |
| [raber.json](raber.json) | 5 | Playable visit |
| [paracelsus.json](paracelsus.json) | 13 | Conversation on a card |
| [play-one.json](play-one.json) | 18 | Play notice |
| [play-two.json](play-two.json) | 34 | Play notice |

Keep these filenames. [InnOpening.cs](../../../src/Tavern.Application/InnOpening.cs) uses them as saved scene IDs and schedules each scene after the previous acknowledgement.

For a card, change `title` and the strings in `lines`. Each string is one line, including any speaker label. Use an empty string between paragraphs. Keep the first and last lines nonempty.

For Raber, `title` is also his speaker label. Each object in `exchanges` gives his `speech` and the keeper’s clickable `reply`. Write the words alone. The game adds the names and dashes. Add or remove complete pairs, leaving at least one. His `closing` comes before End conversation. These are consecutive exchanges in a single visit. Keep all fields on one line each with no leading or trailing spaces.

To check the result, run the [inherited inn scenario](../../../tests/Tavern.Game.Tests/README.md#the-inherited-inn). It checks the cards, reply sequence, reload during the visit and notice history.

# First visits to the linked quarries

Run from the repository root with .NET 8 and Python 3. Supply the first seed
and number of consecutive seeds. Keep the JSONL file and the game revision
together. The original positional count and optional `--bold` still produce CSV.
Every kit, including CSV runs, requests one lantern and one flask of lamp oil
on each departure. Use returned stock first and buy only the shortfall.

```sh
dotnet build tools/QuarrySurvey -c Release
dotnet tools/QuarrySurvey/bin/Release/net8.0/QuarrySurvey.dll --matched 1 100 > trips.jsonl
python3 tools/QuarrySurvey/summarize.py trips.jsonl > summary.json
```

Each seed starts three fresh bundled campaigns. Run three Any Class calls,
advertise the latter two and offer Improved terms in display order up to
seven level-one hires. Buy one crowbar for town stock on the fourth watch.
Decline introductions and confirm ordinary costs. No retainers or edited saves.

* **Minimal** draws up to four hires without replacement from IDs in ordinal
  order using a separate Dice stream seeded by the campaign seed XOR
  `0x535552564559`. Bring personal gear, lantern and oil.
* **Supplied** sends the same draw with the lantern, oil, crowbar, two torches,
  rope, pole and one ration per person.
* **Considered** brings the same supplies. Each choice favors having a
  melee member, then a new class, then greater current Wounds plus Stamina,
  then Strength modifier. Ordinal ID breaks ties.

Use default Explore orders at Thuins. At expected return try Old Quarry
with the same team's mobile level-one members in town. No substitutes.
Count each first visit separately. The second trip includes effects of
the first one. These are paired campaigns, not identical encounter rolls.

Each seed has one JSON line per site and policy, even for skipped trips.
The summary includes all dispatched trips, matched seeds with equal departure
tick and size plus the same Minimal and Supplied IDs, and the four-person
subset of those matches. Skips are listed separately. Seed lists allow
single-campaign replay with `--matched SEED 1`.

* `arrived` and `missingAtDue` use the expected return tick. For absences,
  load an isolated copy and pass another 12 watches without rescue. This
  leaves the next dispatch on the original timeline. `returned`, `confirmed`
  (town memorial), `missing` (neither back nor confirmed) and `noReturn`
  (trips with nobody back) use the end of observation. The summary counts
  trips with any outstanding absences at due time in `overdueTrips`, trips
  with nobody back then in `noReturnAtDue` and people still missing without
  evidence of death at the end in `unresolved`.
* `deadAtDue` and `deaths` include private evidence from death observations
  and remains. They overlap with missing people. `wipedOut` requires such
  evidence for everyone. `stranded` and `captive` are private states at due
  time. `wounded` counts returnees below their departure Wounds.
* Fights use the starter dog's combat marker or the large dungeon's fight
  records. Retreats count retreat choices. `bait` counts witnessed dog
  feeding and `tools` lists selected equipment responses in dungeon stages.
  A choice alone does not establish success.
* `treasure` and `tavern` sum reported gross treasure and tavern proceeds
  in silver before expenses. Rooms and passages use published knowledge,
  turns use the simulation trace, and `unlocked` checks access to the larger
  quarry at Thuins' expected return.

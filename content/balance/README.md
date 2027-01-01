# Tuning the Sterzing economy

Edit these three JSON files and rebuild the game. A new process reads them from Tavern.Core. Start a fresh campaign when comparing two sets of rules. Use whole numbers and keep key spelling and case. Unknown and duplicate keys fail loading.

## Which price should I edit?

| Change | Source | When it applies |
| --- | --- | --- |
| Starting money | `economy.json` → `starting_sechser` | New ordinary campaigns |
| Pay for working at the inn | `economy.json` → `work_sechser` | Per watch worked, credited at dawn |
| Staff costs | `weekly-pay.json` | Standard and improved contracts, per week |
| Lodging, cellar, books, ale, doctor | `services.json` | A visit to the named site |
| Equipment including ordinary supplies | [Equipment groups](../equipment/vogelfrei/items/) → `city_price_kreuzer` | At the seller and during preparation, before discounts |

A Sechser is 60 Kreuzer. A Gulden is 10 Sechser. Prices called `silver` in the services file are in Sechser. A day has four watches and a week has 28. For example, setting `work_sechser` to 12 pays 24 Sechser for two watches at the next dawn.

## Rules for editing

- In `economy.json` the starting purse, pay per watch, initial beds, maximum treatment days per booking and commission duration must be positive. Commission watches start after purchase. Use increasing positive point thresholds and increasing discount percentages from 1 through 99. An empty array disables discounts. A conversation earns two points and another visit earns one. The highest reached tier applies on the next visit. The reduction rounds down in the quoted unit.
- In `weekly-pay.json` keep one row for each of the six hire kinds. Both rates must be positive, with improved pay at least as high as standard pay. Weekly pay and the starting purse must fit in a signed 32-bit integer after conversion to Kreuzer.
- In `services.json` keep one row per existing service in display order. Use the exact service ID, a site that costs one watch to visit, a nonblank name and a positive `silver` price. Optional fields default to zero and must be nonnegative. `lead_watches` delays completion. `beds` and `research_value` add capacity on completion. `daily_income` and `daily_cost` start on the next dawn after completion. Costs need an income entry. Treatment has only a price per patient per day. Two patients for three days cost six times the quoted amount.
- The six preparation supplies must remain regular stock at the market with their existing load classes and a positive fixed city price. For example, changing the city price of rope to 123 charges 123 Kreuzer for one at the seller and 123 for each missing rope during preparation. Owned ropes count first.

## Existing saves

Campaign saves carry their equipment catalogue, so later equipment price changes apply to new campaigns. The original modes without a market keep their historical prices. Old saves without an opening grant keep their 500 Sechser fallback. Funded market tests keep 240,000 Kreuzer.

The other settings are embedded rules. Changing the opening grant can invalidate a save with an explicit grant. The game checks receipt prices, discounts, site IDs, commission dates and treatment lengths against the active rules. Changing those rules can invalidate older receipts. Income, work, beds and library values are calculated from the ledger with the current settings. A change can affect previous days or invalidate a saved account. Weekly rates affect later quotes and renewals. Keep the matching build for a campaign you intend to resume.

## Focused checks

Run these from the game root. Use the workspace CPU queue on the shared VM.

```sh
dotnet test tests/Tavern.Core.Tests --filter FullyQualifiedName~EconomySettingsTests
dotnet test tests/Tavern.Application.Tests --filter FullyQualifiedName~BalanceDataTests
```

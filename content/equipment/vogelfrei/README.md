# Editing equipment

The source is [items/](items/), grouped by the first and last item ID in each file.
For example, the [ladder to lock group](items/100-ladder-10-to-lock.json) contains
the lantern and lamp oil. Search for `"id": "lamp-oil"` to find the exact row.

1. Edit the existing row. Preserve its ID, category and position when changing a
   name or price. Encounter requirements, the preparation menu and purchases
   refer to IDs.
2. From the repository root run `python3 tools/content.py check`. It checks pack
   structure, JSON and duplicate IDs. Run `python3 tools/content.py build` to
   regenerate the runtime catalogue `content/equipment/vogelfrei.json`. A normal game build
   also regenerates it. Commit the edited source files.
3. Use a new campaign to check the market. The game validates equipment fields
   when loading the catalogue. Existing market saves carry their own catalogue.
   The loader can restore missing armour protection in older saves.

## Fields

- `city_price_kreuzer` is the city list price per `unit`, in whole positive
  Kreuzer before discounts. Market campaigns also use it for the six preparation
  supplies. A rural price can be `null` when unavailable. In that case set
  `rural_price_is_minimum` to `false`.
- `purchase_kind` is `stock` or `commission`. Category determines the seller.
  Keep rope, torch, rations, lantern, pole and lamp-oil available as regular
  market stock with fixed prices and their existing load kinds.
- `load_kind` is `ordinary`, `oversized`, `metal-armour` or `heavy-armour`.
  The `source` block records the original table and its wording. Armour
  protection comes from `tabletop.melee`. Changing a source label alone has
  no effect on price or load.
- For a new item, copy a similar record and choose a unique ID up to 100
  characters long. Start with a lowercase ASCII letter and use only lowercase
  ASCII letters, digits and hyphens. Give it a name and a unit. An item needs
  separate support for any new encounter action.

[pack.json](pack.json) concatenates every JSON array in `items/` in filename
order. Preserve row order within files. If a group grows too large, move its
tail to a new array with a prefix between that group and the next, such as
`105` between `100` and `110`. Keep drafts outside the pack.

# Town frame

Use `Flow(left)` and `Flow(right)` in [TownLayout.cs](../../../adapters/TownLayout.cs) for side menus. [TownFrame.cs](../../../adapters/TownFrame.cs) layers shutters, overlapping portraits, menu content, beams and readouts in that order. Dialogue hides the shutters. Departure and regional views retain clearance on each visible side.

## Replacing joinery

- The [left](joinery/left.webp) and [right](joinery/right.webp) shutters are 492 × 827. Include the rail, shadow and reading gap in `ProtectedUprightWidth` (63 source pixels on the inner edge). Uniform cover scaling pins the inner edge and crops the outside. On resize, project the protected strip at that scale, subtract the scaled 12-pixel overlap and round up. Leave 17 logical pixels at the screen edge.
- At logical width 1600 the [top](joinery/top.webp) and [bottom](joinery/bottom.webp) beams occupy 91 and 34 pixels. The panes extend 8 pixels under the beams. Default menu padding is 25 pixels vertically.
- On the 3200 × 182 top beam the letter occupies x = 267–367, y = 25–137. Keep the 200 × 224 [sealed](joinery/notice-new.png) and [open](joinery/notice-read.png) icons right-aligned in the wider hit area. Check the rope, date and treasury shelf with the [notice letter test](../../../../../tests/Tavern.Game.Tests/README.md#notice-letter).

## Menu bounds

For the three-pane layout, check these logical intervals with exclusive upper bounds.

| Canvas | Left x | Right x | Both y |
| --- | --- | --- | --- |
| 1600 × 900 | 17–429 | 1171–1583 | 108–849 |
| 1600 × 1000 | 17–421 | 1179–1583 | 108–949 |

Check visible rows, focus outlines and wrapped text after resizing, filtering to one item, clearing the filter and scrolling to the last row. A visible scrollbar reserves another 14 pixels inside the menu, leaving 12 clear around a two-pixel focus outline.

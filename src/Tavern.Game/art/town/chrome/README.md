# Town frame guides

The city, tavern, contacts and sheets share one frame. Use `Flow(left)` and
`Flow(right)` for the menus so their scrollbars and row contents stay on the
planks. Keep additional scenery and portraits inside the central stage unless
the composition explicitly calls for an overlap.

## Artwork coordinates

- Each shutter is 492 × 827. Protect the inner 63 source pixels for the
  upright, shadow and clear space. This is x = 429…492 on the left and
  x = 0…63 on the right, with an exclusive upper endpoint. The rails differ
  in width, so the common strip follows the wider right rail.
- The images use uniform cover scaling, pinned to the stage edge of each
  shutter. The outside is cropped. Project the protected strip through that
  scale, subtract the shutter's overlap into the stage (12 at design width)
  and round up to a whole logical pixel. Keep 17 logical pixels clear at the
  outer edges. Recalculate when a shutter resizes.
- At a logical width of 1600 the upper and lower beams occupy 91 and 34
  pixels. The panes start eight pixels under the joinery at both ends.
  Menu content begins 25 pixels into the pane, leaving 17 pixels of clearance
  below the top beam and above the bottom beam.
- At 1600 × 900 the left and right usable rectangles span x = 17…429 and
  1171…1583, y = 108…849. At 1600 × 1000 they span x = 17…421 and
  1179…1583, y = 108…949. The stage and protected wooden strips between
  these rectangles are off limits for side menus.

## Intentional overlays

The time, currency, letter and menu use the beam. Keep the treasury shelf
clear for Menu. At 3200 × 182 the letter occupies x = 267…367, y = 25…137,
between the rope and date plaque. Right-align the 200 × 224 image in the
wide original button so the click target includes the wood to its left.
The red seal indicates unread news or a due decision. The open letter
still opens history. The map pins, location
plaque, contact sprite, parchment and character portraits belong to the
stage. Portraits may overlap a rail beneath the menu layer. Dialogue replaces
the shutters. Decision cards and the full map use separate overlays.
Departure and regional views retain the same shutter rule on their visible side.

When replacing art, measure its inner rail including the shadow, update
`ProtectedUprightWidth` in TownFrame and verify actual menu and scrollbar
rectangles against both projected rails at 16∶9 and 16∶10. For vertically
scrolling content check the visible slice, including the horizontal extent
of the content. Verify with a clean background and again with live controls.

## Scrollbar clearance

The scroll track stays within the panel bounds. A visible vertical bar also
reserves 14 logical pixels on its content side, leaving at least 12 clear
pixels even with a two-pixel focus outline. Hidden bars release that space.
Measure visible rows, card borders, wrapped labels and the search field
against the actual track separately from the artwork test. Repeat after
filtering the list down to one item, clearing the filter and scrolling to
the final row.

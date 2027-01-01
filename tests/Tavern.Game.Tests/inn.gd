extends SceneTree

# Use an isolated campaign save. See README.md for the three passes.
const BEATS := {
    0: "Fold it again.",
    5: "Good day, neighbour.",
    13: "his boots before he asked for water",
    18: "The Judge’s Donkey",
    34: "A Bed for Mary"
}
const WATCHES := ["Morning", "Afternoon", "Evening", "Night"]
var town: Control
var transitions := 0

func _initialize():
    run.call_deferred()

func check(ok: bool, message: String):
    if not ok:
        push_error(message)
        quit(1)

func button(prefix: String) -> Button:
    for b in town.find_children("*", "Button", true, false):
        if b.is_visible_in_tree() and not b.disabled and (b.text.begins_with(prefix) or b.accessibility_name == prefix):
            return b
    return null

func labels_with(text: String) -> Array:
    return town.find_children("*", "Label", true, false).filter(
        func(l): return l.is_visible_in_tree() and text in l.text)

func press(prefix: String):
    var b := button(prefix)
    if not b:
        check(false, "Missing " + prefix)
        return
    b.pressed.emit()
    for frame in 600:
        await process_frame
        if not is_instance_valid(b) or not b.is_visible_in_tree() or not b.text.begins_with(prefix):
            for i in 4:
                await process_frame
            return
    check(false, "Still waiting for " + prefix)

func beat(tick: int):
    var date := "Day %d · %s" % [1 + floori(tick / 4.0), WATCHES[tick % 4]]
    check(labels_with(date).size() == 1, "Missing date " + date)
    check(labels_with(BEATS[tick]).size() == 1, "Missing scene at " + date)
    var ok := button("OK")
    check(ok != null and ok.has_focus(), "Missing acknowledgement focus")
    if not ok:
        return
    var card := ok.get_parent()
    check(card.find_children("*", "Button", true, false).size() == 1, "Unexpected choice")
    var scroll: ScrollContainer = card.find_children("*", "ScrollContainer", true, false)[0]
    check(scroll.scroll_vertical == 0 and not scroll.get_h_scroll_bar().visible, "Wrong initial scroll")
    var text: Label = scroll.find_children("*", "Label", true, false)[0]
    check(text.text.contains("\n") == (tick < 18), "Unexpected paragraph breaks")
    var rect := ok.get_global_rect()
    check(town.get_global_rect().encloses(card.get_global_rect()), "Card exceeds screen")
    scroll.scroll_vertical = int(scroll.get_v_scroll_bar().max_value)
    await process_frame
    await process_frame
    check(text.get_global_rect().end.y <= scroll.get_global_rect().end.y + 1, "Last line clipped")
    check(ok.get_global_rect() == rect, "OK moved while scrolling")
    print("Read ", date, " · ", text.size, " · scroll ", scroll.scroll_vertical)

func history():
    check(not button("OK"), "Acknowledged notice repeated")
    await press("Notices")
    var last := -1
    for phrase in BEATS.values():
        var labels := labels_with(phrase)
        check(labels.size() == 1, "Missing or duplicate " + phrase)
        if labels.size() != 1:
            return
        var position: int = labels[0].get_index()
        check(last == -1 or position < last, "Wrong history order")
        last = position

func run():
    town = load("res://scenes/Town.tscn").instantiate()
    town.child_entered_tree.connect(func(n):
        if n.name == "WatchTransition":
            transitions += 1)
    root.add_child(town)
    for i in 10:
        await process_frame
    var args := OS.get_cmdline_user_args()
    if "--history" in args:
        await history()
    else:
        await beat(0)
        if "--load" in args:
            await press("OK")
            await press("The Three Flames")
            for tick in range(1, 35):
                await press("Pass watch")
                if tick % 4 == 0:
                    await press("Continue")
                if BEATS.has(tick):
                    await beat(tick)
                    await press("OK")
                check(not button("OK"), "Unexpected notice at tick " + str(tick))
                check(transitions == tick, "Wrong watch count at tick " + str(tick))
            await history()
    town.queue_free()
    # Fixed frames can finish a scene timer before the Dummy audio thread drains.
    for i in 15:
        OS.delay_msec(20)
        await process_frame
    print("PASS inn ", transitions, " watches")
    quit()

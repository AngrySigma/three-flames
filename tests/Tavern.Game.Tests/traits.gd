extends SceneTree

# Use seed 5 in the layout fixture, or its four-trait copy described in README.md.
var town: Control

func _initialize():
    run.call_deferred()

func click(text: String) -> bool:
    for frame in 180:
        for button in town.find_children("*", "Button", true, false):
            if button.is_visible_in_tree() and button.text == text and not button.disabled:
                button.pressed.emit()
                for i in 4:
                    await process_frame
                return true
        await process_frame
    push_error("Missing button " + text)
    return false

func inspect_sheet() -> bool:
    for text in ["The Three Flames", "Rooms", "Katryne Blome"]:
        if not await click(text):
            return false
    var scroll: ScrollContainer = town.find_child("CharacterDetails", true, false)
    if not scroll or scroll.get_h_scroll_bar().visible:
        return false
    var labels := scroll.find_children("*", "Label", true, false)
    var expected := ["Taciturn"]
    if "--load" in OS.get_cmdline_user_args():
        expected = ["Night Owl", "Afraid of the Dark", "Superstitious", "Thrifty"]
    if labels[0].text != "Traits" or labels[1 + 2 * expected.size()].text != "Equipment":
        return false
    for i in expected.size():
        var name_label: Label = labels[1 + 2 * i]
        var effect: Label = labels[2 + 2 * i]
        if name_label.text != expected[i] or effect.text.is_empty():
            return false
        scroll.ensure_control_visible(effect)
        await process_frame
        await process_frame
        if not scroll.get_global_rect().grow(1).encloses(effect.get_global_rect()):
            push_error("Clipped trait effect " + effect.text)
            return false
    var bar := scroll.get_v_scroll_bar()
    if bar.visible != (expected.size() == 4):
        return false
    scroll.ensure_control_visible(labels.back())
    await process_frame
    await process_frame
    print("Last row ", labels.back().get_global_rect(), " scroll ", bar.value, "/", bar.max_value - bar.page)
    if not scroll.get_global_rect().grow(1).encloses(labels.back().get_global_rect()):
        return false
    if not await click("‹  Close"):
        return false
    return town.find_child("CharacterDetails", true, false) == null

func run():
    # Keep the 1600 × 900 canvas even on a square headless display.
    root.content_scale_aspect = Window.CONTENT_SCALE_ASPECT_KEEP
    town = load("res://scenes/Town.tscn").instantiate()
    root.add_child(town)
    var ok := await inspect_sheet()
    town.queue_free()
    await create_timer(0.35).timeout
    if ok:
        print("PASS traits")
    else:
        push_error("Character traits or scroll layout")
    quit(0 if ok else 1)

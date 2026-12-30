extends SceneTree

# Use --save with a fresh path, then --load the same path. Never use a player save.
var town: Control
var transitions := 0

func _initialize():
    run.call_deferred()

func check(ok: bool, message: String):
    if not ok:
        push_error(message)
        quit(1)

func label(text: String) -> bool:
    for l in town.find_children("*", "Label", true, false):
        if l.is_visible_in_tree() and l.text == text:
            return true
    return false

func button(prefix: String) -> Button:
    for b in town.find_children("*", "Button", true, false):
        if b.is_visible_in_tree() and not b.disabled and b.text.begins_with(prefix):
            return b
    return null

func click(prefix: String):
    for frame in 240:
        var b = button(prefix)
        if b:
            b.pressed.emit()
            await process_frame
            await process_frame
            return
        await process_frame
    check(false, "Missing " + prefix)

func send_repeats():
    for pressed in [true, false]:
        for key in [KEY_N, KEY_ESCAPE, KEY_ENTER, KEY_M]:
            var event = InputEventKey.new()
            event.keycode = key
            event.pressed = pressed
            Input.parse_input_event(event)
        var pad = InputEventJoypadButton.new()
        pad.button_index = JOY_BUTTON_A
        pad.pressed = pressed
        Input.parse_input_event(pad)
        var mouse = InputEventMouseButton.new()
        mouse.button_index = MOUSE_BUTTON_LEFT
        mouse.position = town.get_viewport().get_final_transform() * button("Pass watch").get_global_rect().get_center()
        mouse.pressed = pressed
        Input.parse_input_event(mouse)

func watch(action: String, key: String, clock: String):
    var before = transitions
    button(action).pressed.emit()
    for frame in 180:
        if town.has_node("WatchTransition"):
            break
        await process_frame
    var layer = town.get_node_or_null("WatchTransition")
    if not layer:
        check(false, "No transition on " + action)
        return
    check(layer.has_node(key), "Wrong painting for " + action)
    var painting: Control = layer.get_node(key)
    var date: Label
    for l in town.find_children("*", "Label", true, false):
        if l.material is ShaderMaterial and l.material.shader.resource_path == "res://art/watch/chalk.gdshader":
            date = l
            break
    check(date != null, "Missing chalk shader")
    var effects := {}
    var elapsed := 0.0
    while town.has_node("WatchTransition"):
        for p in layer.find_children("*", "AudioStreamPlayer", true, false):
            var file: String = p.stream.resource_path.get_file().get_basename()
            if not effects.has(file):
                effects[file] = elapsed
            check(is_equal_approx(p.pitch_scale, 1.0 if file == key else 0.5), "Wrong sound speed for " + file)
            check(p.stream.loop_mode == AudioStreamWAV.LOOP_DISABLED, "Looping effect")
        check(effects.size() == layer.find_children("*", "AudioStreamPlayer", true, false).size(), "Duplicated effect")
        if elapsed > 0.25:
            var chalk_time: float = date.material.get_shader_parameter("elapsed")
            check(abs(chalk_time - (0.20 + (elapsed - 0.20) * 0.5)) < 0.04, "Chalk speed")
            check((date.text == clock) == effects.has("write"), "Clock and writing out of sync")
        if elapsed > 0.25 and elapsed < 0.72:
            check(painting.modulate.a > 0.99, "Painting faded early")
        if elapsed > 1.05:
            check(painting.modulate.a < 0.01, "Painting lingered through lettering")
        if key == "inn" and elapsed < 1.55:
            send_repeats()
        await process_frame
        elapsed += town.get_process_delta_time()
    check(transitions == before + 1 and elapsed >= 1.60 and elapsed <= 1.72, "Watch duration or duplicate")
    check(effects.keys() == [key, "wipe", "write"], "Missing effect or wrong order")
    check(abs(effects.wipe - 0.20) < 0.06 and abs(effects.write - 0.84) < 0.06, "Effect timing")
    check(label(clock), "Unexpected clock after " + action)
    print(key, " ", elapsed, " s ", effects)

func run():
    town = load("res://scenes/Town.tscn").instantiate()
    town.child_entered_tree.connect(func(n):
        if n.name == "WatchTransition":
            transitions += 1)
    root.add_child(town)
    await process_frame
    if "--save" in OS.get_cmdline_user_args():
        await click("The Three Flames")
        await click("Prepare expedition")
        check(transitions == 0, "Opening draft spent time")
        await watch("Finish without dispatching", "prepare", "Day 1\nAfternoon")
        await click("Great hall")
        await watch("Run the inn", "inn", "Day 1\nEvening")
        check(label("Due at dawn\n1 G") and not label("Keeper’s notices"), "Wrong earnings or shortcut leaked")
        await watch("Run the inn", "inn", "Day 1\nNight")
        check(label("Due at dawn\n2 G"), "Earnings did not accumulate")
        await watch("Pass watch", "pass", "Day 2\nMorning")
        check(label("Due at dawn\n0 kr") and label("17 Gulden"), "Dawn payment")
        check(transitions == 4, "Repeated input advanced time")
    else:
        check(transitions == 0 and label("Day 1 · Tavern accounts"), "Pending ledger lost on reload")
        await click("Continue")
        await click("Notices")
        await click("Daily accounts")
        check(label("17 Gulden") and not button("Continue"), "Wrong historical ledger")
        await click("Close accounts")
        await click("‹  Close notices")
        await click("Smithy")
        await click("Visit ·")
        check(transitions == 0, "Navigation spent time")
        await watch("Finish visit", "visit", "Day 2\nAfternoon")
        await click("The Three Flames")
        await watch("Gather rumours", "rumours", "Day 2\nEvening")
        await click("Hire retainers")
        await click("Characters")
        town.find_children("*", "OptionButton", true, false)[0].item_selected.emit(1)
        await click("Confirm search")
        check(transitions == 2, "Starting recruitment spent time")
        await watch("Finish recruitment", "hire", "Day 2\nNight")
        await click("Great hall")
        await watch("Pass watch", "pass", "Day 3\nMorning")
        await click("Continue")
        await click("Notices")
        await click("Daily accounts")
        check(label("Day 2 · Tavern accounts"), "Newest account missing")
        await click("‹  Earlier")
        check(label("Day 1 · Tavern accounts") and label("17 Gulden"), "Lost prior balance")
        await click("Later")
        check(label("Day 2 · Tavern accounts"), "Could not return to day two")
    town.queue_free()
    await create_timer(0.35).timeout
    print("PASS watch")
    quit()

extends SceneTree

# Use --save with a fresh path, then --load the same path. Never use a player save.
var town: Control
var transitions := 0
var failed := false
var action_mix := AudioEffectCapture.new()
var board_mix := AudioEffectCapture.new()

func _initialize():
    run.call_deferred()

func check(ok: bool, message: String):
    if not ok:
        failed = true
        push_error(message)
        quit(1)

func label(text: String) -> bool:
    for l in town.find_children("*", "Label", true, false):
        if l.is_visible_in_tree() and l.text == text:
            return true
    return false

func button(prefix: String) -> Button:
    for b in town.find_children("*", "Button", true, false):
        if b.is_visible_in_tree() and not b.disabled and (b.name == prefix or b.text.begins_with(prefix) or b.accessibility_name == prefix):
            return b
    return null

func click(prefix: String):
    for frame in 240:
        var b = button(prefix)
        if b:
            b.pressed.emit()
            await process_frame
            await process_frame
            if prefix in ["OK", "End conversation", "Cancel preparation"]:
                for i in 600:
                    if not is_instance_valid(b) or not b.is_inside_tree():
                        return
                    await process_frame
                check(false, "Notice did not close")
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

# Check the actual mixer output as well as player state. Player.stop() can
# leave a short fade in the next audio block. Keep music off both test buses.
func capture_effects():
    for tap in [action_mix, board_mix]:
        var index := AudioServer.bus_count
        AudioServer.add_bus()
        AudioServer.set_bus_name(index, "Action" if tap == action_mix else "Board")
        tap.buffer_length = 3.0
        AudioServer.add_bus_effect(index, tap)
    node_added.connect(func(p):
        if p is AudioStreamPlayer and p.get_parent().name == "WatchTransition":
            check(p.bus == &"Effects", "Wrong effects bus for " + p.name)
            p.bus = "Board" if p.name in [&"wipeSound", &"writeSound"] else "Action")

func check_mix(key: String):
    AudioServer.lock()
    var action := action_mix.get_buffer(action_mix.get_frames_available())
    var board := board_mix.get_buffer(board_mix.get_frames_available())
    AudioServer.unlock()
    check(action.size() == board.size(), "Unaligned audio capture")
    var last := action.size() - 1
    while last >= 0 and action[last].is_zero_approx():
        last -= 1
    # A previous board fade may finish during the new action's silent lead-in.
    var first := 0
    while first < action.size() and action[first].is_zero_approx():
        first += 1
    while first < board.size() and board[first].is_zero_approx():
        first += 1
    check(last >= 0 and first < board.size(), "Empty audio capture")
    check(last < first, key + " mixed with board audio")
    print(key, " gap (ms) ", (first - last - 1) * 1000.0 / AudioServer.get_mix_rate())

func watch(action: String, key: String, clock: String, delayed := false):
    var before = transitions
    if not delayed:
        AudioServer.lock()
        action_mix.clear_buffer()
        board_mix.clear_buffer()
        AudioServer.unlock()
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
    var primary: AudioStreamPlayer = layer.get_node(key + "Sound")
    while town.has_node("WatchTransition"):
        var players := layer.find_children("*", "AudioStreamPlayer", true, false)
        for p in players:
            var file: String = p.stream.resource_path.get_file().get_basename()
            if file.is_empty():
                file = p.stream.resource_name
            if not effects.has(file):
                check(p.playing, "Missed start for " + file)
                var limit := 0.45 if file == key else (0.46 if file == "wipe" else 0.70)
                var source = load("res://audio/watch/" + file + ".wav")
                check(source.get_length() <= limit + 0.0001, "Recording too long for " + file)
                check(p.stream.get_length() <= limit + 0.0251, "Excessive lead-in for " + file)
                effects[file] = elapsed
                p.tree_exiting.connect(func(): check(not p.playing, "Effect still playing on exit: " + file))
            if p != primary:
                check(not primary.playing, key + " overlaps " + file)
            check(is_equal_approx(p.pitch_scale, 1.0), "Wrong sound speed for " + file)
            check(p.stream.loop_mode == AudioStreamWAV.LOOP_DISABLED, "Looping effect")
        check(effects.size() == players.size(), "Duplicated effect")
        if elapsed > 0.25:
            var chalk_time: float = date.material.get_shader_parameter("elapsed")
            check(abs(chalk_time - (0.20 + (elapsed - 0.20) * 0.5)) < 0.04, "Chalk speed")
            check((date.text == clock) == effects.has("write"), "Clock and writing out of sync")
        if elapsed > 0.25 and elapsed < 0.72:
            check(painting.modulate.a > 0.99, "Painting faded early")
        if elapsed > 1.05:
            check(painting.modulate.a < 0.01, "Painting lingered through lettering")
        if key == "inn" and elapsed < 1.55 and not delayed:
            send_repeats()
        await process_frame
        elapsed += town.get_process_delta_time()
    check(transitions == before + 1, "Duplicate transition")
    check(effects.keys() == [key, "wipe", "write"], "Missing effect or wrong order")
    check(effects[key] == 0.0, "Late action")
    if delayed:
        check(abs(effects.wipe - 1.0) < 0.04 and effects.write == effects.wipe, "Both cues must start on the delayed frame")
    else:
        check_mix(key)
        check(elapsed >= 1.60 and elapsed <= 1.72, "Watch duration")
        check(abs(effects.wipe - 0.47) < 0.06 and abs(effects.write - 0.84) < 0.06, "Effect timing")
    check(label(clock), "Unexpected clock after " + action)
    print(key, " ", elapsed, " s ", effects)

func run():
    if "--delayed" not in OS.get_cmdline_user_args():
        capture_effects()
    town = load("res://scenes/Town.tscn").instantiate()
    town.child_entered_tree.connect(func(n):
        if n.name == "WatchTransition":
            transitions += 1)
    root.add_child(town)
    await process_frame
    if "--save" in OS.get_cmdline_user_args():
        await click("OK") # Inheritance
        check(transitions == 0, "Opening spent time")
    if "--delayed" in OS.get_cmdline_user_args():
        await click("The Three Flames")
        await watch("Run the inn", "inn", "Day 1\nAfternoon", true)
    elif "--save" in OS.get_cmdline_user_args():
        await click("The Three Flames")
        await click("Prepare expedition")
        check(transitions == 0, "Opening draft spent time")
        await click("Cancel preparation")
        check(transitions == 0 and label("Day 1\nMorning"), "Cancel spent a watch")
        await click("Great hall")
        await watch("Pass watch", "pass", "Day 1\nAfternoon")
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
        check(button("RaberReply") != null, "Missing Raber visit")
        while button("RaberReply"):
            await click("RaberReply")
        await click("End conversation")
        check(transitions == 1, "Raber spent a watch")
        await click("The Three Flames")
        await watch("Gather rumours", "rumours", "Day 2\nEvening")
        await click("Close rumours")
        await click("Hire retainers")
        await click("Characters")
        town.find_children("*", "OptionButton", true, false)[0].item_selected.emit(1)
        await click("Confirm search")
        check(transitions == 2, "Starting recruitment spent time")
        await click("Improved")
        await watch("Finish recruitment", "hire", "Day 2\nNight")
        await click("Prepare expedition")
        await click("+  ")
        await click("Review departure")
        await watch("Confirm departure · 1 watch", "prepare", "Day 3\nMorning")
        await click("Continue")
        await click("Notices")
        await click("Daily accounts")
        check(label("Day 2 · Tavern accounts"), "Newest account missing")
        await click("‹  Earlier")
        check(label("Day 1 · Tavern accounts") and label("17 Gulden"), "Lost prior balance")
        await click("Later")
        check(label("Day 2 · Tavern accounts"), "Could not return to day two")
    town.queue_free()
    if "--delayed" in OS.get_cmdline_user_args():
        # Fixed frames run faster than the audio thread. Allow real time for teardown.
        for i in 15:
            OS.delay_msec(20)
            await process_frame
    await create_timer(0.35).timeout
    if failed:
        quit(1)
        return
    print("PASS watch")
    quit()

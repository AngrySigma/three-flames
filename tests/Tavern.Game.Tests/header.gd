extends SceneTree

# Two ordinary desktop launches using a disposable Linux profile. See README.md.
const ACTIVE := "user://town.json"
var output := OS.get_environment("HEADER_PREFIX")
var deadline := 0

func _initialize():
    run.call_deferred()

func check(ok: bool, message: String):
    if not ok:
        push_error(message)
        quit(1)

func button(prefix: String) -> Button:
    for b in root.find_children("*", "Button", true, false):
        if b.is_visible_in_tree() and b.text.begins_with(prefix):
            return b
    return null

func label(text: String) -> bool:
    for l in root.find_children("*", "Label", true, false):
        if l.is_visible_in_tree() and text in l.text:
            return true
    return false

func settle():
    for frame in 8:
        await process_frame

func wait_for(prefix: String):
    for frame in 600:
        if button(prefix):
            await settle()
            return
        await process_frame
        OS.delay_msec(4)
    check(false, "Missing " + prefix)

func mouse(point: Vector2):
    var motion := InputEventMouseMotion.new()
    motion.position = point
    root.push_input(motion, true)
    for down in [true, false]:
        var event := InputEventMouseButton.new()
        event.position = point
        event.button_index = MOUSE_BUTTON_LEFT
        event.pressed = down
        root.push_input(event, true)
    await settle()

func key(code: Key):
    for down in [true, false]:
        var event := InputEventKey.new()
        event.keycode = code
        event.pressed = down
        root.push_input(event)
    await settle()

func capture(suffix: String):
    if output != "":
        RenderingServer.force_draw()
        check(root.get_texture().get_image().save_jpg(output + "-" + suffix + ".jpg", 0.94) == OK, "Capture failed")

func state(letter: Button, unread: bool):
    var name := "notice-new.png" if unread else "notice-read.png"
    check(letter.icon.resource_path.ends_with(name) and letter.text == "", "Wrong letter " + name)
    check("Notices" in letter.accessibility_name and "N" in letter.tooltip_text, "Missing keyboard help")
    check(letter.accessibility_description == letter.tooltip_text, "Missing accessible summary")
    check(("%d unread" % int(unread)) in letter.tooltip_text, "Wrong count " + letter.tooltip_text)

func seed_history():
    # Keep the existing save's 64-bit numbers intact. Insert one quiet event
    # before two blocking reports without parsing and reserializing the campaign.
    var raw := FileAccess.get_file_as_string(ACTIVE)
    var events := []
    for title in ["More work posted", "Report from Thuins Quarry", "New destination"]:
        events.append(JSON.stringify({"id":"0:header:" + str(events.size()), "tick":0, "title":title,
            "text":"Test report", "important":not events.is_empty(), "awaiting_acknowledgement":not events.is_empty()}))
    var start := raw.find('"keeper_events"')
    var end := raw.find("]", start)
    check(start >= 0 and end > start, "Missing fresh notice history")
    var file := FileAccess.open(ACTIVE, FileAccess.WRITE)
    file.store_string(raw.left(end) + "," + ",".join(events) + raw.substr(end))
    file.close()

func run():
    var folder := OS.get_environment("XDG_DATA_HOME")
    var again := OS.get_environment("HEADER_RELAUNCH") == "1"
    if not folder.begins_with("/tmp/") or not OS.get_user_data_dir().begins_with(folder + "/") or not OS.get_cmdline_user_args().is_empty() or FileAccess.file_exists(ACTIVE) != again:
        push_error("Use the disposable Linux launch in README.md.")
        quit(1)
        return
    if again:
        seed_history()
    if output != "":
        RenderingServer.render_loop_enabled = false
    var scene = load("res://scenes/Town.tscn").instantiate()
    root.add_child(scene)
    current_scene = scene
    await settle()
    button("Continue" if again else "New Game").pressed.emit()
    await wait_for("OK")
    var letter := current_scene.get_node("NoticeLetter") as Button
    var centre: Vector2 = Vector2(317, 81) * (current_scene.size.x / 3200.0)
    var rect := letter.get_global_rect()
    check(rect.has_point(centre) and rect.end.x < current_scene.size.x * 0.116, "Letter placement")
    var menu := button("Menu").get_global_rect()
    check(menu.position.x > current_scene.size.x * 0.884 and menu.end.x < current_scene.size.x * 0.96, "Menu over money or bolt")
    await mouse(centre)
    await key(KEY_N)
    check(button("OK") != null and not label("Keeper’s notices"), "Notice intercepted a decision")
    var events: Array = JSON.parse_string(FileAccess.get_file_as_string(ACTIVE)).state.keeper_events
    var welcome: String = events.filter(func(e): return e.id == "0:inn:inheritance")[0].title
    for title in (["Report from Thuins Quarry", "New destination"] if again else [welcome]):
        check(label(title), "Wrong popup " + title)
        var ok := button("OK")
        await mouse(ok.get_global_rect().get_center())
        for frame in 600:
            if not is_instance_valid(ok) or not ok.is_inside_tree():
                break
            OS.delay_msec(4)
            await process_frame
        await settle()
    check(not button("OK"), "Acknowledged popup remained")
    state(letter, again)
    capture("new" if again else "read")
    await mouse(centre)
    await wait_for("‹  Close notices")
    check(label(welcome), "Lost history")
    if again:
        check(label("More work posted") and label("New destination") and label("Report from Thuins Quarry"), "Missing notices")
    await mouse(centre)
    state(letter, false)
    check(not label("Keeper’s notices"), "Letter did not toggle closed")
    await key(KEY_N)
    check(label("Keeper’s notices"), "N did not open")
    await key(KEY_ESCAPE)
    letter.grab_focus()
    await key(KEY_ENTER)
    check(label("Keeper’s notices"), "Enter did not open")
    button("‹  Close notices").pressed.emit()
    await settle()
    await mouse(button("Menu").get_global_rect().get_center())
    check(button("Resume") != null and label("Day 1\nMorning"), "Menu or time changed")
    print("PASS header ", "interleaved" if again else "opening")
    button("Quit").pressed.emit()
    deadline = Time.get_ticks_msec() + 5000

func _process(_delta):
    if deadline and Time.get_ticks_msec() > deadline:
        check(false, "Quit timed out")
    return false

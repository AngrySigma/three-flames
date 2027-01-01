extends SceneTree

# Two ordinary launches against a private XDG_DATA_HOME. See README.md.
const ACTIVE := "user://town.json"
const COPIES := "user://snapshots/"
var output := OS.get_environment("MENU_SHOTS")
var exit_deadline := 0

func _initialize():
    run.call_deferred()

func check(ok: bool, message: String):
    if not ok:
        push_error(message)
        print(root.find_children("*", "Button", true, false).filter(func(b): return b.is_visible_in_tree()).map(func(b): return b.text))
        quit(1)

func button(prefix: String) -> Button:
    for b in root.find_children("*", "Button", true, false):
        if b.is_visible_in_tree() and b.text.begins_with(prefix):
            return b
    return null

func label(value: String) -> bool:
    for l in root.find_children("*", "Label", true, false):
        if l.is_visible_in_tree() and value in l.text:
            return true
    return false

func settle():
    for frame in 8:
        await process_frame

func click(prefix: String):
    var choice := button(prefix)
    if not choice or choice.disabled:
        check(false, "Unavailable " + prefix)
        return
    choice.pressed.emit()
    for frame in 900:
        await process_frame
        if prefix == "Menu" or not is_instance_valid(choice) or not choice.is_visible_in_tree():
            break
        OS.delay_msec(3)
    await settle()

func escape():
    var key := InputEventKey.new()
    key.keycode = KEY_ESCAPE
    key.pressed = true
    root.push_input(key)
    await settle()

func capture(name: String):
    if output != "":
        RenderingServer.force_draw()
        check(root.get_texture().get_image().save_jpg(output.path_join(name + ".jpg"), 0.9) == OK, "Capture failed")

func copies() -> PackedStringArray:
    return DirAccess.get_files_at(COPIES)

func start():
    check(not FileAccess.file_exists(ACTIVE) and button("Continue").disabled, "Unexpected autosave")
    capture("title")
    await click("Load Game")
    check(label("No saved copies"), "Empty saves")
    await escape()
    await click("New Game")
    check(button("OK") != null, "Lost opening notice")
    await escape()
    check(not button("Resume"), "Menu interrupted a notice")
    await click("OK")
    capture("town")
    await click("The Three Flames")
    await click("Menu")
    capture("menu")
    await click("Save Game")
    check(label("Saved a separate copy") and copies().size() == 1, "Missing manual save")
    var path := COPIES + copies()[0]
    var before := FileAccess.get_sha256(path)
    await click("Resume")
    await click("Pass watch")
    await escape()
    check(label("Day 1 · Afternoon"), "Esc or watch failed")
    await click("Load Game")
    capture("load")
    await click("Day 1 · Morning")
    capture("confirm")
    await click("Cancel")
    check(copies().size() == 1, "Cancel created a copy")
    await click("Day 1 · Morning")
    await click("Load Selected Game")
    check(label("Day 1\nMorning") and button("The Three Flames") != null, "Wrong restored town")
    check(copies().size() == 2, "Outgoing afternoon missing")
    await click("The Three Flames")
    await click("Pass watch")
    check(FileAccess.get_sha256(path) == before, "Manual save changed")
    await click("Menu")
    await click("New Game")
    await click("Start New Game")
    check(copies().size() == 3 and button("OK") != null, "New game lost town or notice")

func relaunch():
    check(label("Day 1 · Morning") and not button("Continue").disabled, "No autosave on relaunch")
    capture("continue")
    await click("Continue")
    check(button("OK") != null, "Relaunch lost pending notice")
    await click("OK")
    await escape()
    await click("Load Game")
    await click("Day 1 · Afternoon")
    await click("Load Selected Game")
    check(label("Day 1\nAfternoon") and not button("OK"), "Could not recover previous town")
    check(root.find_children("TownMusic", "AudioStreamPlayer", true, false).size() == 1, "Music duplicated")

func run():
    var folder := OS.get_environment("XDG_DATA_HOME")
    var again := OS.get_environment("MENU_RELAUNCH") == "1"
    if not folder.begins_with("/tmp/") or not OS.get_user_data_dir().begins_with(folder + "/") or not OS.get_cmdline_user_args().is_empty() or FileAccess.file_exists(ACTIVE) != again:
        push_error("Use the disposable Linux launch in README.md.")
        quit(1)
        return
    if output != "":
        RenderingServer.render_loop_enabled = false
    var scene = load("res://scenes/Town.tscn").instantiate()
    root.add_child(scene)
    current_scene = scene
    await settle()
    if again:
        await relaunch()
    else:
        await start()
    print("PASS desktop menu ", "relaunch" if again else "first launch")
    if again:
        await click("Menu")
        button("Quit").pressed.emit()
    else:
        root.close_requested.emit()
    exit_deadline = Time.get_ticks_msec() + 5000

func _process(_delta):
    if exit_deadline > 0 and Time.get_ticks_msec() > exit_deadline:
        check(false, "Desktop quit timed out")
    return false

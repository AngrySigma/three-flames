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
    var match_prefix: Button
    for b in root.find_children("*", "Button", true, false):
        if b.is_visible_in_tree() and b.text.begins_with(prefix):
            if b.text == prefix:
                return b
            if not match_prefix:
                match_prefix = b
    return match_prefix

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

func press(code: Key):
    var key := InputEventKey.new()
    key.keycode = code
    key.pressed = true
    root.push_input(key)
    key.pressed = false
    root.push_input(key)
    await settle()

func escape():
    await press(KEY_ESCAPE)

func capture(name: String):
    if output != "":
        RenderingServer.force_draw()
        check(root.get_texture().get_image().save_jpg(output.path_join(name + ".jpg"), 0.9) == OK, "Capture failed")

func copies() -> PackedStringArray:
    return DirAccess.get_files_at(COPIES)

func level(bus: String, percent: int):
    var index := AudioServer.get_bus_index(bus)
    check(AudioServer.is_bus_mute(index) == (percent == 0), "Wrong mute " + bus)
    check(is_equal_approx(AudioServer.get_bus_volume_linear(index), percent / 100.0), "Wrong volume " + bus)

func title_settings():
    var player := current_scene.get_node("TitleMusic") as AudioStreamPlayer
    check(player.playing and player.bus == &"Music" and player.stream.loop, "Title loop")
    check(player.stream.resource_path == "res://audio/embers_on_the_flagstone.ogg", "Wrong title recording")
    check(player.pitch_scale == 1.0 and is_equal_approx(player.volume_linear, 0.5), "Wrong title mix")
    var duration := player.stream.get_length()
    check(absf(duration - 121.684) < 0.05 and player.stream.loop_offset == 0.0, "Wrong title loop range")
    player.seek(duration - 0.2)
    var playback := player.get_stream_playback()
    # The audio mixer runs in real time even with fixed simulation frames.
    var deadline := Time.get_ticks_msec() + 2000
    while playback.get_loop_count() == 0 and Time.get_ticks_msec() < deadline:
        OS.delay_msec(10)
        await process_frame
    check(playback.get_loop_count() == 1 and player.get_playback_position() < 2.0, "Title loop did not wrap")
    level("Music", 100)
    level("Effects", 100)
    await click("Settings")
    var music := current_scene.find_child("MusicVolume", true, false) as HSlider
    var effects := current_scene.find_child("EffectsVolume", true, false) as HSlider
    for text in current_scene.find_children("*", "Label", true, false):
        if text.text in ["Music", "Sound effects", "100%"]:
            check(text.get_line_count() == 1, "Wrapped settings label " + text.text)
    check(music.has_focus(), "Missing keyboard focus")
    await press(KEY_LEFT)
    check(label("99%") and music.value == 99, "Keyboard adjustment")
    await press(KEY_TAB)
    check(effects.has_focus(), "Effects keyboard focus")
    effects.value = 0
    level("Effects", 0)
    level("Music", 99)
    music.value = 38
    check(label("0%") and label("38%"), "Wrong percentages")
    await settle()
    capture("title-settings")
    await escape()
    check(button("Settings").has_focus(), "Return to Settings")
    check(player.get_stream_playback() == playback and player.playing, "Restarted title loop")
    check(not FileAccess.file_exists(ACTIVE), "Settings created a town")

func town_settings():
    var before := FileAccess.get_sha256(ACTIVE)
    await click("Settings")
    var music := current_scene.find_child("MusicVolume", true, false) as HSlider
    var effects := current_scene.find_child("EffectsVolume", true, false) as HSlider
    check(music.value == 38 and effects.value == 0, "Settings lost after startup")
    music.value = 0
    effects.value = 64
    level("Music", 0)
    level("Effects", 64)
    await settle()
    capture("town-settings")
    await click("Back")
    check(FileAccess.get_sha256(ACTIVE) == before and not DirAccess.dir_exists_absolute(COPIES), "Settings touched saves")

func start():
    check(not FileAccess.file_exists(ACTIVE) and button("Continue").disabled, "Unexpected autosave")
    capture("title")
    await title_settings()
    var title := current_scene.get_node("TitleMusic") as AudioStreamPlayer
    var playback := title.get_stream_playback()
    await click("Load Game")
    check(label("No saved copies"), "Empty saves")
    check(title.playing and title.get_stream_playback() == playback, "Load Game restarted title music")
    await escape()
    await click("New Game")
    check(not current_scene.has_node("TitleMusic") and current_scene.get_node("TownMusic").playing, "Title handoff")
    level("Music", 38)
    level("Effects", 0)
    check(button("OK") != null, "Lost opening notice")
    await escape()
    check(not button("Resume"), "Menu interrupted a notice")
    await click("OK")
    capture("town")
    await click("The Three Flames")
    var tavern := current_scene.get_node("TavernMusic") as AudioStreamPlayer
    check(tavern.playing and tavern.stream.resource_path == "res://audio/lively_tavern.ogg", "Wrong tavern loop")
    await click("Menu")
    capture("menu")
    await town_settings()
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
    level("Music", 0)
    level("Effects", 64)
    capture("continue")
    await click("Continue")
    check(not current_scene.has_node("TitleMusic") and current_scene.get_node("TownMusic").playing, "Continue handoff")
    check(button("OK") != null, "Relaunch lost pending notice")
    await click("OK")
    await escape()
    await click("Load Game")
    await click("Day 1 · Afternoon")
    await click("Load Selected Game")
    check(label("Day 1\nAfternoon") and not button("OK"), "Could not recover previous town")
    level("Music", 0)
    level("Effects", 64)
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

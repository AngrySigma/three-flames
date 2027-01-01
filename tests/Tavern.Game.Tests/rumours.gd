extends SceneTree

# Use disposable campaign saves. Reload seed 18 to reread the saved words.
var town: Control
var transitions := 0
var quotes := {}
var failed := false

func _initialize():
    run.call_deferred()

func check(ok: bool, message: String):
    if not ok:
        failed = true
        push_error(message)
        quit(1)

func button(prefix: String) -> Button:
    for b in town.find_children("*", "Button", true, false):
        if b.is_visible_in_tree() and not b.disabled and (b.name == prefix or b.text.begins_with(prefix) or b.accessibility_name == prefix):
            return b
    return null

func labels() -> Array:
    return town.find_children("*", "Label", true, false).filter(
        func(l): return l.is_visible_in_tree()).map(func(l): return l.text)

func capture(suffix: String):
    var prefix := OS.get_environment("HEADER_PREFIX")
    if not prefix.is_empty():
        RenderingServer.force_draw()
        check(root.get_texture().get_image().save_jpg(prefix + "-" + suffix + ".jpg", 0.94) == OK, "Screenshot")

func settle():
    for frame in 6:
        await process_frame

func press(prefix: String):
    var b := button(prefix)
    if not b:
        check(false, "Missing " + prefix)
        return
    b.pressed.emit()
    for frame in 600:
        await process_frame
        if not is_instance_valid(b) or not b.is_visible_in_tree() or not b.text.begins_with(prefix):
            await settle()
            return
        OS.delay_msec(3)
    check(false, "Still waiting for " + prefix)

func escape():
    for down in [true, false]:
        var event := InputEventKey.new()
        event.keycode = KEY_ESCAPE
        event.pressed = down
        root.push_input(event)
    await settle()

func click_behind_result():
    var point := button("Gather rumours").get_global_rect().get_center()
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
    check(transitions == 1 and button("Close rumours") != null, "Result let a click reach the hall")

func check_words(id: String, date: String, repeat: bool):
    var copy := labels()
    check(date in copy, "Missing hearing date " + date)
    check(("Hearsay · Repeat" if repeat else "Hearsay · First hearing") in copy, "Repeat flag " + id)
    for key in quotes:
        check(copy.count(quotes[key]) == (1 if key == id else 0), "Expected only the saved words of " + id)
    for line in copy:
        check(not "rf-" in line and not "wiesen-" in line, "Exposed internal name")
    if id.begins_with("rf-"):
        check("Reifenstein" in copy and "On the map · Route to Reifenstein · Bread road" in copy, "Castle route")
        check("No expedition has reported reaching this entrance." in copy, "Hearsay treated as a visit")
    if id == "wiesen-dairymaid":
        check("On the map · Route to The Icehouse of the Blue Wren · Field lane" in copy, "Icehouse route")

func first_search(id: String):
    await press("Library")
    check(not button("Reifenstein"), "Castle before the first lead")
    await press("Rumours")
    check("No rumours heard yet." in labels(), "Missing empty history")
    await press("Back to Library")
    await press("Great hall")
    await press("Gather rumours")
    check(button("Close rumours") != null and not button("Next"), "Expected one hearing")
    check_words(id, "Day 1 · Afternoon", false)
    capture("first")
    await click_behind_result()
    await press("Close rumours")
    check(not quotes[id] in labels(), "Inline hall copy")
    await press("Library")
    await press("Reifenstein")
    check(button("Journals") != null and button("Prepare via Reifenstein") != null, "Castle missing before travel")
    await press("Rumours")
    check_words(id, "Day 1 · Afternoon", false)
    await escape()
    check(button("Prepare via Reifenstein") != null, "Escape did not return to Reifenstein")
    await press("Great hall")
    check(transitions == 1, "Reading spent an extra watch")

func more_searches():
    await press("Gather rumours")
    var copy := labels()
    check("No news this watch." in copy and "Day 1 · Evening" in copy, "Missing empty watch")
    capture("empty")
    check(not quotes["rf-porter-rumour"] in copy and not button("Next"), "Stale result")
    await escape()
    check(not button("Close rumours"), "Could not dismiss empty watch")
    await press("Gather rumours")
    check("Rumours · 1 of 3" in labels() and not button("‹  Previous"), "Wrong first page")
    check_words("rf-porter-rumour", "Day 1 · Night", true)
    capture("multiple")
    await press("Next")
    check_words("rf-baggage-rumour", "Day 1 · Night", false)
    await press("Next")
    check_words("wiesen-dairymaid", "Day 1 · Night", false)
    check(not button("Next") and button("Close rumours") != null, "Missing final page")
    await press("‹  Previous")
    check_words("rf-baggage-rumour", "Day 1 · Night", false)
    await press("Close rumours")
    await press("Gather rumours")
    check(not button("Close rumours") and button("Continue") != null, "Skipped dawn accounts")
    await press("Continue")
    check(not button("Close rumours"), "Result interrupted Lorenzo")
    await press("VisitorQuestion-scholar")
    await press("Decline")
    check_words("rf-baggage-rumour", "Day 2 · Morning", true)
    await press("Close rumours")
    check(transitions == 4, "Expected four searches")

func history():
    var before := transitions
    check(not button("Close rumours"), "Replayed a closed result")
    await press("Library")
    await press("Rumours")
    check("Rumours · 1 of 5" in labels(), "Lost a hearing or included the empty watch")
    check_words("rf-baggage-rumour", "Day 2 · Morning", true)
    await press("2. The Icehouse")
    check_words("wiesen-dairymaid", "Day 1 · Night", false)
    await press("Back to Library")
    await press("Reifenstein")
    await press("Rumours")
    check("Rumours · 1 of 4" in labels() and not button("2. The Icehouse"), "Castle filter")
    capture("filtered")
    check_words("rf-baggage-rumour", "Day 2 · Morning", true)
    await press("3. Reifenstein")
    check_words("rf-porter-rumour", "Day 1 · Night", true)
    await press("4. Reifenstein")
    check_words("rf-porter-rumour", "Day 1 · Afternoon", false)
    await press("All rumours")
    check_words("rf-baggage-rumour", "Day 2 · Morning", true)
    await press("Back to Library")
    await press("Thuins Quarry")
    await press("Rumours")
    check("No rumours heard about Thuins Quarry yet." in labels(), "Unrelated hearings on Thuins page")
    await press("Back to Library")
    await press("Great hall")
    await press("Notices")
    for line in labels():
        for quote in quotes.values():
            check(not quote in line, "Rumour duplicated in Notices")
    check(transitions == before, "Reading history spent a watch")

func run():
    town = load("res://scenes/Town.tscn").instantiate()
    town.child_entered_tree.connect(func(n):
        if n.name == "WatchTransition":
            transitions += 1)
    root.add_child(town)
    if not OS.get_environment("HEADER_PREFIX").is_empty():
        RenderingServer.render_loop_enabled = false
    await settle()
    var args := OS.get_cmdline_user_args()
    var reload := "--load" in args
    var path := args[args.find("--load" if reload else "--save") + 1]
    var state: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(path)).state
    for rumour in state.reifenstein.rumours + state.wiesen.rumours + state.authored_quarry.rumours:
        quotes[rumour.id] = rumour.text
    if not reload:
        await press("OK")
    await press("The Three Flames")
    if reload:
        await history()
    elif state.campaign_seed == 3:
        await press("Gather rumours")
        check_words("sterzing-market-gossip", "Day 1 · Afternoon", false)
        check("No route given." in labels(), "Market gossip granted an approach")
        await press("Close rumours")
        await press("Library")
        check(not button("Reifenstein") and not button("The Icehouse"), "Hidden site from market gossip")
    elif state.campaign_seed == 8:
        await first_search("rf-baggage-rumour")
    else:
        await first_search("rf-porter-rumour")
        await more_searches()
        await history()
    town.queue_free()
    for i in 15:
        OS.delay_msec(20)
        await process_frame
    if not failed:
        print("PASS rumours ", transitions, " watches")
        quit()

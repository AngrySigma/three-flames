extends SceneTree

# Use disposable normal campaign saves. See README.md.
const PRIMARY := "Trestle Adit"
const SECONDARY := "Reed Mouth"
const TARGET := "Kiln Bank"
var town: Control

func _initialize():
    run.call_deferred()

func check(ok: bool, message: String):
    if not ok:
        push_error(message)
        print(town.find_children("*", "Button", true, false).filter(func(b): return b.is_visible_in_tree()).map(func(b): return b.text))
        quit(1)

func button(prefix: String) -> Button:
    for b in town.find_children("*", "Button", true, false):
        if b.is_visible_in_tree() and not b.disabled and (b.text.begins_with(prefix) or b.tooltip_text.begins_with(prefix)):
            return b
    return null

func label(text: String) -> bool:
    for l in town.find_children("*", "Label", true, false):
        if l.is_visible_in_tree() and text in l.text:
            return true
    return false

func click(prefix: String):
    var b := button(prefix)
    if not b:
        check(false, "Missing " + prefix)
        return
    b.pressed.emit()
    for frame in 900:
        if frame > 5:
            OS.delay_msec(2)
        await process_frame
        if not is_instance_valid(b) or not b.is_visible_in_tree() or (prefix == "Confirm departure" and button("Proceed with departure")):
            for i in 4:
                await process_frame
            return
    check(false, "Still waiting for " + prefix)

func clear_notices():
    for i in 8:
        if button("Which one do you believe?"):
            await click("Which one do you believe?")
            await click("Decline")
        elif button("You want to survey them yourself?"):
            await click("You want to survey them yourself?")
            await click("Decline")
        elif button("Continue"):
            await click("Continue")
        elif button("“Use of the hall"):
            for reply in ["“Use of the hall", "The hall’s yours", "They pay for their ale", "End conversation"]:
                await click(reply)
        elif button("Close rumours"):
            await click("Close rumours")
        elif button("OK"):
            await click("OK")
        else:
            return

func unknown():
    for region in ["Split Workings", "Bellwater", "Hanging Pasture", "Kiln Bank", "Blue Larder", "White Shore", "Engine Cradle"]:
        check(not label(region) and not button(region), "Unreported region " + region)
    check(not label("Known targets") and not label("Reported routes"), "Unreported paths")

func discover():
    await click("Library")
    check(not button(PRIMARY) and not button(SECONDARY), "Both entrances must start unknown")
    for watch in range(1, 25):
        await click("Great hall")
        await click("Gather rumours")
        await clear_notices()
        await click("Library")
        if button(PRIMARY) and button(SECONDARY):
            print("Both entrances after ", watch, " rumour watches")
            break
    await click("Regional map")
    check(button(PRIMARY) != null and button(SECONDARY) != null, "Map is missing a discovered entrance")
    await click(SECONDARY)
    check(label("No one has reported"), "Rumour treated as arrival")
    unknown()
    await click(PRIMARY)
    unknown()
    await click("Prepare via " + PRIMARY)
    await click("Orders")
    check(label(PRIMARY) and label("Beneath Sterzing"), "Wrong draft entrance")
    unknown()
    await click(SECONDARY)
    check(label(SECONDARY), "Wrong second entrance")
    unknown()

func pack():
    check(button("+  ") != null, "No mobile adventurer")
    for member in 2:
        if button("+  "):
            await click("+  ")
    await click("Supplies")
    await click("Pack one more Lantern")
    await click("Pack one more Flask of lamp oil")
    check(label("Light from supplies · 2 watches"), "Wrong lantern reserve")
    for i in 7:
        await click("Pack one more Torch")
    check(label("Light from supplies · 9 watches"), "Wrong combined light reserve")
    for i in 8:
        await click("Pack one more Rations")

func depart(entrance: String):
    await click("Great hall")
    await click("Gather rumours")
    await clear_notices()
    await click("Library")
    await click(entrance)
    unknown()
    await click("Hire retainers")
    await click("Characters")
    town.find_children("*", "OptionButton", true, false)[0].item_selected.emit(1)
    for i in 4:
        await process_frame
    await click("Confirm search")
    for applicant in 2:
        await click("Improved")
    await click("Finish recruitment")
    await clear_notices()
    await click("Library")
    await click(entrance)
    await click("Prepare via " + entrance)
    await pack()
    await click("Orders")
    check(label(entrance), "Draft lost the selected entrance")
    unknown()
    await click("Review departure")
    check(label(entrance), "Departure uses the wrong entrance")
    await click("Confirm departure")
    if button("Proceed with departure"):
        await click("Proceed with departure")
    check(label("No account has reached"), "No pending departure")
    unknown()

func revisit(entrance: String):
    await click("Library")
    await click(entrance)
    unknown()
    var exploration_watches := 0
    for watch in range(1, 25):
        await click("Great hall")
        await click("Pass watch")
        await clear_notices()
        await click("Library")
        await click(entrance)
        if label("Expedition accounts"):
            exploration_watches = watch
            print("Account after ", watch, " watches")
            break
        unknown()
    check(label("Reported regions") and label("Reported routes"), "Missing delivered routes")
    await click(entrance + " · Day")
    check(label("Arrived") and label("New knowledge") and label("Engine Cradle"), "Missing deep exploration report")
    await click("View routes in Library")
    await click("Prepare via " + entrance)
    await pack()
    await click("Orders")
    check(label("Known targets from this entrance"), "Missing known targets")
    var start := "Bellwater" if entrance == SECONDARY else "Split Workings"
    check(label("First region · " + start), "Wrong first region")
    check(button("Engine Cradle") != null, "Deep exploration missing from reported targets")
    check(button(TARGET) != null, "No onward route to " + TARGET)
    await click(TARGET)
    check(label("Target · " + TARGET), "Missing manifest target")
    print("Selected ", TARGET, " via ", entrance)
    await click("Review departure")
    check(label("Target · " + TARGET), "Lost review target")
    await click("Back to preparation")
    await click("Orders")
    await click("Explore")
    check(not label("Target · "), "Clearing target failed")
    await click(TARGET)
    await click("Review departure")
    await click("Confirm departure")
    if button("Proceed with departure"):
        await click("Proceed with departure")
    check(label("Target · " + TARGET) and label("No account has reached"), "Lost target at dispatch")
    # Reed Mouth's second departure crosses dawn and opens the daily account.
    await clear_notices()
    for watch in range(1, 25):
        await click("Great hall")
        await click("Pass watch")
        await clear_notices()
        await click("Library")
        await click("All journals")
        await click(entrance + " · Day")
        if label("Arrived"):
            check(watch < exploration_watches, "Directed visit took as long as exploration")
            print("Revisit after ", watch, " watches")
            break
    check(label("followed the reported route to " + TARGET), "Missing directed arrival")

func other_entrance(known: String, other: String):
    await click("Library")
    for watch in 24:
        if button(other):
            break
        await click("Great hall")
        await click("Gather rumours")
        await clear_notices()
        await click("Library")
    await click(other)
    check(label("No one has reported") and label("Reported routes"), "Shared reports misidentified a connection")
    await click("Prepare via " + other)
    await click("+  ")
    await click("Orders")
    check(not label("Known targets"), "Untraversed entrance offered underground targets")
    await click(known)
    check(label("Known targets"), "First entrance lost its targets")
    await click(TARGET)
    check(label("Target · " + TARGET), "Missing known target")
    await click(other)
    check(not label("Target · ") and not button(TARGET), "Target leaked across entrances")

func run():
    town = load("res://scenes/Town.tscn").instantiate()
    root.add_child(town)
    for i in 8:
        await process_frame
    var args := OS.get_cmdline_user_args()
    await clear_notices()
    await click("The Three Flames")
    if "--crossing" in args:
        await other_entrance(PRIMARY, SECONDARY)
    elif "--expedition" in args:
        await depart(SECONDARY if "--reed" in args else PRIMARY)
    elif "--load" in args:
        await revisit(SECONDARY if "--reed" in args else PRIMARY)
    else:
        await discover()
    town.queue_free()
    for i in 15:
        OS.delay_msec(20)
        await process_frame
    print("PASS Beneath Sterzing")
    quit()

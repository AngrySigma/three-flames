extends SceneTree

# Disposable campaign checkpoints only. See README.md.
const MAID := "Juliana Schlosser"
const BREWER := "Mogens Pedersen"
const KEEPER := "Elsbeth Leitner"
const BONUS := "+1 to all d20 saving throws"

var town: Control
var transitions := 0
var output := ""

func _initialize():
    run.call_deferred()

func check(ok: bool, message: String):
    if not ok:
        push_error(message)
        print(town.find_children("*", "Button", true, false).filter(func(b): return b.is_visible_in_tree()).map(func(b): return b.text))
        quit(1)

func button(prefix: String, disabled := false) -> Button:
    for b in town.find_children("*", "Button", true, false):
        if b.is_visible_in_tree() and b.disabled == disabled and b.text.begins_with(prefix):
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
    for frame in 1200:
        await process_frame
        if not is_instance_valid(b) or not b.is_visible_in_tree():
            for i in 5:
                await process_frame
            return
    check(false, "Still waiting for " + prefix)

func capture(name: String):
    if output != "":
        RenderingServer.force_draw()
        var img := root.get_texture().get_image()
        check(img.save_jpg(output + "-" + name + ".jpg", 0.94) == OK, "Could not capture " + name)
        print(name, " ", img.get_size())

func finish(speakers: Array, effect: String, image := "", next := false):
    var close := "Next conversation" if next else "End conversation"
    for line in 12:
        for name in speakers.duplicate():
            if label(name):
                speakers.erase(name)
        check(not button("Rooms"), "Town controls during conversation")
        if button(close):
            check(speakers.is_empty(), "Missing speakers " + str(speakers))
            check(effect.is_empty() or label(effect), "Missing effect " + effect)
            if image != "":
                capture(image)
            await click(close)
            return
        await click("Continue")
    check(false, "Conversation did not finish")

func dawn(report := false):
    check(label("Tavern accounts"), "Dawn accounts lost")
    await click("Continue")
    if report:
        check(button("OK") != null and label("Report from"), "Missing return report")
    for i in 8:
        if button("OK"):
            await click("OK")
        else:
            return

func device_save(target: String, modifier: String):
    for grid in town.find_children("*", "GridContainer", true, false):
        for cell in grid.get_children():
            if cell is Label and cell.text == "Device" and cell.is_visible_in_tree():
                var index: int = cell.get_index()
                check(grid.get_child(index + 1).text == target, "Wrong Device target")
                var parts: Array = grid.get_child(index + 2).get_children()
                check("".join(parts.map(func(l): return l.text)) == modifier, "Wrong Device modifier")
                return
    check(false, "Missing Device save")

func relationship():
    await click("Rooms")
    await click(MAID)
    check(label("Relationship · 0/5") and label(BONUS), "Missing progression")
    device_save("14", "(+0)")
    capture("sheet")
    for i in 2:
        await click("Talk · free")
        check(label("Day 5 · Morning"), "Time changed during free talk")
        check(label("Conversation" if i == 0 else "Small talk"), "Expected morning then ordinary line")
        if i == 0:
            capture("morning")
        await finish([MAID, KEEPER], "")
        check(transitions == 0 and label("Relationship · 0/5"), "Free talk granted a level or cost time")
    for level in range(1, 6):
        check(label("Next " + str(level)), "Missing next level")
        await click("Spend 1 watch")
        check(label("A watch together"), "Missing plot exchange")
        await finish([MAID, KEEPER], "Relationship level " + str(level), "reward" if level == 5 else "")
        if button("OK"):
            await click("OK")
        if level == 4:
            await dawn()
        check(transitions == level and label("Relationship · %d/5" % level), "Watch or level out of step")
    check(button("At maximum", true) != null and label("Active · " + BONUS), "Cap not active")
    device_save("13", "(+1)")
    capture("cap")
    await click("Talk · free")
    await finish([MAID, KEEPER], "")
    check(transitions == 5, "Charged at cap")

func returning_pair():
    await click("Rooms")
    await click(MAID)
    check(button("Talk · free", true) != null and button("Spend 1 watch", true) != null, "Away resident available")
    await click("Great hall")
    await click("Run the inn")
    check(label("Friendship"), "Missing pair on inn work")
    await finish([BREWER, MAID], "+1 retreat weight", "pair")
    await dawn(true)
    check(transitions == 1, "Extra command on return")

func combined_return():
    await click("Rooms")
    await click(BREWER)
    await click("Spend 1 watch")
    await finish([BREWER, KEEPER], "Relationship level 1", "first", true)
    await finish([MAID, "Katryne Blome"], "+1 hold weight", "rivalry")
    await dawn(true)
    check(transitions == 1, "Extra command on simultaneous return")

func history(pair: bool, combined: bool):
    var before := transitions
    await click("Journal")
    var count := 2 if combined else (1 if pair else 8)
    await click("Conversations · " + str(count))
    if combined:
        check(label("Katryne Blome") and label(MAID) and label("+1 hold weight"), "Lost rivalry")
        check(button(BREWER) or button(KEEPER), "Missing first conversation")
    elif pair:
        check(label(MAID) and label(BREWER) and label("+1 retreat weight"), "Lost pair history")
    else:
        check(label(MAID) and label(KEEPER), "Missing names")
        for b in town.find_children("*", "Button", true, false):
            if b.is_visible_in_tree() and "A watch together" in b.text:
                await click(b.text)
                break
        check(label(BONUS), "Lost final effect")
    capture("combined-history" if combined else ("pair-history" if pair else "history"))
    await click("‹  Back to journal")
    check(transitions == before, "Rereading advanced time")

func run():
    var args := OS.get_cmdline_user_args()
    if "--output" in args:
        output = args[args.find("--output") + 1]
        RenderingServer.render_loop_enabled = false
    town = load("res://scenes/Town.tscn").instantiate()
    town.child_entered_tree.connect(func(n):
        if n.name == "WatchTransition":
            transitions += 1)
    root.add_child(town)
    for i in 10:
        await process_frame
    await click("The Three Flames")
    var pair := "--pair" in args
    var combined := "--combined" in args
    if "--reread" in args:
        check(transitions == 0 and not button("Continue"), "Unexpected replay on load")
    elif combined:
        await combined_return()
    elif pair:
        await returning_pair()
    else:
        await relationship()
    await history(pair, combined)
    town.queue_free()
    for i in 15:
        OS.delay_msec(20)
        await process_frame
    print("PASS conversations · watches ", transitions)
    quit()

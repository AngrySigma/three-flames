extends SceneTree

# Disposable campaign checkpoints only. See README.md.
const MAID := "Juliana Schlosser"
const BREWER := "Mogens Pedersen"
const KEEPER := "Elsbeth Leitner"
const BONUS := "+1 to all d20 saving throws"

var town: Control
var transitions := 0
var output := ""
var save: String
var book := {}
var answer := 0
const DANCE := "juliana-one-dance"
const LEVELS := ["juliana-unclaimed", "juliana-linen", "juliana-the-tally", "juliana-who-counts", "juliana-two-buttons"]
const NAMES := {"specialist": MAID, "cleric": BREWER, "keeper": KEEPER, "fighter": "Katryne Blome"}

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

func assert_line(line: Dictionary, paper := false):
    for l in town.find_children("*", "Label", true, false):
        if not l.is_visible_in_tree() or l.text != line.text:
            continue
        if line.speaker == "narrator":
            var face: Font = l.get_theme_font("font")
            check(face is FontVariation and face.variation_transform.y.x > 0.1, "Narration not italic")
            check(not label("Narrator"), "Narrator given a speaker label")
            if not paper:
                check(not label("    ·    Day "), "Speaker on narration")
        else:
            check(label(NAMES[line.speaker]), "Missing " + line.speaker)
        return
    check(false, "Expected line " + line.text)

func opening(scene: Dictionary):
    var before := FileAccess.get_file_as_bytes(save)
    for i in scene.lines.size():
        assert_line(scene.lines[i])
        check(button("Cancel") != null, "Cannot cancel opening")
        if i < scene.lines.size() - 1:
            await click("Continue")
    check(before == FileAccess.get_file_as_bytes(save), "Charged during opening")
    check(label("Reply as Elsbeth · " + ("1 watch" if scene.type == "plot" else "free")), "Missing cost")
    for choice in scene.choices:
        var b := button(choice.text)
        check(b != null and b.text == choice.text, "Missing full reply")
        check(root.get_visible_rect().encloses(b.get_global_rect()), "Answer outside viewport")

func finish(id: String, effect: String, image := "", next := false):
    var scene: Dictionary = book[id]
    var expected: Array = scene.lines
    if scene.has("choices"):
        await opening(scene)
        if id in [DANCE, "mogens-the-price", LEVELS[0]]:
            capture(id + "-choices")
        var chosen: Dictionary = scene.choices[answer]
        await click(chosen.text)
        expected = [{"speaker":"keeper", "text":chosen.text}] + chosen.lines
    for i in expected.size():
        check(not button("Rooms") and not button("Cancel"), "Extra controls after commit")
        assert_line(expected[i])
        if i < expected.size() - 1:
            if id == DANCE and i == 2:
                capture("dance-narration")
            await click("Continue")
    check(effect.is_empty() or label(effect), "Missing effect " + effect)
    if image != "":
        capture(image)
    await click("Next conversation" if next else "End conversation")

func transcript(id: String):
    var scene: Dictionary = book[id]
    for line in scene.lines:
        assert_line(line, true)
    if scene.has("choices"):
        for i in scene.choices.size():
            check(label(scene.choices[i].text) == (i == answer), "Wrong reply in history")
        for line in scene.choices[answer].lines:
            assert_line(line, true)

func cancel_preview(action: String, id: String):
    var before := FileAccess.get_file_as_bytes(save)
    await click(action)
    await opening(book[id])
    var stale := button(book[id].choices[0].text)
    if answer == 0:
        button("Cancel").pressed.emit()
    else:
        for pressed in [true, false]:
            var event := InputEventKey.new()
            event.keycode = KEY_ESCAPE
            event.pressed = pressed
            root.push_input(event)
    # A queued signal from a removed answer must have no effect.
    if is_instance_valid(stale):
        stale.pressed.emit()
    for i in 6:
        await process_frame
    check(before == FileAccess.get_file_as_bytes(save) and button("Rooms"), "Cancel changed campaign")

func dance():
    for i in 2:
        await click("Pass watch")
        if button("OK"):
            await click("OK")
    await click("Rooms")
    await click(MAID)
    await cancel_preview("Talk · free", DANCE)
    await click("Talk · free")
    await finish(DANCE, "", "dance-ending")
    check(transitions == 2 and label("Relationship · 0/5"), "Dancing charged time or a level")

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
    # Older roster fixtures retain Juliana's original Intelligence of 12.
    var profile: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(save)).state.applicant_profiles.specialist
    var intelligence := int(profile.abilities.intelligence)
    check(intelligence in [12, 14], "Unexpected Juliana profile")
    var intellect := 1 if intelligence == 14 else 0
    device_save(str(14 - intellect), "(+%d)" % intellect)
    capture("sheet")
    for i in 2:
        await click("Talk · free")
        check(label("Day 5 · Morning"), "Time changed during free talk")
        check(label("Conversation" if i == 0 else "Small talk"), "Expected morning then ordinary line")
        if i == 0:
            capture("morning")
        await finish("juliana-breakfast" if i == 0 else "juliana-sixth-cup", "")
        check(transitions == 0 and label("Relationship · 0/5"), "Free talk granted a level or cost time")
    if book[LEVELS[0]].has("choices"):
        await cancel_preview("Spend 1 watch", LEVELS[0])
    for level in range(1, 6):
        check(label("Next " + str(level)), "Missing next level")
        await click("Spend 1 watch")
        check(label("A watch together"), "Missing plot exchange")
        await finish(LEVELS[level - 1], "Relationship level " + str(level), "reward" if level == 5 else "")
        if button("OK"):
            await click("OK")
        if level == 4:
            await dawn()
        check(transitions == level and label("Relationship · %d/5" % level), "Watch or level out of step")
    check(button("At maximum", true) != null and label("Active · " + BONUS), "Cap not active")
    device_save(str(13 - intellect), "(+%d)" % (intellect + 1))
    capture("cap")
    await click("Talk · free")
    await finish("juliana-washing", "")
    check(transitions == 5, "Charged at cap")

func returning_pair():
    await click("Rooms")
    await click(MAID)
    check(button("Talk · free", true) != null and button("Spend 1 watch", true) != null, "Away resident available")
    await click("Great hall")
    await click("Run the inn")
    check(label("Friendship"), "Missing pair on inn work")
    await finish("pair-a-share", "+1 retreat weight", "pair")
    await dawn(true)
    check(transitions == 1, "Extra command on return")

func combined_return():
    await click("Rooms")
    await click(BREWER)
    await click("Spend 1 watch")
    await finish("mogens-the-price", "Relationship level 1", "first", true)
    await finish("pair-front", "+1 hold weight", "rivalry")
    await dawn(true)
    check(transitions == 1, "Extra command on simultaneous return")

func history(pair: bool, combined: bool, dancing: bool):
    var before := transitions
    await click("Library")
    await click("All journals")
    var count := 2 if combined else (1 if pair or dancing else 8)
    await click("Conversations · " + str(count))
    if dancing:
        transcript(DANCE)
    elif combined:
        transcript("pair-front")
        check(label("Katryne Blome") and label(MAID) and label("+1 hold weight"), "Lost rivalry")
        check(button(BREWER) or button(KEEPER), "Missing first conversation")
    elif pair:
        transcript("pair-a-share")
        check(label(MAID) and label(BREWER) and label("+1 retreat weight"), "Lost pair history")
    else:
        check(label(MAID) and label(KEEPER), "Missing names")
        for b in town.find_children("*", "Button", true, false):
            if b.is_visible_in_tree() and "A watch together" in b.text:
                await click(b.text)
                break
        transcript(LEVELS[4])
        check(label(BONUS), "Lost final effect")
    capture("combined-history" if combined else ("pair-history" if pair else "history"))
    if combined:
        await click(BREWER if button(BREWER) else KEEPER)
        transcript("mogens-the-price")
        capture("bench-history")
    await click("‹  Back to journal")
    check(transitions == before, "Rereading advanced time")

func run():
    var args := OS.get_cmdline_user_args()
    save = args[args.find("--load") + 1]
    var dialogues: Array = JSON.parse_string(FileAccess.get_file_as_string(save)).state.conversations.book.dialogues
    for scene in dialogues:
        book[scene.id] = scene
    answer = 1 if "--alternate" in args else 0
    var dancing := "--dance" in args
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
    elif dancing:
        await dance()
    elif combined:
        await combined_return()
    elif pair:
        await returning_pair()
    else:
        await relationship()
    await history(pair, combined, dancing)
    town.queue_free()
    # Allow the scene to detach and the Dummy mixer to release the Library
    # crossfade before Mono finalizes the players on short reread runs.
    await process_frame
    for i in 30:
        OS.delay_msec(20)
        await process_frame
    print("PASS conversations · watches ", transitions)
    quit()

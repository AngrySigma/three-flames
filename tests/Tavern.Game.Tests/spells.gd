extends SceneTree

# Use the temporary SpellFixtures saves described in README.md.
var town: Control
var failed := false

func _initialize():
    run.call_deferred()

func click(prefix: String, tooltip := false):
    for frame in 240:
        for button in town.find_children("*", "Button", true, false):
            var caption: String = button.tooltip_text if tooltip else button.text
            if button.is_visible_in_tree() and not button.disabled and caption.begins_with(prefix):
                button.pressed.emit()
                for i in 4:
                    await process_frame
                return
        await process_frame
    push_error("Missing button " + prefix)
    failed = true

func check(text: String, expected := true):
    for label in town.find_children("*", "Label", true, false):
        if label.is_visible_in_tree() and text in label.text:
            if not expected:
                push_error("Unexpected label " + label.text)
                failed = true
            return
    if expected:
        push_error("Missing label " + text)
        failed = true

func check_pack():
    await click("‹  Close")
    await click("Prepare expedition")
    await click("+  Lucia Zetl")
    await click("Supplies")
    check("Casting · Lucia Zetl")
    check("1 prepared · Ready")
    for count in range(1, 6):
        await click("Pack one more Long pole", true)
        check("1 prepared · Ready", count <= 2)
        check("Too heavily loaded to cast.", count in [3, 4])
        check("Casting preview unavailable", count == 5)
        check("Detect Magic", count != 5)
    for count in 3:
        await click("Pack one less Long pole", true)
    await click("Review departure")
    check("1 prepared · Ready")
    check("Too heavily loaded", false)

func run():
    root.content_scale_aspect = Window.CONTENT_SCALE_ASPECT_KEEP
    town = load("res://scenes/Town.tscn").instantiate()
    root.add_child(town)
    var args := OS.get_cmdline_user_args()
    var stage := "cleric" if "--layout-fixture" in args else args[-1].get_file().get_basename()
    await click("The Three Flames")
    await click("Rooms")
    if stage == "cleric":
        await click("Mogens Pedersen")
        check("Passive gift · Protection")
        check("Bless · 0 points left")
        check("Miracles")
        check("Cure Light Wounds")
        check("Needs a higher level.")
        check("Ready", false)
    else:
        await click("Lucia Zetl")
        check("Spellbook · 2 known")
        check("Detect Magic · Tier 1")
        check("Enlarge · Tier 1")
        check("Exploration")
        check("Visible subjects")
        check("Awaiting a report.", stage == "away")
        check("Not prepared", stage != "away")
        check("1 prepared · Ready", stage == "study")
        if stage == "away":
            check("prepared", false)
            check("Ready", false)
            check("points left", false)
        if stage == "study":
            await check_pack()
    town.queue_free()
    await create_timer(0.35).timeout
    if not failed:
        print("PASS spells ", stage)
    quit(1 if failed else 0)

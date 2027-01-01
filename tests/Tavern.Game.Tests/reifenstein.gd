extends SceneTree

# Use disposable normal campaign saves. See README.md.
var town: Control
var output := ""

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

func capture(name: String):
    if output != "":
        RenderingServer.force_draw()
        var img := root.get_texture().get_image()
        check(img.save_jpg(output + "-" + name + ".jpg", 0.94) == OK, "Could not capture " + name)
        print(name, " ", img.get_size())

func hidden():
    check(not button("Authorize final") and not label("final release"), "Premature release")
    check(not label("Reported opportunity") and not label("rf-"), "Private knowledge")

func ordinary():
    await click("Thuins Quarry")
    check(button("Bring everyone back") != null and not button("Morning"), "Ordinary orders")
    await click("Bring everyone back")
    check(not label("Entry order") and not label("Camp outside") and label("Expected back"), "Castle forecast leaked")
    await click("Explore")
    await click("Reifenstein")
    check(label("Entry order · On arrival") and not label("Final release authorized"), "Carried castle orders over")

func check_light():
    check(label("Lanterns are reusable") and not label("Can buy") and not label("Kreuzer each"), "Fuel terms")
    await click("Toggle Light supplies")
    check(not button("Pack one more Lantern") and not button("Pack one more Flask of lamp oil"), "Separate light sections")
    await click("Toggle Light supplies")
    await click("Pack one more Lantern")
    check(label("Empty lantern") and label("Light from supplies · 0 turns"), "Lantern came filled")
    check(button("Review departure") != null, "Dark departure blocked")
    capture("empty-lantern")
    await click("Pack one more Torch")
    check(label("Light from supplies · 6 turns"), "Torch fallback")
    await click("Pack one less Torch")
    await click("Pack one less Lantern")
    await click("Pack one more Flask of lamp oil")
    check(label("Oil alone") and label("Light from supplies · 0 turns"), "Oil gave free light")
    check(not label("Buy 1 ×"), "Purchasing in preparation")
    await click("Pack one more Lantern")
    await click("Pack one more Flask of lamp oil")
    check(label("Light from supplies · 48 turns") and not button("Pack one more Flask of lamp oil"), "Refill quantity")
    capture("oil")
    await click("Pack one less Flask of lamp oil")
    check(label("Light from supplies · 24 turns"), "Flask removal")

func prepare():
    await click("Library")
    await click("Reifenstein")
    check(label("2 watches each way"), "Missing approach")
    await click("Prepare via Reifenstein")
    for member in 2:
        if button("+  "):
            await click("+  ")
    await click("Supplies")
    if "--warning" in OS.get_cmdline_user_args():
        await click("Pack one more Lantern")
        await click("Pack one more Flask of lamp oil")
    else:
        await check_light()
    for i in 8:
        await click("Pack one more Rations")
    await click("Orders")

func dispatch(destination := "Reifenstein"):
    await click("Review departure")
    await click("Confirm departure")
    if button("Proceed with departure"):
        await click("Proceed with departure")
    await clear_notices()
    # Crossing dawn can leave us in the hall after closing the daily account.
    if not label("No account has reached"):
        await click("Library")
        await click("All journals")
        await click(destination + " · Day")

func only_thuins():
    check(button("Thuins Quarry") != null, "Missing opening quarry")
    for site in ["Reifenstein", "Old Quarry (Split Block)", "The Icehouse of the Blue Wren", "Trestle Adit", "Reed Mouth"]:
        check(not label(site), "Premature destination name " + site)
        for choice in town.find_children("*", "Button", true, false):
            check(not choice.is_visible_in_tree() or not site in choice.text, "Premature destination " + site)

func buy(item: String, quantity: int):
    await click("Back to Sterzing")
    await click("Market")
    await click("Visit ·")
    await click("Browse provisions")
    await click(item + " ·")
    for extra in quantity - 1:
        await click("Buy one more")
    if item == "Flask of lamp oil":
        check(label("Total · 50 Kreuzer"), "Missing price at Market")
        capture("market-oil")
    await click("Buy and finish visit")
    await clear_notices()
    await click("The Three Flames")

func save_path() -> String:
    var args := OS.get_cmdline_user_args()
    return args[args.find("--save" if "--save" in args else "--load") + 1]

func state() -> Dictionary:
    return JSON.parse_string(FileAccess.get_file_as_string(save_path())).state

func first_visit():
    check(not button("Journal"), "Journal still in the Great hall")
    await click("Library")
    only_thuins()
    await click("Thuins Quarry")
    await click("Journals")
    check(label("No expeditions have departed for Thuins Quarry"), "Missing empty journal")
    await click("Back to Library")
    check(button("Journals") != null, "Lost quarry")
    await click("Regional map")
    only_thuins()
    await click("Back to Library")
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
    await click("Prepare expedition")
    await click("Orders")
    only_thuins()
    check(label("Thuins Quarry") and not button("Enter on arrival"), "Wrong opening orders")
    await click("Supplies")
    check(label("Tavern stores are empty") and not button("Pack one more"), "Unowned supplies")
    capture("empty-stores")
    await click("Cancel preparation")
    check(state().tick == 1, "Opening draft cost a watch")
    await buy("Flask of lamp oil", 2)
    await click("Great hall")
    await click("Gather rumours")
    await clear_notices()
    await click("Library")
    await click("Reifenstein")
    await click("Rumours")
    check(label("Rumours") and (label("four fathers") or label("new porter")), "Missing castle rumour")
    await buy("Lantern", 2)
    await buy("Torch", 1)
    await buy("Rations", 8)
    await click("Great hall")
    await click("Pass watch")
    await clear_notices()
    var stored := state()
    var before := FileAccess.get_sha256(save_path())
    await click("Prepare expedition")
    await click("+  ")
    await click("Supplies")
    await click("Pack one more Lantern")
    await click("Pack one more Flask of lamp oil")
    await click("Cancel preparation")
    check(FileAccess.get_sha256(save_path()) == before, "Cancelling changed the campaign")
    await click("Library")
    await click("Reifenstein")
    hidden()
    await click("Open regional map")
    capture("road")
    await click("Reifenstein")
    await prepare()
    hidden()
    check(label("Entry order · On arrival") and label("Depart · Day 3 · Morning"), "Default entry or departure")
    check(label("Arrive · Day 3 · Evening") and label("Home · Day 4 · Afternoon"), "Immediate forecast")
    capture("arrival")
    await click("Evening")
    check(label("Camp outside · 0 watches · 0 rations"), "Arrival watch should not require camp")
    await click("Night")
    check(label("Camp outside · 1 watch · 0 rations"), "Evening wait")
    await click("Afternoon")
    check(label("Camp outside · 3 watches · 1 ration each"), "Afternoon camp")
    await click("Enter on arrival")
    check(label("Entry order · On arrival"), "Could not cancel wait")
    await click("Morning")
    await ordinary()
    await click("Get the Gold")
    await click("Morning")
    check(label("Goal · Get the Gold"), "Watch replaced goal")
    await click("Bring everyone back")
    check(label("Approach · Return Safely") and label("Entry order · Morning"), "Return safely lost the watch")
    await click("Use default orders")
    await click("Cautious")
    check(label("Entry order · Morning") and label("Caution · Cautious"), "Goal replaced watch")
    check(label("Camp outside · 2 watches · 1 ration each"), "Wrong camp")
    check(label("Enter · Day 4 · Morning") and label("Home · Day 4 · Night"), "Timed forecast")
    hidden()
    capture("camp")
    await dispatch()
    var sent := state()
    check(sent.tick == stored.tick + 1 and sent.market.receipts == stored.market.receipts and
        sent.town_costs_kreuzer == stored.town_costs_kreuzer and not label("Bought "), "Extra time or payment")
    check(label("No account has reached") and label("Entry order · Morning"), "Dispatch receipt")
    hidden()
    capture("booked")

func revisit():
    await click("Library")
    await click("All journals")
    await click("Reifenstein · Day")
    check(label("Entry order · Morning") and label("Home · Day 4 · Night"), "Reloaded orders")
    hidden()
    for watch in 12:
        await click("Great hall")
        await click("Pass watch")
        await clear_notices()
        await click("Library")
        await click("All journals")
        await click("Reifenstein · Day")
        if label("Arrived"):
            print("Account after ", watch + 1, " watches")
            break
        hidden()
    check(label("New knowledge"), "No delivered account")
    check(label("entered Reifenstein on the morning watch"), "Missing witnessed entry")
    check(label("waited outside Reifenstein"), "Missing witnessed wait")
    capture("account")
    if output != "":
        for line in town.find_children("*", "Label", true, false):
            if line.is_visible_in_tree() and "entered Reifenstein on the morning watch" in line.text:
                var panel = line.get_parent()
                while not panel is ScrollContainer:
                    panel = panel.get_parent()
                panel.ensure_control_visible(line)
                for frame in 3:
                    await process_frame
                capture("witness")
                break
    await click("View routes in Library")
    capture("library")
    if "--warned" in OS.get_cmdline_user_args():
        check(label("A warning reached the inn"), "Warning did not reach the Library")
        return
    await click("Prepare via Reifenstein")
    await click("Orders")
    check(label("Entry order · On arrival") and not label("Final release authorized"), "Orders reused")
    await click("Night")
    check(label("Entry order · Night"), "Could not reorder")
    capture("revisit")
    await click("Party")
    await click("+  ")
    await click("Supplies")
    await click("Pack one more Lantern")
    await click("Pack one more Flask of lamp oil")
    check(label("Light from supplies · 24 turns"), "Missing new fuel")
    await click("Orders")
    await click("Thuins Quarry")
    await click("Bring everyone back")
    check(not label("Camp outside") and label("Expected back"), "Revisit retained castle forecast")
    capture("ordinary")
    await dispatch("Thuins Quarry")
    check(label("Thuins Quarry") and not label("Entry order") and label("No account has reached"), "Ordinary receipt")
    var before := FileAccess.get_sha256(save_path())
    await click("Library")
    await click("Reifenstein")
    await click("Journals")
    check(not button("Thuins Quarry · Day") and not label("No account has reached"), "Leaked quarry departure")
    await click("Reifenstein · Day")
    check(label("Arrived"), "Missing filtered account")
    capture("filtered")
    await click("Back to Library")
    check(button("Prepare via Reifenstein") != null, "Lost castle")
    await click("Thuins Quarry")
    await click("Journals")
    check(not button("Reifenstein · Day") and not label("Arrived"), "Leaked castle account")
    await click("Thuins Quarry · Day")
    check(label("No account has reached"), "Missing pending departure")
    await click("All journals")
    check(button("Thuins Quarry · Day").get_index() < button("Reifenstein · Day").get_index(), "Order")
    check(not label("No account has reached"), "Stale account")
    capture("all")
    await click("Back to Library")
    check(not button("Journals") and FileAccess.get_sha256(save_path()) == before, "Reading changed the game")

func overdue_search():
    await click("Library")
    await click("All journals")
    for b in town.find_children("*", "Button", true, false):
        if b.is_visible_in_tree() and " · Overdue" in b.text:
            await click(b.text)
            break
    var before := state()
    await click("Prepare search party")
    await click("+  ")
    await click("Supplies")
    await click("+  Rope")
    check(label("Packed · ") and not label("Can buy"), "Search stock")
    await click("Cancel preparation")
    var cancelled := state()
    check(button("Prepare search party") != null and cancelled.tick == before.tick and
        cancelled.expeditions.size() == before.expeditions.size(), "Lost overdue account")
    await click("Prepare search party")
    check(not button("Review departure"), "Search retained the previous draft")
    await click("+  ")
    await click("Supplies")
    check(button("+  Rope") != null and not label("Packed · "), "Search retained the pack")
    await click("Review departure")
    await click("Confirm departure · 1 watch")
    check(state().tick == before.tick + 1 and state().expeditions.size() == before.expeditions.size() + 1,
        "Search did not dispatch for one watch")

func after_warning():
    # Optional disposable campaign with a delivered warning.
    await prepare()
    check(not label("Final release authorized"), "Authorization inferred")
    if "--lead" in OS.get_cmdline_user_args():
        await click("Lime yard")
        check(label("Goal · Lime yard"), "Missing reported opportunity")
        capture("lead")
    else:
        await click("Get the Gold")
    await click("Night")
    await click("Authorize final")
    check(label("Final release authorized") and label("Goal · Explore") and label("Entry order · Night"), "Dedicated order")
    capture("release")
    await click("Withdraw authorization")
    check(not label("Final release authorized"), "Failed to revoke")
    await click("Authorize final")
    await ordinary()
    await click("Authorize final")
    await dispatch()
    check(label("Final release authorized") and label("No account has reached"), "Authorization lost on dispatch")

func ending():
    # For a controlled ending fixture only.
    for watch in 8:
        if label("Campaign ended"):
            break
        await click("Great hall")
        await click("Pass watch")
        await clear_notices()
    check(label("Campaign ended") and label("Everyone in the common room"), "Missing ending")
    check(not label("bankrupt") and not button("Pass watch"), "Incorrect ending controls")
    capture("ending")

func run():
    town = load("res://scenes/Town.tscn").instantiate()
    root.add_child(town)
    for i in 10:
        await process_frame
    var args := OS.get_cmdline_user_args()
    if "--output" in args:
        output = args[args.find("--output") + 1]
        RenderingServer.render_loop_enabled = false
    await clear_notices()
    await click("The Three Flames")
    if "--overdue" in args:
        await overdue_search()
    elif "--ending" in args:
        await ending()
    elif "--warning" in args:
        await after_warning()
    elif "--load" in args:
        await revisit()
    else:
        await first_visit()
    town.queue_free()
    for i in 15:
        OS.delay_msec(20)
        await process_frame
    print("PASS Reifenstein")
    quit()

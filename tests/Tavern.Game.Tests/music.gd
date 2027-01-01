extends SceneTree

# Run with temporary saves only. See src/Tavern.Game/audio/README.md.
const PASS_TITLE := "A Stranger on the Pass"
const PASS_REPORT := "The muleteers say a stranger has been stopping travellers above the last pasture. Three mornings running now, in the same bend of the road."
const FILES = {
    "Town": "the_wind_blows_softly", "Night": "midnight", "Tavern": "lively_tavern",
    "Memorial": "memories_of_the_hill", "Library": "mystery", "Region": "harbor_after_dusk",
    "Departure": "the_adventure_begins", "OldMansion": "old_mansion", "Ghost": "ghost"
}
var town: Control
var players := {}
var allow_departure := false

func _initialize():
    run.call_deferred()

func check(ok: bool, message: String):
    if not ok:
        push_error(message)
        quit(1)

func _process(_delta):
    if players.size() == FILES.size():
        var power := 0.0
        for p in players.values():
            power += p.volume_linear * p.volume_linear
        check(absf(power - 0.25) < 0.001, "Music power drifted to " + str(power))
        check(allow_departure or not players.Departure.playing, "Unexpected departure")
    return false

func click(prefix: String, disabled := false):
    for frame in 240:
        for b in town.find_children("*", "Button", true, false):
            if b.is_visible_in_tree() and (b.text.begins_with(prefix) or b.tooltip_text.begins_with(prefix)):
                check(b.disabled == disabled, "Unexpected availability of " + prefix)
                b.pressed.emit()
                await process_frame
                await process_frame
                if prefix == "OK":
                    for i in 240:
                        if not is_instance_valid(b) or not b.is_inside_tree():
                            return
                        await process_frame
                    check(false, "Notice did not close")
                while town.has_node("WatchTransition"):
                    await process_frame
                return
        await process_frame
    check(false, "Missing button " + prefix + " among " + str(town.find_children("*", "Button", true, false).map(func(b): return b.text)))

func settled(cue: String):
    await create_timer(1.7).timeout
    for name in players:
        var p: AudioStreamPlayer = players[name]
        if name == cue:
            check(p.playing and not p.stream_paused and absf(p.volume_linear - 0.5) < 0.001, "Missing " + name)
        else:
            check(p.volume_linear < 0.001 and (not p.playing or p.stream_paused), "Still audible " + name)
    print("Playing ", cue)

func run():
    town = load("res://scenes/Town.tscn").instantiate()
    root.add_child(town)
    await process_frame
    check(town.find_children("*", "AudioStreamPlayer", true, false).size() == FILES.size(), "Player count")
    for cue in FILES:
        var p: AudioStreamPlayer = town.get_node(cue + "Music")
        check(p.bus == &"Music", "Wrong music bus for " + cue)
        players[cue] = p
        check(p.stream.resource_path == "res://audio/" + FILES[cue] + ".ogg", "Wrong audio for " + cue)
        check(p.stream.loop == (cue != "Departure") and p.stream.loop_offset == 0, "Loop setting " + cue)
        check(p.pitch_scale == 1.0, "Pitch changed")
    var args = OS.get_cmdline_user_args()
    allow_departure = "--load" in args and args[1].ends_with(".preparing")
    if "--world-news-preview" in args:
        await world_news()
    elif "--check-news-save" in args:
        await resume_news()
    elif "--check-news-history" in args:
        await check_history()
    elif "--load" in args:
        if allow_departure:
            await settled("Departure")
            await send(true)
        elif args[1].ends_with(".before"):
            await click("The Three Flames")
            await send()
            await click("Rooms")
            await settled("Tavern")
            check(not players.Departure.playing, "Navigation left the cue running")
        else:
            await night()
    else:
        await daytime()
    players.clear()
    town.queue_free()
    await create_timer(0.35).timeout
    print("PASS music")
    quit()

func check_notice(title: String, art: String):
    var labels = town.find_children("*", "Label", true, false)
    check(labels.any(func(l): return l.is_visible_in_tree() and l.text == title), "Missing " + title)
    var ok = root.gui_get_focus_owner()
    check(ok is Button and ok.text == "OK", "Lost acknowledgement focus")
    var pictures = town.find_children("*", "TextureRect", true, false).filter(
        func(p): return p.is_visible_in_tree() and p.texture and p.texture.resource_path.begins_with("res://art/events/"))
    if art.is_empty():
        check(pictures.is_empty(), "Event art leaked into ordinary notice")
    else:
        check(pictures.size() == 1 and pictures[0].texture.resource_path == "res://art/events/" + art + ".png", "Wrong event artwork")

func check_anonymous_report():
    var labels = town.find_children("*", "Label", true, false)
    check(labels.filter(func(l): return l.is_visible_in_tree() and l.text == PASS_REPORT).size() == 1,
        "Expected the anonymous pass report exactly once")
    for control in town.find_children("*", "Control", true, false):
        if not control.is_visible_in_tree():
            continue
        var visible_text: String = control.tooltip_text
        if control is Label or control is Button or control is RichTextLabel:
            visible_text += " " + control.text
        for word in ["Ingrid", "Kerner", "inquisitor", "witch hunter", "witch-hunter", "witch huntress"]:
            check(visible_text.findn(word) == -1, "Pass notice revealed " + word)

func world_news():
    await create_timer(0.45).timeout
    check_notice(PASS_TITLE, "inquisitor-pass")
    check_anonymous_report()
    check(players.OldMansion.volume_linear > 0.05 and players.Town.volume_linear > 0.2, "Missing opening fade")
    await click("OK")
    await create_timer(0.3).timeout
    check_notice("The Keep Beneath the Snow", "avalanche-keep")
    for p in [players.Town, players.OldMansion, players.Ghost]:
        check(p.volume_linear > 0.01, "Mid-fade dismissal cut " + p.name)
    await settled("Ghost")
    # Quit with the second notice pending so --load must acknowledge it.

func resume_news():
    check_notice("The Keep Beneath the Snow", "avalanche-keep")
    await settled("Ghost")
    var ghost: AudioStreamPlayer = players.Ghost
    check(ghost.get_playback_position() < 2.5, "Ghost did not start at zero")
    ghost.seek(ghost.stream.get_length() - 0.3)
    await create_timer(0.8).timeout
    check(ghost.playing and ghost.get_playback_position() < 1.5, "Ghost did not loop")
    await click("OK")
    await settled("Town")
    check_notice("Road conditions", "")
    var town_loop = players.Town.get_stream_playback()
    await click("OK")
    check(players.Town.get_stream_playback() == town_loop, "Unscored notice restarted the location")

func check_history():
    await settled("Town")
    check(not players.OldMansion.playing and not players.Ghost.playing, "Acknowledged cue replayed on load")
    await click("Notices")
    await settled("Town")
    var labels = town.find_children("*", "Label", true, false)
    check_anonymous_report()
    for title in [PASS_TITLE, "The Keep Beneath the Snow", "Road conditions"]:
        check(labels.filter(func(l): return l.is_visible_in_tree() and l.text == title).size() == 1, "History mismatch for " + title)
    check(not players.OldMansion.playing and not players.Ghost.playing, "History started a cue")

func daytime():
    await settled("Town")
    var town_loop = players.Town.get_stream_playback()
    await click("OK") # Inheritance
    check(players.Town.get_stream_playback() == town_loop, "Opening restarted the town music")
    await click("The Three Flames")
    await create_timer(0.65).timeout
    var mid: float = players.Tavern.volume_linear
    check(mid > 0.25 and mid < 0.42, "Unexpected transition speed")
    await click("Back to Sterzing")
    await create_timer(0.25).timeout
    check(players.Tavern.volume_linear < mid and players.Tavern.volume_linear > 0.05, "Abrupt reversal")
    await click("The Three Flames")
    await create_timer(0.2).timeout
    await click("Library")
    await create_timer(0.2).timeout
    for p in [players.Town, players.Tavern, players.Library]:
        check(p.volume_linear > 0.03, "Third theme cut the prior mix")
    await settled("Library")
    await click("Regional map")
    await settled("Region")
    var paused: float = players.Library.get_playback_position()
    await create_timer(0.2).timeout
    check(absf(players.Library.get_playback_position() - paused) < 0.1, "Silent loop advanced")
    await click("Back to Library")
    await create_timer(0.25).timeout
    check(players.Library.get_playback_position() >= paused, "Library restarted")
    await settled("Library")
    var library = players.Library.get_stream_playback()
    await click("All journals")
    await settled("Library")
    await click("Back to Library")
    check(players.Library.get_stream_playback() == library, "Journal restarted the Library")
    await click("Rooms")
    await settled("Tavern")
    var playing = players.Tavern.get_stream_playback()
    for room in ["Armory", "Great hall", "Hire retainers"]:
        await click(room)
        check(players.Tavern.get_stream_playback() == playing, "Restart on " + room)
    await click("Characters")
    var selector = town.find_children("*", "OptionButton", true, false)[0]
    selector.item_selected.emit(1)
    await click("Confirm search")
    await click("Improved")
    await click("Finish recruitment")
    await click("Back to Sterzing")
    await click("Market")
    await click("Visit ·")
    await click("Browse provisions")
    await click("Torch ·")
    await click("Buy and finish visit")
    await click("The Three Flames")
    await click("Library")
    await settled("Library")
    allow_departure = true
    await click("Prepare expedition")
    await create_timer(0.6).timeout
    var departure: AudioStreamPlayer = players.Departure
    check(departure.volume_linear > 0.2 and players.Library.volume_linear > 0.25, "No preparation fade")
    await settled("Departure")
    var save = OS.get_cmdline_user_args()[1]
    check(DirAccess.copy_absolute(save, save + ".preparing") == OK, "Could not fork preparation")
    # Send disabled button signals to exercise backend rejection of an empty party.
    departure.seek(departure.stream.get_length() - 0.3)
    var playback := departure.get_stream_playback()
    await click("Review departure", true)
    await create_timer(0.8).timeout
    check(playback.get_loop_count() == 1 and departure.get_playback_position() < 1.5, "Review did not loop")
    await click("Confirm departure", true)
    await click("Back to preparation")
    check(playback == departure.get_stream_playback(), "Rejection restarted preparation")
    await click("Cancel preparation")
    await settled("Library")
    check(not departure.playing, "Cancel did not restore Library music")
    allow_departure = false
    await click("Great hall")
    check(DirAccess.copy_absolute(save, save + ".before") == OK, "Could not fork dispatch fixture")
    await send()
    await click("Back to Library")
    await click("All journals")
    await click("Thuins Quarry · Day")
    check(departure.playing and departure.volume_linear > 0.49, "Reading interrupted cue")
    departure.seek(departure.stream.get_length() - 2)
    await create_timer(1).timeout
    check(departure.volume_linear > 0 and players.Library.volume_linear > 0, "No return transition")
    await settled("Library")
    allow_departure = false
    check(not departure.playing, "Departure restarted at end")

func send(resumed := false):
    if not resumed:
        allow_departure = true
        await click("Prepare expedition")
        await settled("Departure")
    var departure: AudioStreamPlayer = players.Departure
    check(departure.get("parameters/looping"), "Preparation is not looping")
    var playback := departure.get_stream_playback()
    await click("+  ")
    await click("Supplies")
    await click("Pack one more Torch")
    await click("Review departure")
    check(playback == departure.get_stream_playback(), "Loadout or review restarted preparation")
    if resumed:
        departure.seek(departure.stream.get_length() - 0.9)
        playback = departure.get_stream_playback()
    await click("Confirm departure")
    check(not departure.get("parameters/looping"), "Dispatch kept looping")
    if resumed:
        check(playback.get_loop_count() == 0 and not departure.playing, "Late dispatch repeated the cue")
        await settled("Library")
        return
    await settled("Departure")
    check(playback == departure.get_stream_playback(), "Dispatch restarted preparation")

func night():
    await settled("Night")
    players.Night.seek(players.Night.stream.get_length() - 0.3)
    await create_timer(0.8).timeout
    check(players.Night.playing and players.Night.get_playback_position() < 1.5, "Midnight did not loop")
    await click("Graveyard")
    await settled("Memorial")
    await click("Back to Sterzing")
    await click("The Three Flames")
    await settled("Tavern")
    await click("Library")
    await settled("Library")
    await click("Regional map")
    await settled("Region")
    await click("Back to Library")
    await click("Back to Sterzing")
    await click("Smithy")
    await click("Visit ·")
    await settled("Night")
    await click("Finish visit")
    await settled("Town")
    await click("Continue")
    await click("Rathaus")
    await click("Visit ·")
    await settled("Town")

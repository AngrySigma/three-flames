extends SceneTree

# Run with temporary saves only. See src/Tavern.Game/audio/README.md.
const FILES = {
    "Town": "the_wind_blows_softly", "Night": "midnight", "Tavern": "lively_tavern",
    "Memorial": "memories_of_the_hill", "Library": "mystery", "Region": "harbor_after_dusk",
    "Departure": "the_adventure_begins"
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
    check(town.find_children("*", "AudioStreamPlayer", true, false).size() == 7, "Player count")
    for cue in FILES:
        var p: AudioStreamPlayer = town.get_node(cue + "Music")
        players[cue] = p
        check(p.stream.resource_path == "res://audio/" + FILES[cue] + ".ogg", "Wrong audio for " + cue)
        check(p.stream.loop == (cue != "Departure") and p.stream.loop_offset == 0, "Loop setting " + cue)
        check(p.pitch_scale == 1.0, "Pitch changed")
    var args = OS.get_cmdline_user_args()
    if "--load" in args:
        if args[1].ends_with(".before"):
            await click("The Three Flames")
            await send()
            await click("Library")
            await settled("Library")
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

func daytime():
    await settled("Town")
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
    await click("Rooms")
    await settled("Tavern")
    var playing = players.Tavern.get_stream_playback()
    for room in ["Armory", "Journal", "Great hall", "Hire retainers"]:
        await click(room)
        check(players.Tavern.get_stream_playback() == playing, "Restart on " + room)
    await click("Characters")
    var selector = town.find_children("*", "OptionButton", true, false)[0]
    selector.item_selected.emit(1)
    await click("Confirm search")
    await click("Improved")
    await click("Finish recruitment")
    await click("Library")
    await settled("Library")
    await click("Prepare expedition")
    await settled("Tavern")
    # Send disabled button signals to exercise backend rejection of an empty party.
    await click("Review departure", true)
    await click("Confirm departure", true)
    await click("Back to preparation")
    await click("Finish without dispatching")
    await click("Great hall")
    var save = OS.get_cmdline_user_args()[1]
    check(DirAccess.copy_absolute(save, save + ".before") == OK, "Could not fork dispatch fixture")
    await send()
    var departure: AudioStreamPlayer = players.Departure
    await click("Rooms")
    check(departure.playing and departure.volume_linear > 0.49, "Ordinary room interrupted cue")
    departure.seek(departure.stream.get_length() - 2)
    await create_timer(1).timeout
    check(departure.volume_linear > 0 and players.Tavern.volume_linear > 0, "No return transition")
    await settled("Tavern")
    allow_departure = false
    check(not departure.playing, "Departure restarted at end")

func send():
    await click("Prepare expedition")
    await click("+  ")
    await click("Supplies")
    await click("Pack one more Lantern")
    await click("Review departure")
    check(not players.Departure.playing, "Preview started departure")
    allow_departure = true
    await click("Confirm departure")
    await settled("Departure")
    check(players.Departure.get_playback_position() < 2.5, "Departure did not start at zero")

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
    await click("Rathaus")
    await click("Visit ·")
    await settled("Town")

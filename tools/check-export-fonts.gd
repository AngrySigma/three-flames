extends SceneTree


func _initialize():
    var args = OS.get_cmdline_user_args()
    if not ProjectSettings.load_resource_pack(args[0]):
        push_error("Could not mount " + args[0])
        quit(1)
        return
    for filename in args.slice(1):
        var font = load("res://fonts/" + filename)
        if not font is FontFile or font.data.is_empty():
            push_error("Missing export font: " + filename)
            quit(1)
            return
        print("Loaded export font: " + filename)
    quit()

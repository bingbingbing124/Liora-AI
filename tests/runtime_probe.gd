# Smoke native tray dispatch and the live frame scheduler without a user save.
extends SceneTree
var scene
var popup
var actions
var behavior
var tests
var started := 0
var armed := 0
var ticks := 0
var stage := 0

func _initialize():
    if DisplayServer.get_name() == "headless" or not OS.get_cmdline_user_args().has("--smoke-runtime"):
        quit(1)
        return
    call_deferred("begin")

func begin():
    scene = load("res://scenes/Main.tscn").instantiate()
    root.add_child(scene)
    var tray = scene.find_children("*", "StatusIndicator",true,false)[0]
    popup = tray.get_node(tray.menu)
    # The tray groups items in category submenus (IDs 60 actions, 61 behavior).
    actions = popup.get_item_submenu_node(popup.get_item_index(60))
    behavior = popup.get_item_submenu_node(popup.get_item_index(61))
    tests = actions.get_item_submenu_node(actions.get_item_index(33))
    started = Time.get_ticks_msec()
    process_frame.connect(check_frame)

func check_frame():
    var now = Time.get_ticks_msec()
    var age = now - started
    if age > 24000:
        push_error("Runtime probe timeout at stage %d, limit %d" % [stage, Engine.max_fps])
        quit(1)
        return
    match stage:
        0:
            if age < 1450: return
            ticks = scene.get_meta("life_ticks")
            print("LIVE idle fps=", Engine.max_fps," brain ticks=",ticks)
            if Engine.max_fps != 24 or ticks < 10 or ticks > 17: quit(1)
            var quiet = behavior.get_item_index(36)
            if quiet < 0 or behavior.is_item_checked(quiet): quit(1)
            behavior.id_pressed.emit(36)
            if not behavior.is_item_checked(quiet): quit(1)
            popup.id_pressed.emit(1)
            behavior.id_pressed.emit(36)
            if behavior.is_item_checked(quiet): quit(1)
            print("LIVE quiet toggle and recall dispatched")
            var strength = behavior.get_item_submenu_node(behavior.get_item_index(34))
            if not strength.is_item_checked(0): quit(1)
            for i in [1,2,0]:
                strength.id_pressed.emit(i)
                if not strength.is_item_checked(i): quit(1)
            behavior.id_pressed.emit(32)
            if not tests.is_item_disabled(0) or not tests.is_item_disabled(1) or not tests.is_item_disabled(2): quit(1)
            behavior.id_pressed.emit(32)
            tests.id_pressed.emit(4)
            armed = now
            stage += 1
        1:
            if scene.get_meta("life_play") == "None": return
            print("LIVE first action after ",now-armed," ms, fps=",Engine.max_fps)
            if now-armed < 1990 or now-armed > 2450 or Engine.max_fps != 60: quit(1)
            stage += 1
        2:
            if scene.get_meta("life_play") != "Hang": return
            popup.id_pressed.emit(0)
            stage += 1
        3:
            if RenderingServer.is_render_loop_enabled(): return
            print("LIVE hidden render loop off, pump=",Engine.max_fps)
            popup.id_pressed.emit(0)
            stage += 1
        4:
            if not RenderingServer.is_render_loop_enabled(): return
            popup.id_pressed.emit(1)
            tests.id_pressed.emit(7)
            stage += 1
        5:
            if not scene.get_meta("life_sleep") or Engine.max_fps != 10: return
            print("LIVE deep sleep fps=",Engine.max_fps)
            actions.id_pressed.emit(11)
            stage += 1
        6:
            if scene.get_meta("life_sleep"): return
            print("LIVE tray dispatch, interrupt, hide/show and sleep passed")
            quit()

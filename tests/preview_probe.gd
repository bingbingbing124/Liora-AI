extends SceneTree

func _initialize():
    if DisplayServer.get_name() == "headless" or not OS.get_cmdline_user_args().has("--smoke-runtime"):
        quit(1)
        return
    call_deferred("run")

func run():
    var scene = load("res://scenes/Main.tscn").instantiate()
    root.add_child(scene)
    var tray = scene.find_children("*","StatusIndicator",true,false)[0]
    var popup = tray.get_node(tray.menu)
    var actions = popup.get_item_submenu_node(popup.get_item_index(60))
    var previews = actions.get_item_submenu_node(actions.get_item_index(35))
    if OS.get_cmdline_user_args().has("--test-daily-idle"):
        var start = Time.get_ticks_msec()
        while not scene.has_meta("idle_clip"):
            if Time.get_ticks_msec() - start > 7500: quit(1); return
            await process_frame
        var clip = scene.get_meta("idle_clip")
        await create_timer(.45).timeout
        var behavior = popup.get_item_submenu_node(popup.get_item_index(61))
        behavior.id_pressed.emit(36)
        await create_timer(.35).timeout
        if scene.get_meta("idle_result") != clip + "/Interrupted": quit(1); return
        print("OFFLINE quiet interrupted ",clip)
        behavior.id_pressed.emit(36)
        for label in ["伸个懒腰","喝奶茶"]:
            var menu = previews
            if label == "喝奶茶":
                for i in range(previews.item_count):
                    if previews.get_item_text(i) == "饮食": menu = previews.get_item_submenu_node(i)
            menu.about_to_popup.emit()
            var found = false
            for i in range(menu.item_count):
                if menu.get_item_text(i).begins_with(label) and not menu.is_item_disabled(i):
                    menu.id_pressed.emit(menu.get_item_id(i))
                    found = true
                    break
            if not found: quit(1); return
            await create_timer(6.1).timeout
            if not "完成" in tray.tooltip: quit(1); return
            print("OFFLINE tray completed ",label)
        quit()
        return
    if previews.item_count != 17 or previews.get_item_id(previews.item_count-1) != 99: quit(1); return
    if OS.get_cmdline_user_args().has("--test-missing"):
        for id in [0,2]:
            previews.id_pressed.emit(id)
            if not "缺少可用片段" in tray.tooltip: quit(1); return
        previews.id_pressed.emit(1)
        if not "正在预览" in tray.tooltip: quit(1); return
        print("PREVIEWS missing clips isolated")
        quit()
        return
    for id in [0,0,1,2]:
        previews.id_pressed.emit(id)
        await create_timer(.3).timeout
        if not "正在预览" in tray.tooltip or Engine.max_fps != 60: quit(1); return
        if id==1:
            previews.id_pressed.emit(99)
            if not "停止预览" in tray.tooltip: quit(1); return
        else:
            await create_timer(2.8).timeout
            if not "完成" in tray.tooltip: quit(1); return
    previews.id_pressed.emit(0)
    await create_timer(.3).timeout
    popup.id_pressed.emit(0)
    await create_timer(.4).timeout
    if RenderingServer.is_render_loop_enabled(): quit(1); return
    popup.id_pressed.emit(0)
    await create_timer(.8).timeout
    if not RenderingServer.is_render_loop_enabled() or Engine.max_fps != 24: quit(1); return
    print("PREVIEWS passed replay stop hide restore")
    quit()

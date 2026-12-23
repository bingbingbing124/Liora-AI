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
    if previews.item_count != 5: quit(1); return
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

# Synthetic events, an isolated store and the mock HTTP client only.
extends SceneTree

func _initialize():
    var args = OS.get_cmdline_user_args()
    if DisplayServer.get_name() == "headless" or not OS.has_feature("editor") or not args.has("--smoke-runtime") or not args.has("--smoke-ai") or not args.has("--test-journal"):
        quit(1)
        return
    call_deferred("run")

var desk
func button(title):
    for b in desk.find_children("*","Button",true,false):
        if b.text == title: return b
    return null

func press(title):
    var b = button(title)
    if not b or b.disabled:
        print("JOURNAL missing button ",title)
        quit(1)
        return
    b.pressed.emit()

func shows(part):
    for label in desk.find_children("*","Label",true,false):
        if part in label.text: return true
    return false

func run():
    var scene = load("res://scenes/Main.tscn").instantiate()
    root.add_child(scene)
    var tray = scene.find_children("*","StatusIndicator",true,false)[0]
    var popup = tray.get_node(tray.menu)
    var menu = popup.get_item_submenu_node(popup.get_item_index(62))
    await create_timer(.6).timeout
    scene.CheckSharing("today")
    menu.id_pressed.emit(47)
    await create_timer(.25).timeout
    desk = scene.get_children().filter(func(w): return w is Window and "分享与牵挂" in w.title)[0]
    if not desk.visible or not button("启用手记") or not button("启用习惯学习"): quit(1); return
    scene.CheckSharing("pat")
    await create_timer(3.25).timeout
    press("启用手记")
    press("启用习惯学习")
    if button("删除手记"): quit(1); return
    scene.CheckSharing("pat")
    press("刷新")
    if not shows("摸了 1 次头") or not shows("心情变好过") or button("润色预览"): quit(1); return
    press("停止学习")
    press("查看偏好")
    if not shows("+0.004"): quit(1); return
    press("返回手记")
    press("重置偏好")
    press("确认操作")
    press("查看偏好")
    if shows("+0.004"): quit(1); return
    press("返回手记")
    press("情景记忆")
    press("启用情景记忆")
    await create_timer(.4).timeout
    press("新增事项")
    desk.find_children("*","LineEdit",true,false)[0].text = "合成的蓝色书签"
    press("确认保存到本机")
    await create_timer(.4).timeout
    press("手记与习惯")
    press("选入今日记忆")
    press("仅在今日手记引用")
    await create_timer(.35).timeout
    if not shows("合成的蓝色书签") or scene.ProbeRequests()!=0: quit(1); return
    desk.get_texture().get_image().save_png("res://.godot/journal.png")
    press("删除手记")
    press("确认操作")
    if button("删除手记"): quit(1); return
    press("选入今日记忆")
    press("仅在今日手记引用")
    scene.CheckSharing("pat")
    press("刷新")
    press("管理来源记忆")
    press("删除")
    press("确认删除")
    await create_timer(.4).timeout
    press("手记与习惯")
    if shows("合成的蓝色书签") or button("管理来源记忆") or not shows("摸了 1 次头"): quit(1); return
    print("JOURNAL offline, preferences, independent deletion and source pruning passed")
    desk.hide()
    if not scene.CheckSharing("enable"): quit(1); return
    menu.id_pressed.emit(47)
    await create_timer(.25).timeout
    press("润色预览")
    press("返回手记")
    if scene.ProbeRequests()!=0: quit(1); return
    press("润色预览")
    press("确认润色一次")
    await create_timer(.65).timeout
    if not shows("今天呀，我") or scene.ProbeRequests()!=1 or scene.ProbeObservations()!=0: quit(1); return
    scene.CheckSharing("defer")
    press("润色预览")
    press("确认润色一次")
    await create_timer(.3).timeout
    if not scene.CheckSharing("polishing"): quit(1); return
    press("返回手记")
    press("停止记录")
    scene.CheckSharing("pat")
    press("刷新")
    if not shows("摸了 1 次头") or button("润色预览"): quit(1); return
    press("清空手记")
    press("确认操作")
    if not scene.CheckSharing("resume"): quit(1); return
    await create_timer(.5).timeout
    press("刷新")
    if button("删除手记") or scene.ProbeRequests()!=2 or scene.ProbeObservations()!=0: quit(1); return
    print("JOURNAL PASS confirmation, polish, opt-out and stale reply rejected")
    quit(0)

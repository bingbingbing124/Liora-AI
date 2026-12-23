# Synthetic data and mock HTTP only. Never access the system clipboard.
extends SceneTree

func _initialize():
    var args = OS.get_cmdline_user_args()
    if DisplayServer.get_name() == "headless" or not args.has("--smoke-runtime") or not args.has("--smoke-ai") or not args.has("--test-sharing") or not OS.has_feature("editor"):
        quit(1)
        return
    call_deferred("run")

func button(w, title):
    for b in w.find_children("*","Button",true,false):
        if title in b.text: return b
    return null

func press(w, title):
    var b = button(w, title)
    if not b or b.disabled:
        print("SHARING missing button ", title)
        quit(1)
        return
    b.pressed.emit()

func capture(w, name):
    w.get_texture().get_image().save_png("res://.godot/share-" + name + ".png")

func run():
    var scene = load("res://scenes/Main.tscn").instantiate()
    root.add_child(scene)
    var tray = scene.find_children("*","StatusIndicator",true,false)[0]
    var popup = tray.get_node(tray.menu)
    var menu = popup.get_item_submenu_node(popup.get_item_index(62))
    var behavior = popup.get_item_submenu_node(popup.get_item_index(61))
    if behavior.is_item_checked(behavior.get_item_index(30)): behavior.id_pressed.emit(30)
    await create_timer(.5).timeout
    if not scene.CheckSharing("today"): quit(1); return
    menu.id_pressed.emit(45)
    await create_timer(.3).timeout
    var desk = scene.get_children().filter(func(w): return w is Window and "分享与牵挂" in w.title)[0]
    if not desk.visible or not root.unfocusable: quit(1); return
    capture(desk, "input")
    desk.find_children("*","TextEdit",true,false)[0].text = "一份模拟的文字"
    press(desk,"端详文字")
    await create_timer(.3).timeout
    capture(desk, "offline")
    if button(desk,"确认发送") or not scene.CheckSharing("inspect"): quit(1); return
    press(desk,"取消并丢弃")
    if desk.visible or scene.ProbeRequests() != 0: quit(1); return
    print("SHARING offline inspection and cancel passed")
    menu.id_pressed.emit(46)
    await create_timer(.2).timeout
    press(desk,"启用情景记忆")
    await create_timer(.4).timeout
    press(desk,"新增事项")
    var lines = desk.find_children("*","LineEdit",true,false)
    lines[0].text = "明天下午答辩"
    button(desk, "到指定时间").button_pressed = true
    lines[1].text = "2031-01-01 17:00 +08:00"
    lines[2].text = "答辩还顺利吗？"
    await create_timer(.25).timeout
    capture(desk,"add")
    press(desk,"确认保存")
    await create_timer(.4).timeout
    capture(desk,"book")
    if not button(desk,"取消回访"): quit(1); return
    behavior.id_pressed.emit(36)
    desk.hide()
    scene.CheckSharing("tomorrow")
    await create_timer(2.4).timeout
    if not scene.CheckSharing("quiet"): quit(1); return
    behavior.id_pressed.emit(36)
    await create_timer(3.8).timeout
    if not scene.CheckSharing("asked") or scene.ProbeRequests() != 0:
        print("SHARING visit not completed")
        quit(1); return
    print("SHARING local cross-day, quiet, visible and marked passed")
    for w in scene.get_children():
        if w is Window and w.visible and w.unfocusable: capture(w,"visit")
    if not scene.CheckSharing("enable"): quit(1); return
    var img = Image.create(2048,1024,false,Image.FORMAT_RGBA8)
    img.fill(Color("EDE7FF"))
    img.fill_rect(Rect2i(490,240,1068,544),Color("8D74C7"))
    img.fill_rect(Rect2i(540,295,968,434),Color("FAF8FF"))
    img.save_png("res://.godot/drop.png")
    img.convert(Image.FORMAT_RGB8)
    img.save_jpg("res://.godot/drop.jpg")
    if not scene.ProbeFileDrop(): quit(1); return
    await create_timer(.9).timeout
    if not desk.visible or not button(desk, "确认发送"):
        print("SHARING native WM_DROPFILES unavailable")
        quit(1); return
    else:
        print("SHARING native WM_DROPFILES received")
    capture(desk,"preview")
    var pictures = desk.find_children("*","TextureRect",true,false)
    if not pictures.any(func(p): return p.texture and p.texture.get_width()==1536 and p.texture.get_height()==768): quit(1); return
    press(desk,"取消并丢弃")
    await create_timer(.3).timeout
    if scene.ProbeRequests() != 0: quit(1); return
    menu.id_pressed.emit(45)
    await create_timer(.2).timeout
    desk.files_dropped.emit(PackedStringArray([ProjectSettings.globalize_path("res://.godot/drop.jpg")]))
    await create_timer(.85).timeout
    press(desk,"确认发送一次")
    await create_timer(1.6).timeout
    if scene.ProbeRequests()!=1 or scene.ProbeObservations()!=0 or not scene.CheckSharing("image"):
        print("SHARING image confirmation failed")
        quit(1); return
    print("SHARING PNG cancel, JPEG one send, zero capture and zero history passed")
    menu.id_pressed.emit(45)
    await create_timer(.25).timeout
    var file = FileAccess.open("res://.godot/drop.txt",FileAccess.WRITE)
    file.store_string("选中文字")
    file.close()
    scene.CheckSharing("select")
    await create_timer(.4).timeout
    if desk.find_children("*","TextEdit",true,false)[0].text != "选中文字": quit(1); return
    press(desk,"确认发送一次")
    menu.id_pressed.emit(44)
    await create_timer(.95).timeout
    if scene.ProbeRequests()!=1: quit(1); return
    print("SHARING selection callback, UTF-8 preview and revocation before send passed")
    menu.id_pressed.emit(46)
    await create_timer(.25).timeout
    press(desk,"新增事项")
    lines = desk.find_children("*","LineEdit",true,false)
    lines[0].text = "明天下午答辩"
    button(desk,"允许在相关").button_pressed = true
    press(desk,"确认保存")
    await create_timer(.4).timeout
    desk.hide()
    scene.CheckSharing("late")
    await create_timer(.35).timeout
    if not scene.CheckSharing("sent"): print("SHARING recall failed"); quit(1); return
    menu.id_pressed.emit(46)
    await create_timer(.25).timeout
    press(desk,"清空全部")
    press(desk,"确认删除")
    await create_timer(.4).timeout
    if not scene.CheckDialogue("release"): quit(1); return
    await create_timer(.4).timeout
    if not scene.CheckSharing("removed"): quit(1); return
    desk.hide()
    scene.CheckSharing("again")
    await create_timer(.5).timeout
    if not scene.CheckSharing("absent") or scene.ProbeRequests()!=3: quit(1); return
    print("SHARING PASS recall, delete, stale callback rejected, next request clean")
    quit(0)

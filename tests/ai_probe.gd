# Only the isolated local transport and Godot UI textures. No desktop readback.
extends SceneTree

func _initialize():
    var args = OS.get_cmdline_user_args()
    if DisplayServer.get_name() == "headless" or not args.has("--smoke-runtime") or not args.has("--smoke-ai") or not OS.has_feature("editor"):
        quit(1)
        return
    call_deferred("run")

func button(win, text):
    for b in win.find_children("*", "Button", true, false):
        if b.text == text: return b
    return null

func render(win, label):
    var img = win.get_texture().get_image()
    if img != null and not img.is_empty():
        img.save_png("res://.godot/ai-test-" + label + ".png")

func run():
    var scene = load("res://scenes/Main.tscn").instantiate()
    root.add_child(scene)
    var tray = scene.find_children("*", "StatusIndicator",true,false)[0]
    var popup = tray.get_node(tray.menu)
    var companion = popup.get_item_submenu_node(popup.get_item_index(62))
    var windows = scene.get_children().filter(func(w): return w is Window)
    print("AI child windows ",windows.size())
    if windows.size() != 5:
        quit(1)
        return
    var settings = windows[3]
    companion.id_pressed.emit(40)
    await create_timer(.65).timeout
    if not settings.visible or settings.unfocusable or not root.unfocusable:
        quit(1)
        return
    render(settings,"main")
    button(settings,"行为权重").pressed.emit()
    var compile_button = button(settings,"根据人设生成行为权重")
    compile_button.pressed.emit()
    var weights = settings.find_children("*","HSlider",true,false).filter(func(s): return s.is_visible_in_tree())
    if weights.size() != 6 or compile_button.disabled:
        quit(1)
        return
    weights[0].value = 1.75
    button(settings,"相处记忆").pressed.emit()
    var note = settings.find_children("*","LineEdit",true,false).filter(func(f): return "手写小纸条" in f.placeholder_text)[0]
    note.text = "喜欢茉莉茶"
    button(settings,"新增纸条").pressed.emit()
    button(settings,"重置相处记录").pressed.emit()
    await create_timer(.2).timeout
    render(settings,"journal")
    if button(settings,"喜欢茉莉茶") == null or weights[0].value != 1.75:
        quit(1)
        return
    button(settings,"连接与对话").pressed.emit()
    for field in settings.find_children("*","LineEdit",true,false):
        if field.secret: field.text = "dummy"
        if field.placeholder_text == "https://api.example.com":
            field.text = "https://local.invalid"
            field.text_changed.emit(field.text)
    button(settings,"启用 AI 陪伴").button_pressed = true
    button(settings,"获取模型").pressed.emit()
    await create_timer(.35).timeout
    button(settings,"龙娘人设").pressed.emit()
    await create_timer(.3).timeout
    render(settings,"role")
    button(settings,"行为权重").pressed.emit()
    compile_button.pressed.emit()
    await create_timer(.4).timeout
    render(settings,"weights")
    if not is_equal_approx(weights[2].value, 1.6) or weights[0].value != 1.0:
        quit(1)
        return
    compile_button.pressed.emit()
    await create_timer(.4).timeout
    if compile_button.disabled or not is_equal_approx(weights[2].value, 1.6):
        quit(1)
        return
    button(settings,"感知与声音").pressed.emit()
    await create_timer(.3).timeout
    render(settings,"voice")
    button(settings,"保存设置").pressed.emit()
    await create_timer(.5).timeout
    if settings.visible or not windows[0].visible or not windows[0].unfocusable:
        print("AI settings or invite failed")
        quit(1)
        return
    render(windows[0],"invite")
    var editor = windows[2]
    var field = editor.find_children("*","LineEdit",true,false)[0]
    scene.ClickProbeBubble()
    await create_timer(.4).timeout
    print("AI editor ", editor.visible, " field focus ",field.has_focus()," window focus ",editor.has_focus())
    if not editor.visible or not field.has_focus() or editor.unfocusable:
        quit(1)
        return
    render(editor, "input")
    var esc = InputEventKey.new()
    esc.keycode = KEY_ESCAPE
    esc.pressed = true
    editor.window_input.emit(esc)
    await create_timer(.25).timeout
    if editor.visible: quit(1); return
    scene.ClickProbeBubble()
    await create_timer(.4).timeout
    if not editor.visible: quit(1); return
    field.text = "你今天在做什么呢？"
    field.text_submitted.emit(field.text)
    await create_timer(1.3).timeout
    var valid = true
    var heard = false
    for i in [0,1]:
        var w = windows[i]
        print("AI bubble ",i," ",w.visible," ",w.position," ",w.size," ",w.get_child(0).modulate.a)
        valid = valid and w.visible and w.unfocusable
        render(w,"chat"+str(i))
        for l in w.find_children("*","Label",true,false):
            print("AI label ",l.text," rect ", l.get_rect()," skipped ",l.lines_skipped)
            if "hidden" in l.text or "ACT" in l.text or l.lines_skipped != 0: valid = false
            if "窗台" in l.text and l.size.y > 20 and l.lines_skipped == 0: heard = true
    valid = valid and heard and not Rect2i(windows[0].position,windows[0].size).intersects(Rect2i(windows[1].position,windows[1].size))
    companion.id_pressed.emit(42)
    await create_timer(.35).timeout
    render(windows[4],"slider")
    valid = valid and windows[4].visible
    companion.id_pressed.emit(43)
    await create_timer(.25).timeout
    valid = valid and companion.is_item_checked(companion.get_item_index(43))
    companion.id_pressed.emit(43)
    await create_timer(.1).timeout
    windows[4].hide()
    companion.id_pressed.emit(40)
    await create_timer(.4).timeout
    button(settings,"相处记忆").pressed.emit()
    if not settings.find_children("*","Label",true,false).any(func(label):return "聊天 1" in label.text):
        quit(1)
        return
    button(settings,"删除选中").pressed.emit()
    if button(settings,"喜欢茉莉茶") != null:
        quit(1)
        return
    note.text = "手动新增"
    button(settings,"新增纸条").pressed.emit()
    button(settings,"清空小纸条").pressed.emit()
    if button(settings,"手动新增") != null or not settings.find_children("*","Label",true,false).any(func(label):return "聊天 1" in label.text):
        quit(1)
        return
    button(settings,"感知与声音").pressed.emit()
    button(settings,"立即观察发言一次").pressed.emit()
    await create_timer(1.2).timeout
    var silent = scene.get_meta("life_habit") == "Nod" and not windows[0].visible and not windows[1].visible and not editor.visible and not settings.visible
    for audio in scene.find_children("*","AudioStreamPlayer",true,false):
        silent = silent and not audio.playing
    print("AI silent observation ",silent)
    valid = valid and silent
    print("AI native settings, mock SSE, bubbles, sound = ",valid)
    quit(0 if valid else 1)

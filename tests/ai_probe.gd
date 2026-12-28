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

func find_text(w, value):
    for label in w.find_children("*", "Label", true, false):
        if label.text == value: return label
    return null

func center(label, w):
    return Vector2i(label.get_global_rect().get_center() * w.content_scale_factor)

func check_history(scene, windows):
    var reply = windows[0]
    var prompt = windows[1]
    var editor = windows[2]
    var toggle = find_text(reply, "记录")
    if not toggle or not scene.ProbeHistory("header", center(toggle, reply)): return false
    await create_timer(.3).timeout
    var panels = scene.get_children().filter(func(w): return w is Window and w.title == "Liora · 聊天记录")
    if panels.size() != 1: return false
    var panel = panels[0]
    if not panel.visible or editor.visible or prompt.visible or not panel.unfocusable: return false
    if not find_text(panel, "你今天在做什么呢？") or not find_text(panel, "哼，窗台给你留着呢。"): return false
    if panel.position.y + panel.size.y != reply.position.y: return false
    render(panel, "history-short")
    var pair = reply.get_texture().get_image()
    var log_image = panel.get_texture().get_image()
    var composite = Image.create(pair.get_width(), pair.get_height() + log_image.get_height(), false, pair.get_format())
    composite.blit_rect(log_image, Rect2i(Vector2i.ZERO, log_image.get_size()), Vector2i(panel.position.x - reply.position.x, 0))
    composite.blit_rect(pair, Rect2i(Vector2i.ZERO, pair.get_size()), Vector2i(0, log_image.get_height()))
    composite.save_png("res://.godot/ai-test-history-pair.png")
    if not scene.ProbeHistory("header", center(toggle, reply)): return false
    await create_timer(.2).timeout
    if panel.visible or not prompt.visible or editor.visible: return false
    if not scene.ProbeHistory("fill", Vector2i.ZERO): return false
    await create_timer(1.6).timeout
    if not scene.ProbeHistory("open", reply.size / 2): return false
    await create_timer(.25).timeout
    if not panel.visible or panel.size.y > ceil(300 * panel.content_scale_factor): return false
    if find_text(panel, "你今天在做什么呢？") or not find_text(panel,"第 1 次散步，走到哪儿了？"): return false
    var newest = find_text(panel, "今天走到第 10 扇窗啦。")
    if not newest or newest.get_global_rect().end.y > 300 or newest.get_global_rect().position.y < 210: return false
    render(panel, "history")
    print("HISTORY toggle, wheel, anchored and latest passed")
    var bottom = newest.get_global_rect().position.y
    if not scene.ProbeHistory("scroll", Vector2i(-20, -20)): return false
    if not scene.ProbeHistory("down", panel.size / 2): return false
    await create_timer(.2).timeout
    if newest.get_global_rect().position.y != bottom: return false
    if not scene.ProbeHistory("hold", Vector2i.ZERO): return false
    await create_timer(.2).timeout
    if not panel.visible or not scene.ProbeHistory("scroll", panel.size / 2): return false
    await create_timer(.2).timeout
    var y = newest.get_global_rect().position.y
    if y < 300: return false
    if not scene.ProbeHistory("append", Vector2i.ZERO): return false
    await create_timer(.4).timeout
    if abs(newest.get_global_rect().position.y - y) > 1 or find_text(panel, "第 1 次散步，走到哪儿了？"): return false
    var latest = find_text(panel, "新消息 ↓")
    if not latest.visible: return false
    render(panel, "history-unread")
    if not scene.ProbeHistory("jump", center(latest, panel)): return false
    await create_timer(.25).timeout
    if latest.visible or find_text(panel, "今天走到第 11 扇窗啦。").get_global_rect().end.y > 300: return false
    print("HISTORY preserved anchor after eviction and jumped to latest")
    for action in ["escape", "outside"]:
        if not scene.ProbeHistory(action, Vector2i.ZERO): return false
        await create_timer(.15).timeout
        if panel.visible or not prompt.visible or not scene.ProbeHistory("header", center(toggle, reply)): return false
        await create_timer(.15).timeout
        if not panel.visible: return false
    if not scene.ProbeHistory("header", center(find_text(reply, "回复 ›"), reply)): return false
    await create_timer(.3).timeout
    if panel.visible or not editor.visible or not editor.find_children("*","LineEdit",true,false)[0].has_focus(): return false
    if not scene.ProbeHistory("clear", Vector2i.ZERO): return false
    await create_timer(.2).timeout
    if not scene.ProbeHistory("header", center(toggle, reply)): return false
    await create_timer(.2).timeout
    return panel.visible and find_text(panel, "暂无聊天记录").visible and not find_text(panel, "你")

func feedback(scene, popup, windows):
    var behavior = popup.get_item_submenu_node(popup.get_item_index(61))
    if behavior.is_item_checked(behavior.get_item_index(30)): behavior.id_pressed.emit(30)
    if not scene.ProbeFeedback("enable", "", "", 0, 0): return false
    await create_timer(.5).timeout
    var menu = popup.get_item_submenu_node(popup.get_item_index(60))
    var preview = menu.get_item_submenu_node(menu.get_item_index(35))
    preview.about_to_popup.emit()
    for i in range(3):
        if preview.is_item_disabled(i) or preview.get_item_text(i) != ["挥手","深呼吸 · 三轮","点头致意"][i]: return false
    var invalid = "这个有点难呀，换个小花样好不好？"
    var cases = [
        ["auto", "定时观察。", "[SILENT]", "", 0, 0],
        ["send", "跳一下", "还不会跳呢。", "还不会跳呢。", 2, 2],
        ["send", "跳一下", "还不会呢。[ACT:sit][ACT:jump][FEEL:Joy][VIBE:Play]", "还不会呢。", 2, 2],
        ["send", "跳一下", "[ACT:jump]", invalid, 0, 1],
        ["send", "飞一下", "得有落脚的地方呀。", "得有落脚的地方呀。", 2, 2],
        ["send", "飞一下", "原地飞还不会。[ACT:fly][ACT:wave]", "原地飞还不会。", 2, 2],
        ["send", "飞一下", "[ACT:fly]", invalid, 0, 1],
        ["send", "飞一下", "不完整[ACT:fly", "刚才那句回话没传好，再试试吧。", 0, 1],
        ["send", "飞一下", "[ACT:tug_cursor]", invalid, 0, 1],
        ["defer", "跳一下", "", "让你久等啦，晚点再聊聊好吗？", 0, 1],
        ["defer", "飞一下", "", "", 0, 1],
        ["send", "去右下角坐好", "这就去。[ACT:lower_right][ACT:sit]", "这就去。", 2, 2]
    ]
    for i in range(cases.size()):
        var c = cases[i]
        var start = Time.get_ticks_msec()
        if not scene.ProbeFeedback(c[0], c[1], c[2], 0, 0): return false
        while not scene.ProbeFeedback("sent", "", "", 0, 0):
            if Time.get_ticks_msec() - start > 3000: return false
            await process_frame
        print("FEEDBACK phase=request-",i," ms=",Time.get_ticks_msec()-start," result=matched")
        if c[0] == "defer":
            if c[3] == "":
                # Revoke and restore permission before the late response arrives.
                behavior.id_pressed.emit(10)
                behavior.id_pressed.emit(10)
            elif not scene.ProbeFeedback("timeout", "", "", 0, 0): return false
        var motion = "sit" if i == cases.size() - 1 else ""
        while not scene.ProbeFeedback("done", motion, "", c[4], c[5]):
            if Time.get_ticks_msec() - start > 5000: return false
            await process_frame
        if c[0] == "defer" and not scene.ProbeFeedback("release", "", "", 0, 0): return false
        await create_timer(.25).timeout
        if not scene.ProbeFeedback("done", motion, "", c[4], c[5]): return false
        var w = windows[0]
        if c[3] == "":
            if w.visible: return false
        else:
            var title = "本地提示" if c[4] == 0 else "Liora"
            if not w.visible or not find_text(w, title) or not find_text(w, c[3]): return false
            render(w, "feedback-" + str(i))
        print("FEEDBACK phase=response-",i," ms=",Time.get_ticks_msec()-start," result=verified")
    return true

func intent(scene, popup):
    var behavior = popup.get_item_submenu_node(popup.get_item_index(61))
    if not behavior.is_item_checked(behavior.get_item_index(30)): behavior.id_pressed.emit(30)
    if scene.ProbeIntent("enable", "", "") != "ready": return false
    await create_timer(.6).timeout
    for turn in [["SelfPlay", "一边玩去，我要工作了", "好呀。[ACT:lower_right][ACT:sit][ACT:play_console][VIBE:SelfPlay]"],
            ["Read", "我在工作", "我在这儿陪着你。[ACT:read_book][VIBE:Focus]"],
            ["StayNear", "能过来陪陪我吗", "我来啦。[VIBE:StayNear]"],
            ["Focus", "安静一会儿", "[SILENT][VIBE:Focus]"],
            ["Cancel", "忙完啦，随你玩吧", "好呀！[VIBE:Cancel]"],
            ["Work", "陪我一起赶稿吧", "一起加油。[VIBE:Work]"]]:
        if scene.ProbeIntent("send", turn[1], turn[2]) != "waiting": return false
        var start = Time.get_ticks_msec()
        var captured = false
        while true:
            await process_frame
            var result = scene.ProbeIntent(turn[0], "", "")
            if result == "failed" or Time.get_ticks_msec() - start > 22000:
                print("INTENT failed ", turn[0], " ", result)
                return false
            if result == "capture" and not captured:
                render(root, "intent-" + turn[0])
                captured = true
            if result == "done": break
        if turn[0] in ["SelfPlay", "Read"] and not captured: return false
        print("INTENT confirmed ", turn[0], " ms=", Time.get_ticks_msec()-start)
    render(root, "intent-Work")
    for i in 2:
        behavior.id_pressed.emit(36)
        await create_timer(.35).timeout
        if scene.ProbeIntent("stop", "", "") != "done": return false
    return scene.ProbeRequests() == 6

func daily(scene, popup, bubble):
    var behavior = popup.get_item_submenu_node(popup.get_item_index(61))
    if behavior.is_item_checked(behavior.get_item_index(30)): behavior.id_pressed.emit(30)
    if scene.ProbeDaily("enable", "", "") != "ready": return false
    await create_timer(.6).timeout
    for pair in [["伸个懒腰","stretch_up"], ["喝口奶茶","drink_milk_tea"],
            ["去右下角坐好，晃晃脚","lower_right,sit,seat_swing"], ["坐着看书","read_book"],
            ["坐着喝奶茶","unavailable"], ["陪我工作一会儿","work_brief"]]:
        if scene.ProbeDaily("send", pair[0], pair[1]) != "waiting": return false
        var start = Time.get_ticks_msec()
        var captured = false
        while true:
            await process_frame
            var result = scene.ProbeDaily("poll", "", "")
            if result == "failed" or Time.get_ticks_msec() - start > 24000:
                print("DAILY failed ", pair[1], " ", result)
                return false
            if result == "done": break
            if not captured and result == pair[1].split(",")[-1]:
                render(root, "daily-" + result)
                captured = true
        if pair[1] == "unavailable":
            if not bubble.visible or not find_text(bubble, "坐着先歇会儿。"): return false
        elif not captured: return false
        print("DAILY confirmed ", pair[1], " ms=", Time.get_ticks_msec()-start)
    return scene.ProbeRequests() == 6

func run():
    var scene = load("res://scenes/Main.tscn").instantiate()
    root.add_child(scene)
    var tray = scene.find_children("*", "StatusIndicator",true,false)[0]
    var popup = tray.get_node(tray.menu)
    var companion = popup.get_item_submenu_node(popup.get_item_index(62))
    var args = OS.get_cmdline_user_args()
    var blocked = "push_window" if args.has("--test-denied") else "tug_cursor" if args.has("--test-denied-tug") else ""
    if args.has("--test-quiet"):
        var quiet_menu = popup.get_item_submenu_node(popup.get_item_index(61))
        quiet_menu.id_pressed.emit(36)
        if not quiet_menu.is_item_checked(quiet_menu.get_item_index(36)): quit(1); return
    var embodied = args.has("--test-embodied")
    if blocked != "" or args.has("--test-wave") or embodied:
        # Isolate model ordering from random autonomous choices in these longer cases.
        var behavior = popup.get_item_submenu_node(popup.get_item_index(61))
        if behavior.is_item_checked(behavior.get_item_index(30)): behavior.id_pressed.emit(30)
    var windows = scene.get_children().filter(func(w): return w is Window)
    print("AI child windows ",windows.size())
    if windows.size() != 5:
        quit(1)
        return
    if args.has("--test-intent"):
        var passed = await intent(scene, popup)
        print("INTENT integration=",passed)
        quit(0 if passed else 1)
        return
    if args.has("--test-daily"):
        var passed = await daily(scene, popup, windows[0])
        print("DAILY integration=",passed)
        quit(0 if passed else 1)
        return
    if args.has("--test-feedback"):
        var passed = await feedback(scene, popup, windows)
        print("FEEDBACK phase=finish result=", passed)
        quit(0 if passed else 1)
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
    var nickname_test = args.has("--test-nickname")
    var nickname = settings.find_children("*","LineEdit",true,false).filter(func(f): return f.placeholder_text == "留空使用 Liora")[0]
    if nickname_test:
        var preset = settings.find_children("*","OptionButton",true,false).filter(func(o): return o.is_visible_in_tree())[0]
        if nickname.text != "Liora": quit(1); return
        nickname.text = "小霜"
        nickname.text_changed.emit(nickname.text)
        preset.item_selected.emit(1)
        if nickname.text != "Liora": quit(1); return
        preset.item_selected.emit(0)
        if nickname.text != "小霜": quit(1); return
        await create_timer(.2).timeout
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
    if embodied:
        for label in ["发送过滤后的窗口标题与进程名","发送活动屏幕截图","分享心情、精力、最近互动类型与熟悉程度"]:
            if button(settings,label).button_pressed: quit(1); return
        button(settings,"分享心情、精力、最近互动类型与熟悉程度").button_pressed = true
    render(settings,"voice")
    button(settings,"保存设置").pressed.emit()
    await create_timer(.5).timeout
    if settings.visible or not windows[0].visible or not windows[0].unfocusable:
        print("AI settings or invite failed")
        quit(1)
        return
    if nickname_test and not find_text(windows[0], "小霜"): quit(1); return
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
    if embodied:
        if not scene.CheckDialogue("shake"): quit(1); return
        field.text = "别生气啦，去右下角坐下，我们放松一会儿吧。"
    var sent_text = field.text
    field.text_submitted.emit(field.text)
    await create_timer(1.3).timeout
    if embodied:
        if not scene.CheckDialogue("comfort") or scene.ProbeObservations() != 0:
            print("DIALOGUE comfort/move failed ",scene.get_meta("model_result","none"))
            quit(1); return
        print("DIALOGUE comfort, lower right, sit and relax passed")
    if blocked != "":
        if scene.get_meta("model_result","") != blocked + "/Denied" or scene.get_meta("life_play") != "None":
            quit(1); return
        print("AI denied unsafe sequence")
    if OS.get_cmdline_user_args().has("--test-wave"):
        if scene.has_meta("model_result"): quit(1); return
        await create_timer(2.0).timeout
        if scene.get_meta("model_result","") != "sit/Completed": quit(1); return
        print("AI wave then seated")
    var valid = true
    var heard = false
    for i in [0,1]:
        var w = windows[i]
        print("AI bubble ",i," ",w.visible," ",w.position," ",w.size," ",w.get_child(0).modulate.a)
        var outline = w.mouse_passthrough_polygon
        valid = valid and w.visible and w.unfocusable and outline.size() >= 32
        valid = valid and w.get_child(0).modulate.a > .99
        var labels = w.find_children("*","Label",true,false)
        if i == 0:
            valid = valid and labels.any(func(l): return l.text == ("小霜" if nickname_test else "Liora")) and labels.any(func(l): return l.text == "回复 ›")
        else:
            valid = valid and labels.size() == 1 and labels[0].text == sent_text
            valid = valid and w.size.x < windows[0].size.x
            valid = valid and abs(w.position.x + w.size.x - windows[0].position.x - windows[0].size.x) <= 1
            valid = valid and abs(w.position.y + w.size.y - windows[0].position.y) <= 1
        render(w,"chat"+str(i))
        for l in w.find_children("*","Label",true,false):
            print("AI label ",l.text," rect ", l.get_rect()," skipped ",l.lines_skipped)
            if "hidden" in l.text or "ACT" in l.text or l.lines_skipped != 0: valid = false
            if "窗台" in l.text and l.size.y > 20 and l.lines_skipped == 0: heard = true
    valid = valid and heard and not Rect2i(windows[0].position,windows[0].size).intersects(Rect2i(windows[1].position,windows[1].size))
    if nickname_test:
        var toggle = find_text(windows[0], "记录")
        if not scene.ProbeHistory("header", center(toggle, windows[0])): quit(1); return
        await create_timer(.25).timeout
        var review = scene.get_children().filter(func(w): return w is Window and w.title == "Liora · 聊天记录")[0]
        valid = valid and review.visible and find_text(review, "小霜") != null
        render(review, "nickname-history")
        companion.id_pressed.emit(40)
        await create_timer(.3).timeout
        button(settings,"龙娘人设").pressed.emit()
        await create_timer(.2).timeout
        valid = valid and nickname.text == "小霜" and scene.CheckDialogue("nickname")
        nickname.text = "雪团"
        nickname.text_changed.emit(nickname.text)
        button(settings,"保存设置").pressed.emit()
        await create_timer(.4).timeout
        valid = valid and find_text(windows[0], "雪团") != null
        if not scene.ProbeHistory("header", center(toggle, windows[0])): quit(1); return
        await create_timer(.25).timeout
        valid = valid and review.visible and find_text(review, "雪团") != null and find_text(review, sent_text) != null
        print("NICKNAME preset, save, rename, header, history and mock requests = ",valid)
        quit(0 if valid else 1)
        return
    if args.has("--test-history"):
        var passed = await check_history(scene, windows)
        print("HISTORY native panel, scroll, escape, outside and reply = ", passed)
        quit(0 if valid and passed else 1)
        return
    if args.has("--test-bubbles"):
        # Preserve the native windows' actual offsets in a single test image.
        var image = windows[0].get_texture().get_image()
        var question = windows[1].get_texture().get_image()
        var preview = Image.create(image.get_width(), image.get_height() + question.get_height(), false, image.get_format())
        preview.blit_rect(question, Rect2i(Vector2i.ZERO, question.get_size()), Vector2i(image.get_width() - question.get_width(), 0))
        preview.blit_rect(image, Rect2i(Vector2i.ZERO, image.get_size()), Vector2i(0, question.get_height()))
        preview.save_png("res://.godot/ai-test-pair.png")
        await create_timer(.5).timeout
        valid = valid and scene.ProbeBubbleTiming()
        print("AI hover, automatic line, fade and dismissal = ",valid)
        companion.id_pressed.emit(41)
        await create_timer(.25).timeout
        # Hold a mock request open, then replace it via the existing native editor.
        scene.ClickProbeBubble()
        await create_timer(.3).timeout
        if not editor.visible or not field.has_focus() or not scene.CheckSharing("defer"):
            quit(1); return
        field.text = sent_text.repeat(12)
        button(editor, "发送").pressed.emit()
        await create_timer(.45).timeout
        var reply = windows[0]
        var prompt = windows[1]
        var body = reply.find_children("*", "Label", true, false)[0]
        var prompt_text = prompt.find_children("*", "Label", true, false)[0]
        valid = valid and scene.CheckSharing("polishing") and reply.visible and prompt.visible
        valid = valid and prompt_text.text == sent_text.repeat(12) and prompt_text.clip_text
        valid = valid and prompt.size.x <= ceil(250 * prompt.content_scale_factor) and body.text == ""
        render(reply,"waiting")
        render(prompt,"long-prompt")
        print("AI waiting and compact prompt = ",valid)
        scene.ClickProbeBubble()
        await create_timer(.3).timeout
        if not editor.visible or not field.has_focus(): quit(1); return
        field.text = sent_text.left(2)
        field.text_submitted.emit(field.text)
        await create_timer(.5).timeout
        # The fixture answers this turn with SILENT. The late reply must stay hidden.
        if not scene.CheckSharing("resume"): quit(1); return
        await create_timer(.3).timeout
        valid = valid and not reply.visible and not prompt.visible and not editor.visible
        print("AI replacement, silent and late response = ",valid)
        quit(0 if valid else 1)
        return
    if embodied:
        for stage in ["late","waiting","replace","release","clean"]:
            if not scene.CheckDialogue(stage):
                print("DIALOGUE failed at ",stage)
                quit(1); return
            await create_timer(.65 if stage=="late" else .25).timeout
        print("DIALOGUE delayed reply discarded")
        companion.id_pressed.emit(40)
        await create_timer(.3).timeout
        if not button(settings,"分享心情、精力、最近互动类型与熟悉程度").button_pressed: quit(1); return
        button(settings,"启用 AI 陪伴").button_pressed = false
        button(settings,"保存设置").pressed.emit()
        await create_timer(.2).timeout
        var calls = scene.ProbeRequests()
        companion.id_pressed.emit(40)
        await create_timer(.25).timeout
        button(settings,"获取模型").pressed.emit()
        button(settings,"根据人设生成行为权重").pressed.emit()
        button(settings,"立即观察发言一次").pressed.emit()
        if not scene.CheckDialogue("off"): quit(1); return
        await create_timer(.65).timeout
        valid = valid and scene.ProbeRequests()==calls and scene.ProbeObservations()==0
        print("DIALOGUE disabled zero new requests and no capture = ",valid)
        quit(0 if valid else 1)
        return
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

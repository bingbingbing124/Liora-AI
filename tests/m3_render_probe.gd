# Opt-in GL validation only. Read the test viewport, never the desktop.
extends SceneTree

var frame := 0
var samples := [60, 70, 82, 92, 150, 164, 201, 1280, 448, 491, 566, 653, 700, 750, 833, 1098]
var sheet = Image.create_empty(1680, 1680, false, Image.FORMAT_RGBA8)
var bad := false

func _initialize():
    if DisplayServer.get_name() == "headless" or not OS.get_cmdline_user_args().has("--smoke-m3"):
        quit(1)
        return
    sheet.fill(Color("677287"))
    call_deferred("start")

func start():
    root.add_child(load("res://scenes/Main.tscn").instantiate())
    RenderingServer.frame_post_draw.connect(capture)

func capture():
    frame += 1
    var index = samples.find(frame)
    if index == -1: return
    var img = root.get_texture().get_image()
    img.convert(Image.FORMAT_RGBA8)
    if img.get_width() != 420: img.resize(420,420,Image.INTERPOLATE_BILINEAR)
    if frame == 491:
        if img.get_used_rect().has_area():
            print("Pixels visible during duck ", img.get_used_rect())
            bad = true
    if frame == 448 or frame == 566:
        var torso = 0
        var fingers = [0,0]
        var face = 0
        for y in range(50,375):
            for x in range(100,320):
                var alpha = img.get_pixel(x,y).a
                if alpha < .35: continue
                if y > 162: torso += 1
                if y in range(128,154) and abs(x-210)>17: fingers[int(x>210)] += 1
                if y < 126: face += 1
        print("M3 GL ",frame," pixels: head=", face, " hands=", fingers, " behind=", torso)
        if face < 200 or fingers.min() < 8 or torso > 3: bad = true
    sheet.blend_rect(img,Rect2i(0,0,420,420),Vector2i(420*(index%4),420*(index/4)))
    if frame == samples.max():
        sheet.save_png("res://.godot/m3-render.png")
        if bad:
            push_error("GL depth cutout or front hand visibility failed")
            quit(1)

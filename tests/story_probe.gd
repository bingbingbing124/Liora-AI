extends SceneTree

var scene
var sheet
var frames = [110,300,545,870,1310,1430,1660,1740,1830,1880,1940,2060,2240,2340]

func _initialize():
    if not OS.get_cmdline_user_args().has("--smoke-story=all"):
        quit(1)
        return
    call_deferred("start")

func start():
    scene = load("res://scenes/Main.tscn").instantiate()
    root.add_child(scene)
    if DisplayServer.get_name() == "headless": return
    sheet = Image.create_empty(420*7,840,false,Image.FORMAT_RGBA8)
    sheet.fill(Color("677287"))
    RenderingServer.frame_post_draw.connect(capture)

func capture():
    var i = frames.find(scene.get_meta("story_frame",-1))
    if i < 0: return
    var img = root.get_texture().get_image()
    img.convert(Image.FORMAT_RGBA8)
    if img.get_width() != 420: img.resize(420,420)
    sheet.blend_rect(img,Rect2i(0,0,420,420),Vector2i(420*(i%7),420*(i/7)))
    if i == frames.size()-1:
        if sheet.save_png("res://.godot/stories.png") != OK: quit(1)

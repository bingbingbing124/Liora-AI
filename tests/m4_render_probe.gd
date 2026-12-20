# Only the pet test viewport. Never capture any desktop pixels.
extends SceneTree
var scene
var sheet = Image.create_empty(1260, 1260, false, Image.FORMAT_RGBA8)
var samples := [84,112,162,438,508,687,785,823,883,1048,1180,1500,1740,1810,2980,2120]

func _initialize():
    if DisplayServer.get_name() == "headless" or not OS.get_cmdline_user_args().has("--smoke-m4"):
        quit(1)
        return
    call_deferred("setup")

func setup():
    scene = load("res://scenes/Main.tscn").instantiate()
    root.add_child(scene)
    sheet.fill(Color("77839a"))
    RenderingServer.frame_post_draw.connect(sample)

func sample():
    var i = samples.find(scene.get_meta("test_frame", -1))
    if i < 0: return
    var img = root.get_texture().get_image()
    img.convert(Image.FORMAT_RGBA8)
    img.resize(315,315,Image.INTERPOLATE_BILINEAR)
    var at = Vector2i(315*(i%4),315*(i/4))
    if i >= 11 and i <= 14:
        var floor_y = at.y + roundi((210 + scene.get_meta("test_floor")) * .75)
        sheet.fill_rect(Rect2i(at.x,floor_y,315,at.y+315-floor_y), Color("303645"))
    if scene.get_meta("test_engaged"):
        var p = at + Vector2i((scene.get_meta("test_contact") + Vector2(210,210)) * .75)
        if scene.get_meta("test_push"):
            sheet.fill_rect(Rect2i(p.x, at.y, 2, 315), Color("303645"))
        else:
            sheet.fill_rect(Rect2i(p-Vector2i(3,3),Vector2i(7,7)), Color("ffc840"))
    sheet.blend_rect(img,Rect2i(0,0,315,315),at)
    if scene.get_meta("test_frame", -1)==samples.max(): sheet.save_png("res://.godot/m4-poses.png")

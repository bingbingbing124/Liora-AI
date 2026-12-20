# Pose gallery: one strip per motion, saved as .godot/gallery-<name>.png.
# Reads only this test viewport, never the desktop.
#   godot --fixed-fps 60 --script tests/pose_gallery.gd -- --pose-gallery
extends SceneTree

var scene
var groups := {}   # name -> Array[Image]
var order := []

func _initialize():
	if DisplayServer.get_name() == "headless" or not OS.get_cmdline_user_args().has("--pose-gallery"):
		push_error("Run with a display: --script tests/pose_gallery.gd -- --pose-gallery")
		quit(1)
		return
	call_deferred("start")

func start():
	scene = load("res://scenes/Main.tscn").instantiate()
	root.add_child(scene)
	RenderingServer.frame_post_draw.connect(capture)

func capture():
	if scene.get_meta("gallery_done", false):
		RenderingServer.frame_post_draw.disconnect(capture)
		save()
		quit()
		return
	var shot = scene.get_meta("gallery_shot", "")
	if shot == "": return
	var img = root.get_texture().get_image()
	img.convert(Image.FORMAT_RGBA8)
	if img.get_width() != 420: img.resize(420, 420, Image.INTERPOLATE_BILINEAR)
	if not groups.has(shot):
		groups[shot] = []
		order.append(shot)
	groups[shot].append(img)

func save():
	for name in order:
		var shots = groups[name]
		var sheet = Image.create_empty(420 * shots.size(), 420, false, Image.FORMAT_RGBA8)
		sheet.fill(Color("677287"))
		for i in shots.size():
			sheet.blend_rect(shots[i], Rect2i(0, 0, 420, 420), Vector2i(420 * i, 0))
		sheet.save_png("res://.godot/gallery-%s.png" % name)
	print("GALLERY saved ", order)

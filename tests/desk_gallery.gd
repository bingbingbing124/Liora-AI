# Render the synthetic test scene only. Capture the application viewport.
extends SceneTree

var scene
const FOLDER := "res://.godot/desk-gallery"

func _initialize():
	if DisplayServer.get_name() == "headless" or not OS.get_cmdline_user_args().has("--desk-gallery"):
		quit(1)
		return
	DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(FOLDER))
	call_deferred("start")

func start():
	scene = load("res://scenes/Main.tscn").instantiate()
	root.add_child(scene)
	RenderingServer.frame_post_draw.connect(capture)

func capture():
	var frame := int(scene.get_meta("desk_frame", -1))
	if frame >= 0 and frame % 3 == 0:
		var img := root.get_texture().get_image()
		img.convert(Image.FORMAT_RGBA8)
		var path := "%s/%05d-%s.png" % [FOLDER, frame, scene.get_meta("desk_name")]
		if img.save_png(path) != OK:
			quit(1)
			return
	if scene.get_meta("gallery_done", false):
		RenderingServer.frame_post_draw.disconnect(capture)
		quit()

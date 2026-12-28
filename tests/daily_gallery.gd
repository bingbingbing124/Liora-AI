# Synthetic viewport only. Use --pose-gallery --daily-preview [--baseline].
extends SceneTree

var scene
var folder: String
var rig: Skeleton3D
var links := PackedInt32Array()
var metrics: FileAccess

func _initialize():
	var flags := OS.get_cmdline_user_args()
	if DisplayServer.get_name() == "headless" or not flags.has("--pose-gallery") or not flags.has("--daily-preview"):
		quit(1)
		return
	folder = ("res://.godot/props-" if flags.has("--daily-start-4a") else "res://.godot/daily-") + ("before" if flags.has("--baseline") else "after")
	DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(folder))
	call_deferred("start")

func start():
	scene = load("res://scenes/Main.tscn").instantiate()
	root.add_child(scene)
	rig = scene.find_children("*", "Skeleton3D", true, false)[0]
	var profile = JSON.parse_string(FileAccess.get_file_as_string("res://config/rig_profile.json"))
	for key in [profile.bones.hips, profile.chains.footL[2], profile.chains.footR[2],
			profile.bones.toesL, profile.bones.toesR, profile.bones.head,
			profile.chains.handL[2], profile.chains.handR[2], profile.chains.tail[-1]]:
		links.append(rig.find_bone(key))
	metrics = FileAccess.open(folder + "/positions.csv", FileAccess.WRITE)
	metrics.store_line("frame,hips,ankleL,ankleR,toesL,toesR,head,handL,handR,tail")
	rig.skeleton_updated.connect(measure)
	RenderingServer.frame_post_draw.connect(capture)

func measure():
	var n := int(scene.get_meta("daily_frame", -1))
	if n < 0: return
	var row := PackedStringArray([str(n)])
	for bone in links:
		var p := rig.to_global(rig.get_bone_global_pose(bone).origin)
		if not p.is_finite():
			quit(1)
			return
		row.append("%.4f %.4f %.4f" % [p.x, p.y, p.z])
	metrics.store_csv_line(row)

func capture():
	var frame := int(scene.get_meta("daily_frame", -1))
	if frame < 0: return
	var view := int(scene.get_meta("daily_view"))
	if frame % 4 == 0 or view != 0:
		var img := root.get_texture().get_image()
		img.convert(Image.FORMAT_RGBA8)
		if img.get_width() != 420: img.resize(420, 420, Image.INTERPOLATE_LANCZOS)
		var path := "%s/%s-%d-%04d.png" % [folder, scene.get_meta("daily_name"), view, frame]
		if img.save_png(path) != OK:
			quit(1)
			return
	if scene.get_meta("gallery_done", false):
		rig.skeleton_updated.disconnect(measure)
		metrics.close()
		RenderingServer.frame_post_draw.disconnect(capture)
		quit()

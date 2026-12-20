# Use the default 2× preset and --fixed-fps 60 --script tests/liora_render.gd -- --pose-gallery [output directory]
extends SceneTree

func _initialize():
	if DisplayServer.get_name() == "headless" or not OS.get_cmdline_user_args().has("--pose-gallery"):
		quit(1)
		return
	call_deferred("start")

func shot():
	for i in 4: await RenderingServer.frame_post_draw
	return root.get_texture().get_image()

func save(image: Image, path: String):
	# GL resolves MSAA against transparent black. PNG expects straight alpha.
	var rect = image.get_used_rect()
	for y in range(rect.position.y, rect.end.y):
		for x in range(rect.position.x, rect.end.x):
			var c = image.get_pixel(x, y)
			if c.a > 0 and c.a < 1:
				image.set_pixel(x, y, Color(c.r / c.a, c.g / c.a, c.b / c.a, c.a))
	return image.save_png(path)

func hits(camera: Camera3D, pixel: Vector2):
	var origin = camera.project_ray_origin(pixel)
	var query = PhysicsRayQueryParameters3D.create(origin, origin + camera.project_ray_normal(pixel) * 1800, 1)
	query.collide_with_areas = true
	return not camera.get_world_3d().direct_space_state.intersect_ray(query).is_empty()

func start():
	var scene = load("res://scenes/Main.tscn").instantiate()
	root.add_child(scene)
	for i in 60: await RenderingServer.frame_post_draw
	var camera = root.get_camera_3d()
	var sub = scene.get_node("PetRender")
	var display = scene.get_node("PetDisplay")
	var pivot = scene.get_node("PetPivot")
	var center = Vector2(root.size) / 2
	if (not root.disable_3d or not sub.transparent_bg or sub.msaa_3d != Viewport.MSAA_8X
			or sub.size != 2 * root.size or display.size != Vector2(root.size)
			or not hits(camera, center) or hits(camera, Vector2(10, 10))):
		push_error("Invalid 2x viewport or Layer 1 hit test")
		quit(1)
		return
	scene.process_mode = Node.PROCESS_MODE_DISABLED
	var overrides = []
	var details = []
	var ink
	var zones = {}
	for mesh in pivot.find_children("*", "MeshInstance3D", true, false):
		for i in mesh.mesh.get_surface_count():
			var mat = mesh.get_surface_override_material(i)
			if mesh.name == "Ink": ink = mesh
			if mat is ShaderMaterial:
				var bias = mat.get_shader_parameter("detail_bias")
				zones[mesh.mesh.surface_get_material(i).resource_name] = bias
				if bias > 0: details.append(mat)
			overrides.append([mesh, i, mat])
	if (not ink or ink.visible or details.size() != 14 or not is_equal_approx(zones.Silver, 0.8)
			or zones.Complexion != 0 or zones.Iris != 0):
		push_error("Check detail zones and Ink preset")
		quit(1)
		return
	var b = await shot()
	var high = sub.get_texture().get_image()
	print("Render ", high.get_size(), " at 8x MSAA -> ", b.get_size(), " zones ", zones)
	# Compare the complete premultiplied RGBA output to a 2x2 box resolve.
	var levels = {}
	for y in high.get_height():
		for x in high.get_width(): levels[high.get_pixel(x, y).a8] = true
	print("MSAA coverage ", levels.keys())
	high.resize(b.get_width(), b.get_height(), Image.INTERPOLATE_BILINEAR)
	var delta = b.compute_image_metrics(high, false)
	print("Resolve delta ", delta)
	var old_size = camera.size
	camera.size = old_size * 270.0 / 330.0
	var c = await shot()
	camera.size = old_size
	display.hide()
	root.disable_3d = false
	for mat in details: mat.set_shader_parameter("detail_bias", 0.4)
	var a = await shot()
	print("A/B/C ", a.get_used_rect(), b.get_used_rect(), c.get_used_rect())
	for mat in details: mat.set_shader_parameter("detail_bias", 0.0)
	for s in overrides:
		if s[2] is ShaderMaterial: s[2].set_shader_parameter("color_grade", false)
	var neutral = await shot()
	for s in overrides: s[0].set_surface_override_material(s[1], null)
	var original = await shot()
	for s in overrides: s[0].set_surface_override_material(s[1], s[2])
	for mat in details: mat.set_shader_parameter("detail_bias", 0.8)
	for s in overrides:
		if s[2] is ShaderMaterial: s[2].set_shader_parameter("color_grade", true)
	root.disable_3d = true
	display.show()
	var again = await shot()
	var repeat_delta = b.compute_image_metrics(again, false)
	print("Repeat ", repeat_delta)
	if (levels.size() < 9 or delta.max > 1 or original.get_data() != neutral.get_data() or repeat_delta.max > 1
			or a.get_used_rect().get_center().distance_to(b.get_used_rect().get_center()) > 1
			or abs(b.get_used_rect().size.y - 270 * root.size.y / 420.0) > 2
			or abs(c.get_used_rect().size.y - 330 * root.size.y / 420.0) > 2):
		push_error("Check resolve, pose, alignment and scale")
		quit(1)
		return
	var args = OS.get_cmdline_user_args()
	if args.size() == 2:
		for pair in [["A-1x-4MSAA-270", a], ["B-2x-8MSAA-270", b], ["C-2x-8MSAA-330", c]]:
			if save(pair[1], args[1].path_join(pair[0] + ".png")) != OK:
				push_error("Failed to write " + pair[0])
				quit(1)
				return
	print("Liora 2x, material isolation, ray and pose stability passed")
	quit()

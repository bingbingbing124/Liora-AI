extends SceneTree
var scene
var rig
var ids = {}
var shots = [5,50,90,159,176,205,214,255,340,459,578,580,581,819,821,1059,1070,1095,1115,1166,1200,1270,1410,1495]
var sheet
var peak_wave = 0.0
var peak_bow = 0.0
var seam = 0.0
var breath_range = 0.0
var first_chest
var last
var baseline = {}

func _initialize():
    if not OS.get_cmdline_user_args().has("--smoke-actions"):
        quit(1)
        return
    call_deferred("start")

func start():
    var profile = JSON.parse_string(FileAccess.get_file_as_string("res://config/rig_profile.json"))
    scene = load("res://scenes/Main.tscn").instantiate()
    root.add_child(scene)
    rig = scene.find_children("*","Skeleton3D",true,false)[0]
    ids.head = rig.find_bone(profile.bones.head)
    ids.chest = rig.find_bone(profile.bones.chest)
    for role in ["handL","handR"]:
        ids[role] = rig.find_bone(profile.chains[role][0])
    rig.get_node("PetPoseModifier").modification_processed.connect(measure)
    if DisplayServer.get_name() != "headless":
        sheet = Image.create_empty(1680,2520,false,Image.FORMAT_RGBA8)
        sheet.fill(Color("677287"))
        RenderingServer.frame_post_draw.connect(capture)
        var angle = float(OS.get_environment("LIORA_PROBE_VIEW"))
        if angle != 0:
            # Keep the orthographic desktop camera aligned with picking and IK.
            var camera = scene.find_children("*","Camera3D",true,false)[0].duplicate()
            camera.current = false
            scene.add_child(camera)
            camera.position = Vector3(0,0,800).rotated(Vector3.UP,deg_to_rad(angle))
            camera.rotation.y = deg_to_rad(angle)
            RenderingServer.viewport_attach_camera(scene.get_node("PetRender").get_viewport_rid(),camera.get_camera_rid())

func measure():
    var f = scene.get_meta("action_frame",-1)
    if f == 4 or f == 1069:
        for key in ids: baseline[key] = rig.get_bone_global_pose(ids[key]).basis.get_rotation_quaternion()
    if f >= 20 and f <= 150:
        for key in ["handL","handR"]:
            peak_wave = max(peak_wave,baseline[key].angle_to(rig.get_bone_global_pose(ids[key]).basis.get_rotation_quaternion()))
    if f >= 1080 and f <= 1160:
        peak_bow = max(peak_bow,baseline.head.angle_to(rig.get_bone_global_pose(ids.head).basis.get_rotation_quaternion()))
    var chest = rig.get_bone_pose_rotation(ids.chest)
    if f == 370: first_chest = chest
    if f > 370 and f < 570: breath_range = max(breath_range,first_chest.angle_to(chest))
    if f in [578,579,580,581,818,819,820,821]: seam = max(seam,last.angle_to(chest))
    last = chest
    if f == 1490:
        print("ACTION BONES wave=",peak_wave," bow=",peak_bow," seam=",seam," breath=",breath_range)
        if peak_wave < .25 or peak_bow < .22 or seam > .04 or breath_range < .001:
            push_error("Unexpected gesture range or loop seam")
            quit(1)

func capture():
    var i = shots.find(scene.get_meta("action_frame",-1))
    if i < 0: return
    var img = root.get_texture().get_image()
    img.convert(Image.FORMAT_RGBA8)
    if img.get_width()!=420: img.resize(420,420)
    sheet.blend_rect(img,Rect2i(0,0,420,420),Vector2i(420*(i%4),420*(i/4)))
    if i == shots.size()-1:
        var angle = int(OS.get_environment("LIORA_PROBE_VIEW"))
        if sheet.save_png("res://.godot/actions-%d.png" % angle) != OK: quit(1)

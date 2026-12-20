extends SceneTree
var scene
var rig
var profile
var frames = 0
var ids = {}
var meshes = []
var fail = false

func _initialize():
    if not OS.get_cmdline_user_args().has("--smoke-m4"):
        quit(1)
        return
    call_deferred("start")

func start():
    profile = JSON.parse_string(FileAccess.get_file_as_string("res://config/rig_profile.json"))
    scene = load("res://scenes/Main.tscn").instantiate()
    root.add_child(scene)
    rig = scene.find_children("*","Skeleton3D",true,false)[0]
    for role in profile.bones:
        var bone = profile.bones[role]
        if bone: ids[role] = rig.find_bone(bone)
    for role in profile.chains:
        for i in profile.chains[role].size():
            ids[role+str(i)] = rig.find_bone(profile.chains[role][i])
    for obj in scene.find_children("*", "MeshInstance3D",true,false):
        if not obj.skin: continue
        var binds = []
        for i in obj.skin.get_bind_count():
            binds.append(rig.find_bone(obj.skin.get_bind_name(i)))
        for s in obj.mesh.get_surface_count():
            var a = obj.mesh.surface_get_arrays(s)
            meshes.append([binds,a[Mesh.ARRAY_VERTEX],a[Mesh.ARRAY_BONES],a[Mesh.ARRAY_WEIGHTS]])
    rig.get_node("PetPoseModifier").modification_processed.connect(measure)

func point(role): return rig.global_transform * rig.get_bone_global_pose(ids[role]).origin
func measure():
    var f = scene.get_meta("test_frame", -1)
    if f not in [1500,1670,1695,1740,1810,1867,1910,1940]: return
    var floor_y = scene.get_meta("test_floor")
    var scale = rig.global_basis.get_scale().y * 1.8568783 / 270.0
    var transforms = []
    var lows = {}
    for i in rig.get_bone_count():
        transforms.append(rig.global_transform*rig.get_bone_global_pose(i)*rig.get_bone_global_rest(i).affine_inverse())
    for group in meshes:
        var binds = group[0]
        var v = group[1]
        var js = group[2]
        var ws = group[3]
        for i in v.size():
            var y = 0.0
            var k = 0
            var weight = 0.0
            for j in 4:
                var w = ws[4*i+j]
                if w <= 0: continue
                var bone = binds[js[4*i+j]]
                y += (transforms[bone] * v[i]).y * w
                if w > weight:
                    k = bone
                    weight = w
            lows[k] = min(lows.get(k, INF), y+floor_y)
    var minimum = lows.values().min()
    var part = rig.get_bone_name(lows.find_key(minimum))
    print("SLEEP ",f," min vertex above platform=",minimum," bone=",part)
    if f in [1740,1810]:
        var hip_above = (point("hips").y + floor_y) / scale
        var body_min = min(lows[ids.hips], lows[ids.handR0], lows[ids.handR1], lows[ids.chest])
        print("SLEEP hip above floor=",hip_above," supporting skin clearance=",body_min)
        if abs(minimum) > .6 * scale or abs(body_min) > .4 * scale or hip_above > 31 or hip_above < 28: fail = true
        var hip_down = -(rig.global_basis*rig.get_bone_global_pose(ids.hips).basis.y).normalized()
        for side in ["L","R"]:
            var thigh = point("foot"+side+"1") - point("foot"+side+"0")
            var calf = point("foot"+side+"2") - point("foot"+side+"1")
            var a = rad_to_deg(hip_down.angle_to(thigh))
            var b = rad_to_deg(thigh.angle_to(calf))
            var palm = point("middle"+side+"0")
            var head = point("head")
            var gap = Vector2(palm.x-head.x,palm.y-head.y)/scale
            print("SLEEP ",side," thigh=",a," knee=",b," palm delta=",gap)
            # Curled up on her side: knees drawn to the chest (upper leg 118°, lower
            # 108°) and heels tucked (knee 118-125°), hands kept beside the face.
            if a < 100 or a > 125 or b < 110 or b > 130 or abs(gap.x) > 10 or gap.y > -7 or gap.y < -30: fail = true
    if f == 1500:
        if abs(point("hips").y + floor_y - 16.2 * scale) > .1 or point("footL2").y + floor_y >= -50: fail = true
    frames += 1
    if f == 1940 and (fail or frames < 8): quit(1)

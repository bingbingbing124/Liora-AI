extends SceneTree
var rig: Skeleton3D
var tick := 0
var cloth := []
var front := []
var tip: int
var tail_root: int
var hip: int
var tip_length: float
var rest_max := 0.0
var seam_delta := 0.0
var x_values := []
var sit_values := []
var pitches := []
var peak := -INF
var lowest := INF
var root_x := 0.0
func _initialize(): call_deferred("start")
func start():
    if DisplayServer.get_name() != "headless" or not OS.get_cmdline_user_args().has("--smoke-calibration"):
        quit(1)
        return
    var data = JSON.parse_string(FileAccess.get_file_as_string("res://config/rig_profile.json"))
    var scene = load("res://scenes/Main.tscn").instantiate()
    root.add_child(scene)
    rig = scene.find_children("*", "Skeleton3D", true, false)[0]
    hip=rig.find_bone(data.bones.hips)
    tip=rig.find_bone(data.chains.tail[-1])
    tail_root=rig.find_bone(data.chains.tail[0])
    tip_length=data.tipLengths.tail
    for key in data.chains:
        if key.begins_with("skirt"):
            for name in data.chains[key]: cloth.append(rig.find_bone(name))
        if key.begins_with("skirtFront"): front.append(rig.find_bone(data.chains[key][0]))
    rig.get_node("PetPoseModifier").modification_processed.connect(measure)
func measure():
    tick += 1
    var base = rig.get_bone_global_pose(tail_root).origin
    var point = rig.get_bone_global_pose(tip)*Vector3(0,tip_length,0)
    var x=(point - base).x * rig.global_basis.get_scale().x
    root_x = max(root_x,abs((base-rig.get_bone_global_pose(hip).origin).x))
    if tick <= 1199 or tick >= 2450:
        for i in cloth:
            var d=rig.get_bone_rest(i).basis.inverse()*rig.get_bone_pose(i).basis
            rest_max=max(rest_max,rad_to_deg(d.get_euler().length()))
    for i in front:
        var axis=rig.get_bone_pose(i).basis.y
        var angle=rad_to_deg(atan2(axis.z,-axis.y))
        seam_delta=max(seam_delta,rig.get_bone_pose(i).origin.distance_to(rig.get_bone_rest(i).origin))
        if tick>=1202 and tick<=2410: peak=max(peak,angle)
        if tick>=1240 and tick<=2399: pitches.append(angle)
        if tick<=1199: lowest=min(lowest,angle)
    if tick>=45 and tick<1197: x_values.append(x)
    if tick>=1245 and tick<2397: sit_values.append(x)
    if tick==2465:
        print("Idle rotation error (deg)=",rest_max," front pitch=",lowest," waist offset=",seam_delta," seated=",[pitches.min(),pitches.max()]," sit peak=",peak)
        print("Tail root X=",root_x)
        for values in [x_values,sit_values]:
            var avg=values.reduce(func(a,b):return a+b,0.0)/values.size()
            print("Tail tip X(px) min/mean/max=",[values.min(),avg,values.max()])
            if values.min()>-20 or values.max()<20 or abs(avg)>12: fail("Tail center or swing")
        if rest_max>.001 or seam_delta>.00001 or peak>85.01 or pitches.min()<45 or root_x>.0001: fail("Rest or seated limit")
func fail(message):
    push_error(message)
    quit(1)

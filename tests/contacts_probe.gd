# Independent measurements on the actual post-modifier skeleton.
extends SceneTree
var scene
var rig
var ids = {}
var samples = 0
var palms = 0
var seats = 0
var peak_pin = 0.0
var peak_pivot = 0.0
var min_palm = 1.0
var min_finger = 1.0
var max_seat = 0.0
var max_skirt = -1.0
var top_thigh = -1.0
var top_shin = -1.0
var top_boot = -1.0
var top_depth = INF
var fail = false

func _initialize():
    if not OS.get_cmdline_user_args().has("--smoke-m4"):
        quit(1)
        return
    call_deferred("start")
func start():
    var profile = JSON.parse_string(FileAccess.get_file_as_string("res://config/rig_profile.json"))
    scene = load("res://scenes/Main.tscn").instantiate()
    root.add_child(scene)
    rig = scene.find_children("*","Skeleton3D",true,false)[0]
    for role in profile.bones:
        var name = profile.bones[role]
        if name: ids[role] = rig.find_bone(name)
    for role in profile.chains:
        for i in profile.chains[role].size():
            ids[role+str(i)] = rig.find_bone(profile.chains[role][i])
    rig.get_node("PetPoseModifier").modification_processed.connect(measure)

func pos(role):
    return rig.global_transform * rig.get_bone_global_pose(ids[role]).origin

func measure():
    var f = scene.get_meta("test_frame", -1)
    if f < 1: return
    var phase = scene.get_meta("test_phase")
    var height = rig.global_basis.get_scale().y * 1.8568783
    var floor_y = scene.get_meta("test_floor")
    if phase == "Hang":
        var pivot = scene.get_node("PetPivot").position
        peak_pivot = max(peak_pivot, Vector2(pivot.x,pivot.y).distance_to(scene.get_meta("test_residual")))
        samples += 1
    if phase in ["Hang","Push","Pull"]:
        for side in ["L","R"]:
            var hand = pos("middle"+side+"0")
            var contact = scene.get_meta("test_contact")
            if phase == "Push":
                palms += 1
                var sign = 1 if side == "L" else -1
                contact.y += height * .045 * sign
                var shaft = (hand-pos("hand"+side+"2")).normalized()
                var across = (pos("little"+side+"0")-pos("index"+side+"0")) * sign
                var palm = across.cross(shaft).normalized()
                min_palm = min(min_palm,palm.x*scene.get_meta("test_push_sign"))
                for key in ["thumb","index","middle","ring","little"]:
                    var base = pos(key+side+"0")
                    var tip = pos(key+side+"2")
                    min_finger = min(min_finger,(tip-base).normalized().y)
            peak_pin = max(peak_pin, Vector2(hand.x,-hand.y).distance_to(contact))
    if (f >= 1420 and f < 1600) or f in [2980,3000]:
        seats += 1
        var y = pos("hips").y + floor_y
        max_seat = max(max_seat,abs(y - height * .06))
        # Ladylike seat: the left leg hangs level and plumb as before; the right
        # leg crosses over it, knee raised, shin angled down in front of it.
        for side in ["L","R"]:
            var a = pos("foot"+side+"0")
            var b = pos("foot"+side+"1")
            var c = pos("foot"+side+"2")
            var thigh = (b-a).normalized()
            var shin = (c-b).normalized()
            if side == "L":
                if abs(thigh.y) > .075 or shin.y > -.97 or c.y + floor_y > -height*.16 or c.z < .15*height:
                    fail = true
            else:
                top_thigh = max(top_thigh, thigh.y)
                top_shin = max(top_shin, shin.y)
                top_boot = max(top_boot, (c.y + floor_y) / height)
                top_depth = min(top_depth, c.z / height)
                if thigh.y < .05 or thigh.y > .35 or shin.y > -.85 or c.y + floor_y > -height*.08 or c.z < .15*height:
                    fail = true
        if f in [1500,2980]: print("CONTACT seated hip=",y," boot=",pos("footL2").y+floor_y," depth=",pos("footL2").z)
    if f>1740 and f<1840:
        for key in ["skirtFrontL0","skirtFrontR0","skirtSideL0","skirtSideR0","skirtBack0","skirtBack1"]:
            var bone = rig.get_bone_global_pose(ids[key])
            var axis = (rig.global_basis*bone.basis.y).normalized()
            max_skirt = max(max_skirt,axis.y)
    if f==3015:
        print("CONTACT crossed leg: thigh y<=",top_thigh," shin y<=",top_shin," boot<=",top_boot,"h depth>=",top_depth,"h")
        print("CONTACT samples=",samples," palms=",palms," seats=",seats," palm dot=",min_palm," fingers up=",min_finger," grip error=",peak_pin," pivot error=",peak_pivot," seat error=",max_seat," upper skirt Y=",max_skirt)
        if fail or samples < 100 or palms < 300 or seats < 180 or min_palm < .99 or min_finger < .88 or peak_pin > .1 or peak_pivot > .001 or max_seat > .05 or max_skirt > .04:
            push_error("Contact regression")
            quit(1)

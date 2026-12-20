# Independent measurements of the imported mesh rig after all modifiers.
extends SceneTree

var frame := 0
var rig: Skeleton3D
var ids := {}
var lean := []
var elbows := []
var knee_max := 0.0
var thigh_max := 0.0
var lift := 0.0
var wings := [[], []]
var sole_error := 0.0
var extent := 0.0
var tail_tip: float
var hem_tip: float
var side_tip: float

func _initialize():
    call_deferred("start")

func start():
    if DisplayServer.get_name() != "headless" or not OS.get_cmdline_user_args().has("--smoke-m3"):
        quit(1)
        return
    var profile = JSON.parse_string(FileAccess.get_file_as_string("res://config/rig_profile.json"))
    var scene = load("res://scenes/Main.tscn").instantiate()
    root.add_child(scene)
    rig = scene.find_children("*", "Skeleton3D", true, false)[0]
    ids.chest = rig.find_bone(profile.bones.chest)
    tail_tip = profile.tipLengths.tail
    hem_tip = profile.tipLengths.skirtBack
    side_tip = profile.tipLengths.skirtSideL
    ids.hips = rig.find_bone(profile.bones.hips)
    ids.head = rig.find_bone(profile.bones.head)
    for role in profile.chains:
        ids[role] = []
        for bone in profile.chains[role]: ids[role].append(rig.find_bone(bone))
    rig.get_node("PetPoseModifier").modification_processed.connect(measure)

func bone(id): return rig.get_bone_global_pose(id)
func pos(id): return rig.global_transform * bone(id).origin
func panel_drop(chain, length):
    var end = rig.global_transform * bone(chain[-1]) * Vector3(0,length,0)
    return pos(chain[0]).y - end.y
func bend(chain):
    var a = bone(chain[1]).origin - bone(chain[0]).origin
    var b = bone(chain[2]).origin - bone(chain[1]).origin
    return rad_to_deg(a.angle_to(b))

func measure():
    frame += 1
    var size = rig.global_basis.get_scale().y * 1.8568824
    var sprint = frame >= 48 and frame <= 108
    if sprint: lean.append(rad_to_deg(asin(-bone(ids.chest).basis.z.y)))
    var tip = rig.global_transform * bone(ids.tail[-1]) * Vector3(0,tail_tip,0)
    extent = max(extent, abs(tip.x)/size, abs(tip.y)/size)
    for i in 2:
        var side = ["L","R"][i]
        var foot = ids["foot"+side]
        var arm = ids["hand"+side]
        var wing = ids["wing"+side]
        var front = ids["skirtFront"+side][0]
        var a = rig.get_bone_pose(front).basis.y
        var b = rig.get_bone_rest(front).basis.y
        lift = max(lift, rad_to_deg(atan2(a.z,-a.y)-atan2(b.z,-b.y)))
        if sprint:
            knee_max = max(knee_max,bend(foot))
            thigh_max = max(thigh_max, rad_to_deg((bone(foot[1]).origin-bone(foot[0]).origin).angle_to(Vector3.DOWN)))
            elbows.append(bend(arm))
        if frame >= 160 and frame <= 250:
            wings[i].append((bone(wing[1]).origin-bone(wing[0]).origin).normalized().y)
        if frame in [574,590,621]:
            var delta = bone(foot[-1]).origin.y - rig.get_bone_global_rest(foot[-1]).origin.y
            sole_error = max(sole_error, abs(delta) * rig.global_basis.get_scale().y)
    if frame >= 822 and frame < 854:
        var bend_loaded = bend(ids.footL)
        var bend_free = bend(ids.footR)
        var drops = [panel_drop(ids.skirtSideL,side_tip),panel_drop(ids.skirtSideR,side_tip),panel_drop(ids.skirtBack,hem_tip)]
        var min_pole = 1.0
        for leg in [ids.footL,ids.footR]:
            var axis = (pos(leg[2])-pos(leg[0])).normalized()
            var pole = (pos(leg[1])-pos(leg[0])).slide(axis).normalized()
            var expected = (rig.global_basis * bone(ids.hips).basis.z).slide(axis).normalized()
            min_pole = min(min_pole, pole.dot(expected))
        # Hung by a leg she holds the skirt down: both hands stay at the hips.
        # The free leg is tucked beside the held one (knees together), clear of the torso.
        var knees = pos(ids.footL[1]).distance_to(pos(ids.footR[1]))
        var guard = max(pos(ids.handL[-1]).distance_to(pos(ids.hips)), pos(ids.handR[-1]).distance_to(pos(ids.hips)))
        if frame == 835: print("Inversion skirt guard: hands within ", guard / size, " of height from the hips; knee gap ", knees / size)
        if frame == 835: print("Inversion flex=",[bend_loaded,bend_free]," pole=",min_pole," downward panel reach=",drops)
        if bend_loaded<5 or bend_loaded>12 or min_pole<.985 or drops.min()<70 or knees > .12 * size or guard > .25 * size:
            push_error("Inverted limb or world-gravity drape failed at %s, flex=%s, pole=%s, drops=%s" % [frame, bend_loaded, min_pole, drops])
            quit(1)
    if frame == 1200:
        var step = (bone(ids.footR[2]).origin.y - bone(ids.footL[2]).origin.y) * rig.global_basis.get_scale().y
        print("Step rise=",step,"px")
        if abs(step - 8) > .2:
            push_error("Failed split-height stance")
            quit(1)
    if frame == 1445:
        print("Sprint lean=",[lean.min(),lean.max()]," knee=",knee_max," thigh=",thigh_max," elbows=",[elbows.min(),elbows.max()])
        print("Wing Y range=", [wings[0].max()-wings[0].min(),wings[1].max()-wings[1].min()], " skirt lift=",lift," sole error=",sole_error," tail extent/height=",extent)
        # Sprint arms follow the anime "airplane run": swept back, elbows nearly straight.
        if lean.min()<16 or lean.max()>22 or knee_max<82 or thigh_max<38 or elbows.min()<5 or elbows.max()>35 or lift>15.01 or sole_error>.6 or extent>.76:
            push_error("M3 pose, boot or viewport constraint")
            quit(1)
        for series in wings:
            if series.max()-series.min()<.75:
                push_error("Insufficient wing stroke")
                quit(1)

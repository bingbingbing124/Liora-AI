# Imported Liora: measure the evaluated skeleton inside modification_processed.
extends SceneTree

var rig: Skeleton3D
var frame := 0
var cloth := []
var skin_min := INF
var skin_samples := 0
var limits = {}
var rest_limbs = []
var ids = {}
var lengths = {}
var run := false
var standing_knee := 0.0
var forearm_min_y := INF
var forearm_max_z := -INF
var wrist_min := INF
var max_lift := -INF
var graph: AnimationTree
var elbow_min := 180.0
var elbow_max := 0.0
var knee_max := 0.0
var thigh_max := 0.0
var lean_min := INF
var lean_max := -INF
var foot_drift := 0.0
var foot_samples := 0
var last_foot = {}

var tail_floor := INF
var tail_extent := 0.0
var min_clearance := INF
var held_drop := 0.0
var tail_x := []
var skirt_angle := []
var contacts := 0
var air_frames := 0
var tip_dir := []
var post_shake := []
var turn_x := []

func _initialize():
    call_deferred("start")

func start():
    run = OS.get_cmdline_user_args().has("--smoke-desktop=7")
    if DisplayServer.get_name() != "headless" or not (run or OS.get_cmdline_user_args().has("--smoke-springs")):
        quit(1)
        return
    var profile = JSON.parse_string(FileAccess.get_file_as_string("res://config/rig_profile.json"))
    lengths = profile.tipLengths
    var scene = load("res://scenes/Main.tscn").instantiate()
    root.add_child(scene)
    rig = scene.find_children("*", "Skeleton3D", true, false)[0]
    graph = scene.find_children("*", "AnimationTree",true,false)[0]
    if run and not OS.get_cmdline_user_args().has("--no-reference"):
        var player = scene.find_children("*","AnimationPlayer",true,false)[0]
        if not player.has_animation("ReferenceJog"):
            push_error("No generated jog animation")
            quit(1)
            return
        var clip = player.get_animation("ReferenceJog")
        var moving = 0
        for t in clip.get_track_count():
            var track = clip.track_get_path(t)
            var path = str(track).split(":")
            if clip.track_get_type(t) != Animation.TYPE_ROTATION_3D or player.get_node(player.root_node).get_node(path[0]) != rig or rig.find_bone(path[1]) < 0:
                push_error("Invalid retargeted track")
                quit(1)
                return
            var first = clip.rotation_track_interpolate(t,0.0)
            if first.angle_to(clip.rotation_track_interpolate(t,clip.length*.33)) > .005: moving+=1
        if clip.get_track_count()!=17 or moving < 4:
            push_error("Missing or static retargeted tracks")
            quit(1)
            return
    for role in ["hips", "chest"]:
        ids[role] = rig.find_bone(profile.bones[role])
    for role in profile.chains:
        var chain = profile.chains[role]
        ids[role] = []
        for link in chain:
            ids[role].append(rig.find_bone(link))
    # Independent finite-segment rest clearances, in skeleton metres.
    var l = ids.footL
    var r = ids.footR
    for pair in [[l[0],l[1],.051],[r[0],r[1],.051],[l[0],r[0],.060]]:
        rest_limbs.append([rig.get_bone_global_rest(pair[0]).origin,rig.get_bone_global_rest(pair[1]).origin,pair[2]*1.85688])
    for name in ["skirtFrontL","skirtFrontR","skirtSideL","skirtSideR","skirtBack"]:
        for i in ids[name].size():
            var id = ids[name][i]
            var t = rig.get_bone_global_rest(id)
            var axis_end = rig.get_bone_global_rest(ids[name][i+1]).origin if i+1<ids[name].size() else t * Vector3(0,lengths[name],0)
            limits[id] = []
            for cap in rest_limbs:
                var pair = Geometry3D.get_closest_points_between_segments(t.origin,axis_end,cap[0],cap[1])
                limits[id].append(min(cap[2],pair[0].distance_to(pair[1])*.82))
    # Independently skin the lower front panel using imported Godot weights,
    # not the runtime GLB reader or its solver output particles.
    for obj in scene.find_children("*", "MeshInstance3D", true, false):
        # Rigid props and desk parts share the scene but have no skin bindings.
        if obj.skin == null: continue
        var binds = []
        for i in obj.skin.get_bind_count():
            binds.append(rig.find_bone(obj.skin.get_bind_name(i)))
        for sub in obj.mesh.get_surface_count():
            var a = obj.mesh.surface_get_arrays(sub)
            var vertices = a[Mesh.ARRAY_VERTEX]
            var joints = a[Mesh.ARRAY_BONES]
            var weights = a[Mesh.ARRAY_WEIGHTS]
            for i in vertices.size():
                if vertices[i].y > 1.046: continue
                var front = 0.0
                var refs = []
                for j in range(4):
                    var w = weights[4*i+j]
                    if w < .00001: continue
                    var id = binds[joints[4*i+j]]
                    if id == ids.skirtFrontL[0] or id == ids.skirtFrontR[0]: front += w
                    refs.append([id,w])
                if front > .5:
                    var panel = ids.skirtFrontL[0] if vertices[i].x >= 0 else ids.skirtFrontR[0]
                    cloth.append([vertices[i],refs,panel])
    if cloth.is_empty():
        push_error("No skinned front skirt vertices found")
        quit(1)
        return
    rig.get_node("PetPoseModifier").modification_processed.connect(sample)

func pos(id):
    return rig.get_bone_global_pose(id).origin

func tip(role):
    return rig.get_bone_global_pose(ids[role][-1]) * Vector3(0, lengths[role], 0)

func bend(chain):
    var mid = pos(chain[1])
    return rad_to_deg((mid - pos(chain[0])).angle_to(pos(chain[2]) - mid))

func sample():
    frame += 1
    var world = rig.global_transform
    var end = world * tip("tail")
    var base = world * pos(ids.tail[0])
    tail_extent = max(tail_extent, abs(end.x),abs(end.y))
    if run and frame >= 140 and frame <= 230:
        var lean = rig.get_bone_global_pose(ids.chest).basis.z
        var angle = rad_to_deg(asin(-lean.y))
        lean_min = min(lean_min, angle)
        lean_max = max(lean_max, angle)
        var air = true
        for side in ["L","R"]:
            var hand = ids["hand"+side]
            var foot = ids["foot"+side]
            var lower = (pos(hand[2])-pos(hand[1])).normalized()
            forearm_min_y=min(forearm_min_y, lower.y)
            forearm_max_z=max(forearm_max_z, lower.z)
            var elbow = bend(hand)
            var wrist = rad_to_deg((pos(hand[2])-pos(hand[1])).angle_to(pos(ids["middle"+side][0])-pos(hand[2])))
            wrist_min = min(wrist_min,wrist)
            var front = ids["skirtFront"+side][0]
            var a = rig.get_bone_pose(front).basis.y
            var b = rig.get_bone_rest(front).basis.y
            max_lift = max(max_lift,rad_to_deg(atan2(a.z,-a.y)-atan2(b.z,-b.y)))
            elbow_min = min(elbow_min, elbow)
            elbow_max = max(elbow_max, elbow)
            knee_max = max(knee_max, bend(foot))
            thigh_max = max(thigh_max, rad_to_deg((pos(foot[1])-pos(foot[0])).angle_to(Vector3.DOWN)))
            var ankle = world * pos(foot[-1])
            var y = pos(foot[-1]).y - rig.get_bone_global_rest(foot[-1]).origin.y
            if abs(y) < .002:
                air = false
                standing_knee=max(standing_knee,bend(foot))
                if last_foot.has(side):
                    foot_drift = max(foot_drift,abs(ankle.x + 124.0 / 60.0 - last_foot[side]))
                    foot_samples += 1
                last_foot[side] = ankle.x
            else:
                last_foot.erase(side)
        if air: air_frames += 1
        tail_floor = min(tail_floor,end.y+135)
        for id in ids.tail:
            tail_floor = min(tail_floor,(world * pos(id)).y+135)
    if run and frame >= 245 and frame <= 294:
        turn_x.append(end.x-base.x)
    if not run:
        if frame >= 105 and frame <= 130:
            held_drop = max(held_drop,base.y-end.y)
            var last = world * pos(ids.tail[-1])
            tip_dir.append((end-last).normalized().y)
        if frame >= 130 and frame <= 210:
            tail_x.append(end.x-base.x)
            skirt_angle.append((world * tip("skirtBack")).x - base.x)
        if frame >= 192 and frame <= 222:
            post_shake.append(end.x-base.x)
        if frame >= 295:
            tail_floor = min(tail_floor,end.y+135)
    if (run and frame >= 140 and frame <= 295) or (not run and frame >= 260 and frame < 295):
        var l = ids.footL
        var r = ids.footR
        var caps = [[pos(l[0]),pos(l[1]),.051],[pos(r[0]),pos(r[1]),.051],[pos(l[0]),pos(r[0]),.060]]
        var bones = []
        for k in rig.get_bone_count():
            bones.append(rig.get_bone_global_pose(k) * rig.get_bone_global_rest(k).affine_inverse())
        var thighs = caps.slice(0,2)
        for vert in cloth:
            var point = Vector3.ZERO
            for ref in vert[1]: point += (bones[ref[0]] * vert[0]) * ref[1]
            for k in thighs.size():
                var cap = thighs[k]
                var nearest = Geometry3D.get_closest_point_to_segment(point,cap[0],cap[1])
                skin_min = min(skin_min,point.distance_to(nearest)-limits[vert[2]][k])
                skin_samples += 1
        for role in ["skirtFrontL","skirtFrontR","skirtSideL","skirtSideR","skirtBack"]:
            var a = pos(ids[role][0])
            for i in range(ids[role].size()):
                var b = pos(ids[role][i+1]) if i+1<ids[role].size() else tip(role)
                for j in range(3,9):
                    var p = a.lerp(b,j/8.0)
                    for k in caps.size():
                        var cap = caps[k]
                        var c = Geometry3D.get_closest_point_to_segment(p,cap[0],cap[1])
                        var clearance = p.distance_to(c)-limits[ids[role][i]][k]
                        min_clearance = min(min_clearance,clearance)
                        if clearance < -.001: contacts += 1
                a = b
    if run and frame == 232:
        print("Forearm: min up=",forearm_min_y,", max forward=",forearm_max_z)
        print("Jog playback=",graph.get("parameters/Choose/current_state")," support knee=",standing_knee," wrist(min)=",wrist_min," skirt lift=",max_lift)
        var using_reference = not OS.get_cmdline_user_args().has("--no-reference")
        var active = graph.get("parameters/Choose/current_state")
        if using_reference != (active == "ReferenceJog"):
            push_error("Unexpected jog animation source")
            quit(1)
        # Arms follow the anime "girl run": elbows tucked at ~62° with the forearms
        # flared low at the waist (not fists raised at the chest), wrists softly broken.
        # The skipping jog spends about half of each step airborne, so fewer frames
        # have a planted boot; 30 samples still bound the stance drift reliably.
        if forearm_min_y <= -.85 or forearm_max_z > .92 or elbow_min < 45 or elbow_max > 80 or knee_max < 35 or knee_max > 72 or thigh_max > 33 or lean_min < 6 or lean_max > 8 or foot_samples < 30 or foot_drift > .1 or air_frames < 8 or standing_knee > 24 or max_lift > 15.001 or wrist_min < 5:
            push_error("Run pose, flight or stance drift outside limits")
            quit(1)
        print("Run elbow=",[elbow_min,elbow_max]," knee=",knee_max," thigh=",thigh_max," lean=",[lean_min,lean_max]," stance drift(px)=",foot_drift," samples=",foot_samples," air=",air_frames)
    if not run and frame == 325:
        print("Suspended drop=",held_drop," swing=",[tail_x.min(),tail_x.max()]," train=",[skirt_angle.min(),skirt_angle.max()]," tip Y=",tip_dir.min()," overshoot=",post_shake.max()-post_shake.min())
        if held_drop < 175 or tail_x.max()-tail_x.min()<100 or skirt_angle.max()-skirt_angle.min()<80 or post_shake.max()-post_shake.min()<10 or tip_dir.min()>-.35:
            push_error("Insufficient gravity or inertia response")
            quit(1)
    if run and frame == 295:
        print("Turn tail X(px)=",[turn_x.min(),turn_x.max()])
        if turn_x.min() > -40 or turn_x.max() < 40:
            push_error("Tail did not follow the turn")
            quit(1)
    if (run and frame == 295) or (not run and frame == 325):
        print("Tail clearance(px)=",tail_floor," tail extent(px)=",tail_extent," cloth clearance=", min_clearance," overlaps=",contacts)
        print("Front mesh vertices=",cloth.size(),", samples=",skin_samples,", min thigh clearance=",skin_min)
        if tail_floor < 0 or tail_extent > 195 or contacts > 0 or skin_samples == 0 or skin_min < 0:
            push_error("Floor, viewport or capsule contact failure")
            quit(1)

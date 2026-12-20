# Godot integration check for the supplied Liora clip set. Run with either
# --smoke or --smoke-desktop=7. No native window or screen readback.
extends SceneTree

var rig: Skeleton3D
var pivot: Node3D
var scale_at_start: Vector3
var ids := {}
var frame := 0
var hand_min := 0.0
var hand_max := 0.0
var cross_step := false
var hip_low := INF
var hip_high := -INF
var high_points := 0
var rising := false
var previous := INF
var crouch := 0.0
var ankle_error := 0.0
var crouch_frames := 0
var torso_lag := 0.0
var air_spread := 0.0
var desktop := false

func _initialize():
    call_deferred("start")

func start():
    desktop = OS.get_cmdline_user_args().has("--smoke-desktop=7")
    if not DisplayServer.get_name() == "headless" or not (desktop or OS.get_cmdline_user_args().has("--smoke")):
        push_error("Use --headless and one of the smoke scenarios")
        quit(1)
        return
    var profile = JSON.parse_string(FileAccess.get_file_as_string("res://config/rig_profile.json"))
    var scene = load("res://scenes/Main.tscn").instantiate()
    root.add_child(scene)
    rig = scene.find_children("*", "Skeleton3D", true, false)[0]
    pivot = scene.get_node("PetPivot")
    rig.get_node("PetPoseModifier").modification_processed.connect(check_pose)
    scale_at_start = pivot.scale
    for role in ["hips", "chest"]:
        ids[role] = rig.find_bone(profile.bones[role])
    for role in ["footL", "footR", "handL", "handR"]:
        ids[role] = rig.find_bone(profile.chains[role][2])

func pos(role):
    return rig.get_bone_global_pose(ids[role]).origin

func check_pose():
    if not rig:
        return false
    frame += 1
    if not pivot.scale.is_equal_approx(scale_at_start):
        push_error("Root scale changed")
        quit(1)
        return false
    var y = pos("hips").y
    if desktop:
        if frame < 40:
            var hands = pos("handL").y - pos("handR").y
            var feet = pos("footL").y - pos("footR").y
            hand_max = max(hand_max, hands)
            hand_min = min(hand_min, hands)
            cross_step = cross_step or hands * feet < -.02
        if frame >= 135 and frame <= 222:
            hip_low = min(hip_low, y)
            hip_high = max(hip_high, y)
            if rising and previous > y:
                high_points += 1
            rising = y > previous
            previous = y
        if frame == 228:
            print("Climb hand range=", [hand_min,hand_max], ", cross step=",cross_step, ", trot excursion=",hip_high-hip_low, ", peaks=",high_points)
            if not (hand_min < -.1 and hand_max > .1 and cross_step and hip_high-hip_low > .04 and high_points >= 3):
                push_error("Expected alternating climb and repeated distinct flight peaks")
                quit(1)
    else:
        if frame > 95 and frame < 109:
            torso_lag = max(torso_lag, abs(pos("chest").x - pos("hips").x))
        if frame >= 120 and frame < 158:
            air_spread = max(air_spread, pos("handL").distance_to(pos("handR")))
        if frame >= 160 and frame < 220:
            var drop = rig.get_bone_global_rest(ids.hips).origin.y - y
            if drop > .03:
                crouch_frames += 1
                crouch = max(crouch, drop)
                for role in ["footL", "footR"]:
                    var foot = rig.get_bone_global_pose(ids[role])
                    var rest = rig.get_bone_global_rest(ids[role])
                    ankle_error = max(ankle_error, foot.origin.distance_to(rest.origin), foot.basis.y.distance_to(rest.basis.y))
        if frame == 230:
            print("Lag=",torso_lag, ", air spread=",air_spread, ", crouch=",crouch, ", contact frames=",crouch_frames, ", ankle error=",ankle_error)
            if not (torso_lag > .05 and air_spread > .8 and crouch > .1 and crouch_frames >= 8 and ankle_error < .0001):
                push_error("Expected bone motion and both ankles planted during absorption")
                quit(1)
    return false

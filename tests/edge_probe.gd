# Captures only the simulated desktop pet viewport. The dark rectangle
# represents the fixture window and is composed after the GL depth test.
extends SceneTree
var scene
var rig
var frame := 0
var ids = {}
var gl := false
var sheet: Image
var samples := [38,55,128,145,240,278,342,388,480,518,582,626,750,815,850,868,950,962,1148,1181,1436,1444,1454,1509,2162,2164,2201,2338]
var pounce_images := 0
var grab_hits := 0
var grabbing := false
var checks := 0
var worst_boot := 0.0
var lowest_hook := INF
var highest_hook := 0
var hand_height := {"L":[INF,-INF],"R":[INF,-INF]}
var elbow_peak := {"L":-INF,"R":-INF}
var max_tap_error := 0.0
var min_drop := INF
var flex := [INF,-INF]
var torso_lean := [INF,-INF]
var shoe_points := {}
var scaled_hooks := {}
var bad := false
var previous_skirt := {}
var peak_rate := 0.0
var settled_rate := 0.0
var shake_frames := 0

func _initialize():
    call_deferred("start")

func start():
    if not OS.get_cmdline_user_args().has("--smoke-edges"):
        quit(1)
        return
    gl = DisplayServer.get_name() != "headless"
    var profile = JSON.parse_string(FileAccess.get_file_as_string("res://config/rig_profile.json"))
    scene = load("res://scenes/Main.tscn").instantiate()
    root.add_child(scene)
    rig = scene.find_children("*","Skeleton3D",true,false)[0]
    for role in profile.chains:
        ids[role] = []
        for name in profile.chains[role]:
            ids[role].append(rig.find_bone(name))
    for role in ["head","hips","chest","toesL","toesR","clavicleL","clavicleR"]:
        ids[role] = rig.find_bone(profile.bones[role])
    # Measure the most forward imported boot vertices independently of C#.
    for node in scene.find_children("*","MeshInstance3D",true,false):
        if not node.skin: continue
        var bind_ids = []
        for i in node.skin.get_bind_count():
            bind_ids.append(rig.find_bone(node.skin.get_bind_name(i)))
        for k in node.mesh.get_surface_count():
            var a = node.mesh.surface_get_arrays(k)
            var v = a[Mesh.ARRAY_VERTEX]
            var j = a[Mesh.ARRAY_BONES]
            var weights = a[Mesh.ARRAY_WEIGHTS]
            for i in v.size():
                if v[i].y > .24: continue
                var side = "L" if v[i].x > 0 else "R"
                for slot in 4:
                    var id = bind_ids[j[4*i+slot]]
                    if weights[4*i+slot] > 0 and (id==ids["foot"+side][2] or id==ids["toes"+side]):
                        if not shoe_points.has(side) or shoe_points[side][0].z < v[i].z:
                            shoe_points[side] = [v[i],id]
    rig.get_node("PetPoseModifier").modification_processed.connect(check_pose)
    if gl:
        sheet = Image.create_empty(1680,420*(samples.size()/4),false,Image.FORMAT_RGBA8)
        sheet.fill(Color("77839a"))
        RenderingServer.frame_post_draw.connect(capture)

func world(id): return rig.global_transform * rig.get_bone_global_pose(id).origin
func screen(pt): return Vector2(210 + pt.x, 210 - pt.y)
func verify(value,message):
    if not value and not bad:
        push_error("Edge check at frame %s: %s" % [frame,message])
        bad=true
    checks+=1

func check_pose():
    frame = scene.get_meta("test_frame", -1)
    var climbing = (frame>=28 and frame<89) or (frame>=119 and frame<179)
    var peeking = (frame>=330 and frame<359) or (frame>=570 and frame<599) or (frame>=808 and frame<829)
    if climbing or peeking:
        var z = scene.get_meta("test_depth")
        var ppm = rig.global_basis.get_scale().y
        var window = scene.get_meta("test_window")
        var left = frame < 90 or (frame>=330 and frame<359)
        var edge = window.position.x if left else window.end.x
        if peeking and frame<600:
            verify(abs(screen(world(ids.head)).x-edge)<8, "head off side edge")
            var lean = abs(rad_to_deg((rig.global_basis * rig.get_bone_global_pose(ids.chest).basis.y).angle_to(Vector3.UP)))
            verify(lean>=30 and lean<=38,"lean %s" % lean)
            verify(abs(screen(world(ids.hips)).x-edge)>79,"exposed pelvis")
        if climbing:
            var trunk = abs(screen(world(ids.chest)).x-edge)
            verify(trunk>=18 and trunk<=26,"stance %s" % trunk)
        for side in ["L","R"]:
            var arm = ids["hand"+side]
            var hand = world(ids["middle"+side][0])
            var elbow = world(arm[1])
            var wrist = world(arm[2])
            var shoulder = world(arm[0])
            if peeking:
                verify(max(shoulder.z,elbow.z,wrist.z)<z, "forearm in front of mask")
                var rim_error = abs(screen(wrist).x-edge) if frame<600 else abs(screen(wrist).y-window.position.y)
                verify(rim_error<.2, "wrist off rim %s" % rim_error)
                verify(abs((hand.z-z)/ppm-.04)<.002, "knuckle depth")
                for finger in ["index","middle","ring","little"]:
                    var tip = screen(world(ids[finger+side][2]))
                    var inside = (tip.x-edge)*(1 if left else -1) if frame<600 else tip.y-window.position.y
                    verify(inside>=6 and inside<=12,"last knuckle %s %s" % [finger,inside])
                if frame>=808:
                    verify(screen(elbow).y>window.position.y and screen(shoulder).y>window.position.y,"elbow above sill")
            if climbing:
                var near = left == (side=="R")
                var depth = .08 if near else -.12
                var toe = shoe_points[side]
                var tip = rig.global_transform * rig.get_bone_global_pose(toe[1]) * rig.get_bone_global_rest(toe[1]).affine_inverse() * toe[0]
                var facing = 1 if left else -1
                var toe_error = abs((screen(tip).x-edge)*facing-(21 if near else 27))
                worst_boot=max(worst_boot,toe_error)
                verify(toe_error<.1, "boot %s edge=%s" % [screen(tip),edge])
                verify(abs(screen(wrist).x-edge)<.2 and abs(screen(hand).x-edge)<.2, "palm root off edge")
                var collar = world(ids["clavicle"+side])
                var height = hand.y-collar.y
                hand_height[side][0] = min(hand_height[side][0],height)
                hand_height[side][1] = max(hand_height[side][1],height)
                elbow_peak[side] = max(elbow_peak[side],elbow.y-shoulder.y)
                verify(height>2, "low wall grip %s" % height)
                var thumb = ids["thumb"+side]
                verify(world(thumb[2]).y>world(thumb[0]).y+4, "thumb not up")
                for finger in ["index","middle","ring","little"]:
                    var chain = ids[finger+side]
                    var axis = world(chain[2])-world(chain[0])
                    verify(axis.x*facing>4.5 and abs(axis.y)<.2, "wall finger axis %s" % axis)
                    verify((world(chain[2]).z-z)*(1 if near else -1)>0, "crossed pane")
                verify(abs((hand.z-z)/ppm-depth)<.002 and abs((tip.z-z)/ppm-depth)<.002, "palm or boot depth")
                verify((elbow.z-z>0)==near, "climbing elbow depth")
    var grab = scene.get_meta("test_grab",false)
    var reach = scene.get_meta("test_reach",0.0)
    if reach>0:
        var cursor = scene.get_meta("test_cursor")
        var gap = abs(cursor.x-210)
        var desired = max(35,.72*scene.get_meta("test_arm_span"))
        verify(gap>=35 and abs(gap-desired)<2.1, "standoff %s vs %s" % [gap,desired])
        var lead = "L" if cursor.x>210 else "R"
        for side in ["L","R"]:
            var arm=ids["hand"+side]
            var shoulder=world(arm[0])
            var elbow=world(arm[1])
            var wrist=world(arm[2])
            min_drop=min(min_drop,shoulder.y-elbow.y)
            verify(elbow.y<shoulder.y,"raised grab elbow %s" % side)
            if reach<.999: continue
            if side!=lead:
                verify(wrist.distance_to(world(ids.hips))<36,"free hand off waist")
                continue
            var bend=rad_to_deg((elbow-shoulder).angle_to(wrist-elbow))
            var lean=rad_to_deg((rig.global_basis*rig.get_bone_global_pose(ids.chest).basis.y).angle_to(Vector3.UP))
            flex=[min(flex[0],bend),max(flex[1],bend)]
            torso_lean=[min(torso_lean[0],lean),max(torso_lean[1],lean)]
            verify(bend>=20 and bend<=35,"grab elbow %s" % bend)
            verify(lean>=10 and lean<=14,"torso lean %s" % lean)
            if grab:
                var distance=screen(world(ids["middle"+side][2])).distance_to(cursor)
                max_tap_error=max(max_tap_error,distance)
                verify(distance<3.5,"tap error %s" % distance)
                if not grabbing:
                    print("Ground tap ",frame," main=",lead," gap=",gap," expected=",desired," error=",distance)
                    grab_hits+=1
    if scene.get_meta("test_touch",false):
        var cursor = scene.get_meta("test_cursor")
        var distances = []
        for side in ["L","R"]:
            distances.append(screen(world(ids["middle"+side][2])).distance_to(cursor))
        verify(distances.max()<5.5,"pointer contact %s" % [distances])
        if (frame<1080 and pounce_images==0) or (frame>1080 and pounce_images==1):
            print("Finger to cursor ",frame," ",distances)
            pounce_images+=1
    grabbing=grab
    if frame>=2140 and frame<2340:
        shake_frames+=1
        for role in ["skirtFrontL","skirtFrontR","skirtSideL","skirtSideR","skirtBack"]:
            for id in ids[role]:
                var basis = rig.get_bone_pose(id).basis if role.begins_with("skirtFront") else rig.global_basis * rig.get_bone_global_pose(id).basis
                var rotation = basis.orthonormalized().get_rotation_quaternion()
                if previous_skirt.has(id):
                    var rate = rad_to_deg(rotation.angle_to(previous_skirt[id]))*60
                    verify(is_finite(rate) and rate<=320,"skirt angular rate %s %s" % [role,rate])
                    peak_rate=max(peak_rate,rate)
                    if frame>2330: settled_rate=max(settled_rate,rate)
                previous_skirt[id]=rotation
    if frame==2345:
        print("Grab flex=",flex," lean=",torso_lean," min elbow drop=",min_drop," max tap error=",max_tap_error)
        print("Climb above clavicles=",hand_height," upper arm lift=",elbow_peak)
        for side in ["L","R"]:
            verify(hand_height[side][0]<16 and hand_height[side][1]>44 and elbow_peak[side]>20,"missing pull cycle")
        print("Ankle shake frames=",shake_frames," peak deg/s=",peak_rate," settled deg/s=",settled_rate)
        verify(shake_frames>=199 and peak_rate>10 and settled_rate<45,"shake or settling")
        print("Edge checks=",checks," worst boot offset=",worst_boot)
        if gl:
            print("Climbing hook at 100% ", [lowest_hook,highest_hook], " scaled ",scaled_hooks)
            verify(scaled_hooks.size()==7, "missing scale sample")
            for scale in scaled_hooks:
                var pair=scaled_hooks[scale]
                verify(pair[0]>=6*scale and pair[1]<=10*scale, "scaled hook %s" % [pair])
        if bad or checks<500 or pounce_images!=2 or grab_hits!=4: quit(1)

func capture():
    if frame>=1550 and frame<2082 and (frame-1550)%76 in [25,32,39,46,53,60,67]:
        var img = root.get_texture().get_image()
        var dpi = scene.get_meta("test_dpi")
        if dpi!=1.0: img.resize(roundi(img.get_width()/dpi),roundi(img.get_height()/dpi))
        var size = img.get_width() / 420.0
        var edge = roundi(scene.get_meta("test_window").position.x)
        if edge<0 or edge+36*size>=img.get_width():
            verify(false,"test edge outside viewport")
            return
        var hook = 0
        for x in int(36*size):
            for y in range(int(62*size),int(152*size)):
                if img.get_pixel(edge+x,y).a>=.4: hook=max(hook,x+1)
        var range_px = scaled_hooks.get(size,[INF,0])
        scaled_hooks[size] = [min(range_px[0],hook),max(range_px[1],hook)]
        return
    var i = samples.find(frame)
    var climb = frame>=28 and frame<89 or frame>=119 and frame<179
    var side_watch = frame in [318,330,342,352,358,558,570,582,592,598]
    if i<0 and not climb and not side_watch: return
    var img = root.get_texture().get_image()
    img.convert(Image.FORMAT_RGBA8)
    if img.get_width()!=420: img.resize(420,420)
    if side_watch:
        var window = scene.get_meta("test_window")
        var sign = 1 if frame<400 else -1
        var edge = int(window.position.x) if sign==1 else int(window.end.x)-1
        var palms = [0,0]
        var spill = 0
        var hooks = [0,0]
        var rims = [false,false]
        for col in 420:
            var x = (col-edge)*sign
            for y in 420:
                if img.get_pixel(col,y).a < .35: continue
                if x<0:
                    if y>193 or (y>154 and abs(y-183)>10 and x< -4): spill+=1
                    continue
                var index=0 if y<164 else 1
                if x<14 and abs(y-[144,183][index])<11:
                    palms[index]+=1
                    hooks[index]=max(hooks[index],x+1)
                    if x==0: rims[index]=true
                else: spill+=1
        print("Side ",frame," hand pixels=",palms," hooks=",hooks," other foreground pixels=",spill)
        verify(palms.min()>25 and spill==0 and hooks.min()>=8 and rims.all(func(hit):return hit), "side grip")
    if climb:
        var bounds = scene.get_meta("test_window")
        var facing = 1 if frame<90 else -1
        var edge = int(bounds.position.x) if facing==1 else int(bounds.end.x)-1
        var hook = 0
        var boot = 0
        for x in 36:
            for y in range(64,350):
                if img.get_pixel(edge+facing*x,y).a < .4: continue
                if y<152: hook=max(hook,x+1)
                if y>245: boot=max(boot,x+1)
        lowest_hook=min(lowest_hook,hook)
        highest_hook=max(highest_hook,hook)
        verify(hook>=6 and hook<=10 and boot>=16 and boot<=26,"climb hand %s boot %s" % [hook,boot])
    if i<0: return
    var at = Vector2i(420*(i%4),420*(i/4))
    var rect = Rect2i(scene.get_meta("test_window")).intersection(Rect2i(0,0,420,420))
    if rect.has_area():
        rect.position+=at
        sheet.fill_rect(rect,Color("17191f"))
    if i>=16 and i<24:
        var p=Vector2i(scene.get_meta("test_cursor"))
        if Rect2i(4,4,412,412).has_point(p):
            sheet.fill_rect(Rect2i(at+p-Vector2i(3,3),Vector2i(7,7)), Color("ffc840"))
    sheet.blend_rect(img, Rect2i(0,0,420,420), at)
    if i==samples.size()-1: sheet.save_png("res://.godot/edges.png")

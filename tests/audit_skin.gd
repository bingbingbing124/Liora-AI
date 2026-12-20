# Audit the imported resource rather than assuming GLB joint indices == skeleton indices.
extends SceneTree

func _initialize():
    call_deferred("scan")

func scan():
    for file in DirAccess.get_files_at("res://assets/character"):
        if not file.to_lower().ends_with(".glb"):
            continue
        var model = load("res://assets/character/" + file).instantiate()
        root.add_child(model)
        for player in model.find_children("*", "AnimationPlayer", true, false):
            print(file, " clips: ", player.get_animation_list())
        for sk in model.find_children("*", "Skeleton3D", true, false):
            print("Skeleton: ",sk.get_path()," ",sk.get_bone_count())
            var weights = []
            for i in sk.get_bone_count():
                weights.append({"count":0,"sum":0.0,"max":0.0,"dominant":0,"center":Vector3.ZERO,"extent":0.0,"min_y":INF,"max_y":-INF})
            for node in model.find_children("*", "MeshInstance3D", true, false):
                var skin = node.skin
                if node.get_node_or_null(node.skeleton) != sk or skin == null:
                    print(node.name, " no skin for this skeleton")
                    continue
                var binds = []
                for k in skin.get_bind_count():
                    var id = sk.find_bone(skin.get_bind_name(k))
                    binds.append(id if id >= 0 else skin.get_bind_bone(k))
                for surf in node.mesh.get_surface_count():
                    var a = node.mesh.surface_get_arrays(surf)
                    var verts = a[Mesh.ARRAY_VERTEX]
                    var bones = a[Mesh.ARRAY_BONES]
                    var values = a[Mesh.ARRAY_WEIGHTS]
                    if values == null:
                        print(node.name, " unskinned surface ", surf)
                        continue
                    var n = values.size()/verts.size()
                    var counts = {}
                    var skirt = 0
                    var tail = 0
                    var shared = 0
                    for v in verts.size():
                        var sw = 0.0
                        var tw = 0.0
                        var hips = 0.0
                        var peak = 0.0
                        var driver = -1
                        for j in n:
                            var idx = n*v+j
                            var w = values[idx]
                            if w <= 0:
                                continue
                            var id = binds[bones[idx]]
                            assert(id >= 0)
                            var name = str(sk.get_bone_name(id))
                            var stats = weights[id]
                            stats.count += 1
                            stats.sum += w
                            stats.max = max(stats.max,w)
                            stats.center += verts[v]*w
                            stats.min_y = min(stats.min_y,verts[v].y)
                            stats.max_y = max(stats.max_y,verts[v].y)
                            var local = sk.get_bone_global_rest(id).affine_inverse()*verts[v]
                            if w > .1: stats.extent = max(stats.extent,local.y)
                            counts[name] = counts.get(name,0)+1
                            if w > peak:
                                driver = id
                                peak = w
                            if name.begins_with("Skirt"): sw += w
                            if name.begins_with("Tail"): tw += w
                            if name.begins_with("Thigh") or name == "Hips": hips += w
                        if driver >= 0: weights[driver].dominant += 1
                        if sw>0: skirt+=1
                        if tw>0: tail+=1
                        if sw>0 and hips>0: shared+=1
                    print("mesh ",node.name," surface ",surf," binds=",binds.size()," vertices=",verts.size()," slots=",n," skirt=",skirt," tail=",tail," sharedHipThigh=",shared," influences=",counts)
            for i in sk.get_bone_count():
                var name = sk.get_bone_name(i)
                var parent = sk.get_bone_parent(i)
                var r = sk.get_bone_global_rest(i)
                var st = weights[i]
                var line = "%02d %s -> %s N=%d dominant=%d max=%.4f" % [i,sk.get_bone_name(parent) if parent>=0 else "-",name,st.count,st.dominant,st.max]
                if str(name).begins_with("Tail") or str(name).begins_with("Skirt"):
                    var centroid = st.center/max(.00001,st.sum)
                    line+=" Yaxis=%s localCenter=%s Yextent=%.4f worldY=%.3f..%.3f"%[r.basis.y,r.affine_inverse()*centroid,st.extent,st.min_y,st.max_y]
                    for child in sk.get_bone_children(i): line+=" childLocal="+str(sk.get_bone_rest(child).origin)
                print(line)
        model.queue_free()
    quit()

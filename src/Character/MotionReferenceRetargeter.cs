using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;

namespace DesktopPet.Character;

// Source naming conventions live only at the import boundary. The destination
// is always the active non-humanoid rig profile, never a presumed avatar layout.
internal sealed class MotionReferenceRetargeter
{
    const int Samples = 64;
    public const string Clip = "ReferenceJog";
    public Animation Animation { get; }
    readonly Harmonics[] signals;
    public float Signal(int channel, float phase) => signals[channel].Sample(phase);
    public const int Arm = 0, Thigh = 1, Knee = 2, Elbow = 3;
    sealed record Source(string[] Names, int[] Parents, Transform3D[] Rest, Quaternion[][] Rotations, float Duration, string Clip);

    // A periodic low-pass table removes a discontinuity at the loop seam;
    // normalize ranges, not timing, so source asymmetry and recovery survive.
    sealed class Harmonics
    {
        readonly Vector2[] modes = new Vector2[7];
        readonly float mid, range;
        public Harmonics(float[] readings)
        {
            for (int k = 1; k <= modes.Length; k++)
                for (int i = 0; i < Samples; i++)
                    modes[k-1] += Vector2.FromAngle(Mathf.Tau * k * i / Samples) * (2 * readings[i] / Samples);
            var values = Enumerable.Range(0,Samples).Select(i => Evaluate((float)i / Samples)).ToArray();
            mid = (values.Max() + values.Min()) * .5f;
            range = MathF.Max(.001f, (values.Max() - values.Min()) * .5f);
        }
        float Evaluate(float phase)
        {
            float sum = 0;
            for (int i = 0; i < modes.Length; i++) sum += modes[i].Dot(Vector2.FromAngle(Mathf.Tau * (i+1) * phase));
            return sum;
        }
        public float Sample(float phase) => Math.Clamp((Evaluate(phase) - mid) / range, -1, 1);
    }

    public static MotionReferenceRetargeter? Load(string directory, Skeleton3D target, Dictionary<string,int> joints, string path, float yaw)
    {
        bool packed = !OS.HasFeature("editor");
        if (!packed && !Directory.Exists(directory)) return null;
        var files = (packed ? PackedRig.References() : Directory.GetFiles(directory)).Where(p => Path.GetExtension(p).ToLowerInvariant() is ".glb" or ".bvh")
            .OrderBy(p => Path.GetFileName(p).Equals("Quaternius_Jog.glb", StringComparison.OrdinalIgnoreCase))
            .ThenBy(p => Path.GetFileName(p),StringComparer.OrdinalIgnoreCase);
        foreach (string file in files)
        {
            try
            {
                bool bvh = Path.GetExtension(file).Equals(".bvh",StringComparison.OrdinalIgnoreCase);
                if (!packed && new FileInfo(file).Length > (bvh ? 16 : 80) * 1024 * 1024) throw new InvalidDataException("Reference file too large");
                var bytes = packed ? PackedRig.Reference(file) : File.ReadAllBytes(file);
                var source = bvh ? FromBvh(file, bytes) : FromGlb(file, bytes);
                var result = new MotionReferenceRetargeter(source,target,joints,path,yaw);
                GD.Print($"Jog reference: {Path.GetFileName(file)} / {source.Clip} {source.Duration:F3}s; {result.Animation.GetTrackCount()} tracks, {Samples} samples, 7 harmonics");
                return result;
            }
            catch (Exception ex) { GD.PushWarning($"Skipped reference {Path.GetFileName(file)}: {ex.Message}"); }
        }
        GD.Print("Jog reference: no usable clips; using light-jog fallback");
        return null;
    }
    static Source FromBvh(string file, byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes));
        var data = BvhMotion.Parse(reader.ReadToEnd());
        var rest = data.Offsets.Select(v => new Transform3D(Basis.Identity, new(v.X,v.Y,v.Z))).ToArray();
        var samples = new Quaternion[Samples][];
        for (int i = 0; i < Samples; i++)
        {
            float s = (float)i * data.Frames.Length / Samples;
            int k = (int)s;
            samples[i] = new Quaternion[data.Names.Length];
            for (int j = 0; j < data.Names.Length; j++)
            {
                var q = System.Numerics.Quaternion.Slerp(data.Frames[k][j], data.Frames[(k+1)%data.Frames.Length][j], s-k);
                samples[i][j] = new Quaternion(q.X,q.Y,q.Z,q.W).Normalized();
            }
        }
        return new(data.Names, data.Parents, rest, samples, data.FrameTime * data.Frames.Length, Path.GetFileNameWithoutExtension(file));
    }
    static Source FromGlb(string file, byte[] bytes)
    {
        using var doc = new GltfDocument();
        using var state = new GltfState();
        if (doc.AppendFromBuffer(bytes,"",state) != Error.Ok) throw new InvalidDataException("Invalid GLB");
        var root = doc.GenerateScene(state) ?? throw new InvalidDataException("No GLB scene");
        try
        {
            var rig = root.FindChildren("*","Skeleton3D",true,false).OfType<Skeleton3D>().First();
            var player = root.FindChildren("*","AnimationPlayer",true,false).OfType<AnimationPlayer>().First();
            var names = player.GetAnimationList().Where(n => n != "RESET").ToArray();
            static int Rank(string name)
            {
                string key = name.ToLowerInvariant();
                if (key.Contains("jog")) return 0;
                if (key.Contains("run") && !key.Contains("sprint")) return 1;
                return 2;
            }
            string take = names.OrderBy(Rank).First();
            if (Rank(take) == 2 && (names.Length != 1 || Rank(Path.GetFileName(file)) == 2)) throw new InvalidDataException("No Jog/Run take");
            var clip = player.GetAnimation(take);
            if (clip.Length <= 0) throw new InvalidDataException("Empty take");
            var bones = Enumerable.Range(0,rig.GetBoneCount()).ToArray();
            int[] tracks = Enumerable.Repeat(-1,bones.Length).ToArray();
            for (int t = 0; t < clip.GetTrackCount(); t++)
            {
                if (clip.TrackGetType(t) != Godot.Animation.TrackType.Rotation3D || clip.TrackGetKeyCount(t) == 0) continue;
                int id = rig.FindBone(clip.TrackGetPath(t).ToString().Split(':')[^1]);
                if (id >= 0) tracks[id] = t;
            }
            var rest = bones.Select(rig.GetBoneRest).ToArray();
            var samples = new Quaternion[Samples][];
            for (int i = 0; i < Samples; i++)
            {
                double time = i * clip.Length / Samples;
                samples[i] = bones.Select(b => tracks[b] < 0 ? rest[b].Basis.Orthonormalized().GetRotationQuaternion() :
                    clip.RotationTrackInterpolate(tracks[b],time).Normalized()).ToArray();
            }
            return new(bones.Select(b=>rig.GetBoneName(b).ToString()).ToArray(), bones.Select(rig.GetBoneParent).ToArray(),rest,samples,(float)clip.Length,take);
        }
        finally { root.Free(); }
    }
    static Dictionary<string,int> Map(string[] names)
    {
        static string Key(string name) => new string(name.Split(':','|')[^1].Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray()).Replace("mixamorig","");
        string[] keys = names.Select(Key).ToArray();
        Dictionary<string,int> mapping = new();
        void Bind(string role, params string[] aliases)
        {
            foreach (var alias in aliases)
            {
                int index = Array.IndexOf(keys,alias);
                if (index < 0 || mapping.ContainsValue(index)) continue;
                mapping[role] = index;
                return;
            }
        }
        Bind("hips","hips","pelvis","hip"); Bind("spine","spine","spine01","spine1","abdomen");
        Bind("chest","chest","upperchest","spine03","spine2","spine02","spine1","thorax");
        Bind("neck","neck","neck01","neck1"); Bind("head","head","head01");
        foreach (string side in new[]{"L","R"})
        {
            string full = side=="L" ? "left" : "right", shortName = side.ToLowerInvariant();
            void Limb(string role, params string[] aliases) => Bind(role, aliases.SelectMany(a=>new[]{full+a, a+shortName,shortName+a,a+full}).ToArray());
            Limb("hand"+side+"0","upperarm","arm"); Limb("hand"+side+"1","forearm","lowerarm"); Limb("hand"+side+"2","hand","wrist");
            Limb("foot"+side+"0","upleg","upperleg","thigh"); Limb("foot"+side+"1","leg","lowerleg","shin","calf"); Limb("foot"+side+"2","foot","ankle");
        }
        foreach (string role in new[]{"hips","handL0","handL1","handL2","handR0","handR1","handR2","footL0","footL1","footL2","footR0","footR1","footR2"})
            if (!mapping.ContainsKey(role)) throw new InvalidDataException("Unmapped source " + role);
        return mapping;
    }
    MotionReferenceRetargeter(Source source, Skeleton3D target, Dictionary<string,int> joints, string path, float yaw)
    {
        var map = Map(source.Names);
        Transform3D[] Globals(Quaternion[]? pose)
        {
            Transform3D[] result = new Transform3D[source.Names.Length];
            for (int b = 0; b < result.Length; b++)
            {
                int parent = source.Parents[b];
                if (parent >= b) throw new InvalidDataException("Invalid joint order");
                var t = source.Rest[b];
                t.Basis = pose == null ? t.Basis.Orthonormalized() : new Basis(pose[b]);
                result[b] = parent < 0 ? t : result[parent] * t;
            }
            return result;
        }
        var rest = Globals(null);
        var poses = source.Rotations.Select(Globals).ToArray();
        Vector3 Joint(Transform3D[] f, string key) => f[map[key]].Origin;
        var x = (Joint(rest,"footL0") - Joint(rest,"footR0")).Normalized();
        var up = map.ContainsKey("head") ? Joint(rest,"head") - Joint(rest,"hips") : Joint(rest,"hips") - Joint(rest,"footL2");
        var y = up.Slide(x).Normalized();
        var z = x.Cross(y).Normalized();
        if (z.LengthSquared() < .9f) throw new InvalidDataException("Degenerate source axes");
        var align = new Basis(Vector3.Up,-yaw) * new Basis(x,y,z).Transposed();
        float[] Forward(string end, string start) => poses.Select(f => (Joint(f,end) - Joint(f,start)).Normalized().Dot(z)).ToArray();
        float[] Bend(string chain) => poses.Select(f => (Joint(f,chain+"1") - Joint(f,chain+"0")).AngleTo(Joint(f,chain+"2")-Joint(f,chain+"1"))).ToArray();
        var reach = Forward("footL2","footL0");
        if (reach.Max()-reach.Min() < .03f) throw new InvalidDataException("No running stride in source");
        int strike = Array.IndexOf(reach,reach.Max());
        Harmonics Curve(float[] values) => new(Enumerable.Range(0,Samples).Select(i=>values[(i+strike)%Samples]).ToArray());
        signals = [Curve(Forward("handL1","handL0")), Curve(Forward("footL1","footL0")), Curve(Bend("footL")), Curve(Bend("handL"))];
        Animation = new Godot.Animation { Length=source.Duration, LoopMode=Godot.Animation.LoopModeEnum.Linear };
        var targets = map.Where(kv => joints.ContainsKey(kv.Key)).ToDictionary(kv=>joints[kv.Key],kv=>kv.Value);
        foreach (var (id,src) in targets)
        {
            int parent = target.GetBoneParent(id), mappedParent = parent;
            while (mappedParent >= 0 && !targets.ContainsKey(mappedParent)) mappedParent = target.GetBoneParent(mappedParent);
            var parentRest = parent < 0 ? Basis.Identity : target.GetBoneGlobalRest(parent).Basis.Orthonormalized();
            var targetRest = target.GetBoneGlobalRest(id).Basis.Orthonormalized();
            int track = Animation.AddTrack(Godot.Animation.TrackType.Rotation3D);
            Animation.TrackSetPath(track,new NodePath($"{path}:{target.GetBoneName(id)}"));
            for (int i = 0; i <= Samples; i++)
            {
                var frame = poses[(strike+i)%Samples];
                // Rebase world-space rest deltas, removing the motion of the
                // nearest mapped parent even across extra spines/clavicles.
                Basis Delta(int b) => align * frame[b].Basis * rest[b].Basis.Transposed() * align.Transposed();
                var pd = mappedParent < 0 ? Basis.Identity : Delta(targets[mappedParent]);
                var relative = parentRest.Transposed() * pd.Transposed() * Delta(src) * targetRest;
                var bind = target.GetBoneRest(id).Basis.Orthonormalized().GetRotationQuaternion();
                // Do not import root translation, bone lengths, scale or raw
                // high-amplitude mannequin pitch. The modifier plants the boots.
                var q = bind.Slerp(relative.Orthonormalized().GetRotationQuaternion(), .18f);
                Animation.RotationTrackInsertKey(track, i * Animation.Length / Samples, q.Normalized());
            }
        }
    }
}

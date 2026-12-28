using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using DesktopPet.Character;

namespace DesktopPet.MotionLab;

internal record Options(string Region = "upper", float Start = 0, float? End = null, float Speed = 1,
    float Amplitude = 1, bool Loop = false, int Fps = 30, string[]? Only = null);
internal record Mapping(Dictionary<string, string> Roles, string[] Required, string Axes = "auto");
internal record Candidate(int Version, string Target, float Duration, bool Loop, Dictionary<string, float[][]> Tracks);
internal record TargetRig(string Version, Dictionary<string, Joint> Joints, float Yaw)
{
    public static TargetRig Load(string root)
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(root, "config/rig_profile.json"));
        var profile = JsonSerializer.Deserialize<RigProfile>(bytes, RigInspector.Json)!;
        using var file = File.OpenRead(Path.Combine(root, profile.Asset));
        var bones = RigInspector.Read(file, profile.Asset).Bones;
        var bindings = profile.Bones.ToDictionary();
        foreach (var (chain, links) in profile.Chains)
            for (int i = 0; i < links.Length; i++) bindings.Add(chain + i, links[i]);
        var roles = bindings.Where(p => Retarget.Allowed(p.Key) && p.Value != null)
            .ToDictionary(p => p.Key, p => bones.Single(b => b.Name == p.Value));
        return new(Lab.Digest(new { profile = Lab.Hash(bytes), bones }), roles, profile.YawDegrees);
    }
}

internal static class Retarget
{
    static readonly string[] Upper = ["spine", "chest", "neck", "head", "clavicleL", "clavicleR",
        "handL0", "handL1", "handL2", "handR0", "handR1", "handR2"];
    static readonly string[] Lower = ["hips", "footL0", "footL1", "footL2", "footR0", "footR1", "footR2"];
    public static bool Allowed(string role) => Upper.Contains(role) || Lower.Contains(role);

    public static Mapping Suggest(Bone[] bones)
    {
        var names = bones.Select(b => b.Name).ToArray();
        if (names.SequenceEqual(new[] { "Column", "Pivot", "Crown" }))
            return new(new() { ["chest"] = "Column", ["neck"] = "Pivot", ["head"] = "Crown" }, ["neck", "head"], "Y+Z");
        var roles = SourceRoles.Map(names).ToDictionary(p => p.Key, p => names[p.Value]);
        return new(roles, ["neck", "head"], roles.ContainsKey("handL0") || roles.ContainsKey("footL0") ? "auto" : "Y+Z");
    }

    static Quaternion Axes(Vector3 x, Vector3 up, Vector3? forward = null)
    {
        x = Vector3.Normalize(x);
        var y = Vector3.Normalize(up - Vector3.Dot(up, x) * x);
        var z = Vector3.Cross(x, y);
        if (!(z.LengthSquared() > .99f) || forward is { } f && Vector3.Dot(z, f) < .99f)
            throw new InvalidDataException("Degenerate or reflected rest axes");
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new(
            x.X,x.Y,x.Z,0, y.X,y.Y,y.Z,0, z.X,z.Y,z.Z,0, 0,0,0,1)));
    }

    public static Candidate Convert(Bone[] bones, Take take, Mapping map, Options opt, TargetRig target)
    {
        bool wrap = take.Periodic && opt.Loop && opt.End == null && opt.Start == 0;
        float end = opt.End ?? (take.Duration + (wrap ? 1 / take.Fps : 0));
        float duration = (end - opt.Start) / opt.Speed;
        if (opt.Region is not ("upper" or "full" or "lower" or "neck") || opt.Fps is < 1 or > 120 ||
            !(opt.Amplitude is > 0 and <= 3 && opt.Speed is >= .1f and <= 8 && opt.Start >= 0 &&
              (wrap || end <= take.Duration) && duration is >= .02f and <= 120))
            throw new InvalidDataException("Invalid trim, speed, amplitude, region or duration");
        Dictionary<string, int> ids = [];
        foreach (var (role, name) in map.Roles)
        {
            if (!Allowed(role) || !target.Joints.ContainsKey(role)) throw new InvalidDataException("Unknown target role " + role);
            int i = Array.FindIndex(bones, b => b.Name == name);
            if (i < 0 || ids.ContainsValue(i) || Array.FindLastIndex(bones, b => b.Name == name) != i)
                throw new InvalidDataException("Missing or ambiguous joint " + name);
            ids.Add(role, i);
        }
        IEnumerable<string> required = map.Required;
        if (opt.Region is "full" or "lower") required = required.Concat(Lower);
        if (opt.Region == "full") required = required.Concat(Upper.Where(s => !s.StartsWith("clavicle")));
        foreach (string key in required.Concat(opt.Only ?? []))
            if (!ids.ContainsKey(key)) throw new InvalidDataException("Missing joint " + key);
        bool Selected(string role) => opt.Region switch
        {
            "upper" => Upper.Contains(role), "lower" => Lower.Contains(role),
            "neck" => role is "neck" or "head", _ => true
        };
        var selected = opt.Only ?? ids.Keys.Where(Selected).ToArray();
        if (selected.Length == 0 || selected.Any(k => !Selected(k))) throw new InvalidDataException("Invalid body mask");

        // Sort ancestors first even when GLB node indices are in arbitrary order.
        List<int> order = [];
        var state = new byte[bones.Length];
        void Visit(int i, int depth)
        {
            if (i < 0 || state[i] == 2) return;
            if (state[i] == 1 || depth > 128) throw new InvalidDataException("Cyclic or deep hierarchy");
            state[i] = 1;
            Visit(bones[i].Parent, depth + 1);
            state[i] = 2;
            order.Add(i);
        }
        foreach (int id in ids.Values) Visit(id, 0);
        var rest = new Quaternion[bones.Length];
        var origin = new Vector3[bones.Length];
        foreach (int i in order)
        {
            int p = bones[i].Parent;
            rest[i] = Quaternion.Normalize(p < 0 ? bones[i].Rest : rest[p] * bones[i].Rest);
            origin[i] = p < 0 ? bones[i].Offset : origin[p] + Vector3.Transform(bones[i].Offset, rest[p]);
        }
        Vector3 Point(string key) => ids.TryGetValue(key, out int i) ? origin[i] : throw new InvalidDataException("Missing axis joint " + key);
        string pair = ids.ContainsKey("footL0") && ids.ContainsKey("footR0") ? "foot" : "hand";
        var basis = map.Axes switch
        {
            "Y+Z" => Quaternion.Identity,
            "Y-Z" => Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI),
            "auto" => Axes(Point(pair + "L0") - Point(pair + "R0"), Point("head") -
                Point(ids.ContainsKey("hips") ? "hips" : "neck")),
            _ => throw new InvalidDataException("Unknown axis convention")
        };
        var align = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -target.Yaw * MathF.PI / 180) * Quaternion.Inverse(basis);
        static Vector3 V(float[] a) => new(a[0], a[1], a[2]);
        // Remove the closest mapped parent's motion, including when the mask excludes it.
        var parent = new Dictionary<string, string?>();
        var axes = new Dictionary<string, Quaternion>();
        foreach (string role in selected)
        {
            var joint = target.Joints[role];
            parent[role] = ids.Keys.Where(k => joint.Path.StartsWith(target.Joints[k].Path + "/", StringComparison.Ordinal))
                .MaxBy(k => target.Joints[k].Path.Length);
            if (parent[role] is { } key)
            {
                int p = bones[ids[role]].Parent;
                while (p >= 0 && p != ids[key]) p = bones[p].Parent;
                if (p < 0) throw new InvalidDataException("Broken joint chain " + role);
            }
            axes[role] = Axes(V(joint.Right), V(joint.Up), V(joint.Forward));
        }

        int steps = Math.Max(2, (int)MathF.Ceiling(duration * opt.Fps));
        var tracks = selected.ToDictionary(k => k, _ => new float[steps + 1][]);
        var pose = new Quaternion[bones.Length];
        Quaternion Delta(int i) => align * pose[i] * Quaternion.Inverse(rest[i]) * Quaternion.Inverse(align);
        for (int frame = 0; frame <= steps; frame++)
        {
            float t = float.Lerp(opt.Start, end, (float)frame / steps);
            foreach (int i in order)
            {
                var q = take.Rotations.TryGetValue(i, out var curve) ? curve.Sample(t, wrap ? end : 0) : bones[i].Rest;
                pose[i] = Quaternion.Normalize(bones[i].Parent < 0 ? q : pose[bones[i].Parent] * q);
            }
            foreach (string role in selected)
            {
                var pd = parent[role] is { } key ? Delta(ids[key]) : Quaternion.Identity;
                var a = axes[role];
                var local = Quaternion.Inverse(a) * Quaternion.Inverse(pd) * Delta(ids[role]) * a;
                var q = Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, Quaternion.Normalize(local), opt.Amplitude));
                if (!float.IsFinite(q.W)) throw new InvalidDataException("Invalid sample");
                if (opt.Loop && frame > 0)
                {
                    // Close the last tenth of a cropped take without changing a single-shot endpoint.
                    var f = tracks[role][0];
                    if (frame == steps) { tracks[role][frame] = f; continue; }
                    if (frame > steps * .9f) q = Quaternion.Slerp(q, new(f[0],f[1],f[2],f[3]), 10f * frame / steps - 9);
                }
                tracks[role][frame] = [q.X, q.Y, q.Z, q.W];
            }
        }
        foreach (string k in selected)
            if (tracks[k].All(q => MathF.Abs(q[3]) > .9999999f)) tracks.Remove(k);
        if (tracks.Count == 0) throw new InvalidDataException("No usable rotation in mask");
        return new(1, target.Version, duration, opt.Loop, tracks);
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Encodings.Web;

namespace DesktopPet.Character;

public sealed record Joint(int Node, string Name, string Path, float[] Origin, float[] Right, float[] Up, float[] Forward);
public sealed record Bounds(float[] Min, float[] Max)
{
    public static Bounds Union(IEnumerable<Bounds> source)
    {
        var boxes = source.ToArray();
        int[] axes = [0, 1, 2];
        return new(axes.Select(i => boxes.Min(b => b.Min[i])).ToArray(), axes.Select(i => boxes.Max(b => b.Max[i])).ToArray());
    }
}
public sealed record Surface(string Name, Bounds LocalBounds, string[] Morphs);
public sealed record Clip(string Name, float DurationSeconds, string[] WeightTracks);
public sealed record RigDump(string Asset, string? Front, Joint[] Bones, Surface[] Meshes, Clip[] Animations);
public sealed record ClothSettings(float ThighRadius = .051f, float PelvisRadius = .060f);
public sealed record RigProfile(string Asset, float YawDegrees, Dictionary<string, string?> Bones,
    Dictionary<string, string[]> Chains, string? FaceMesh, Dictionary<string, string?> Morphs, Dictionary<string, string> Clips, Dictionary<string, float>? TipLengths = null, float[]? TipAxis = null, ClothSettings? Cloth = null, float[]? MouthOffset = null);
public sealed record LioraStyle(bool Enabled = false, string Ink = "off", float DetailBias = .8f, bool ColorGrade = true,
    bool Supersample = true);
public sealed record AppSettings(int ViewportSize = 420, int CharacterHeight = 270, float Gravity = 1850,
    float MaxThrowSpeed = 2200, float Restitution = .39f, float Stiffness = 140, float Damping = 12, float DetachThreshold = 1650,
    LioraStyle? Liora = null);

public static class RigInspector
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static IEnumerable<JsonNode> Items(JsonNode? array) => array?.AsArray().OfType<JsonNode>() ?? [];
    static float[] Floats(JsonNode? a) => Items(a).Select(n => (float)n).ToArray();
    static float[] Components(Vector3 v) => [v.X, v.Y, v.Z];
    static Vector3 Vector(JsonNode? a, Vector3 fallback) => a == null ? fallback : new((float)a[0]!, (float)a[1]!, (float)a[2]!);

    // glTF column-major matrices become row-vector matrices in System.Numerics.
    internal static Matrix4x4 Local(JsonNode n)
    {
        var m = Floats(n["matrix"]);
        if (m.Length == 16) return new(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]);
        var q = Floats(n["rotation"]);
        return Matrix4x4.CreateScale(Vector(n["scale"], Vector3.One)) *
            Matrix4x4.CreateFromQuaternion(q.Length == 4 ? new(q[0], q[1], q[2], q[3]) : Quaternion.Identity) *
            Matrix4x4.CreateTranslation(Vector(n["translation"], Vector3.Zero));
    }

    public static RigDump Read(Stream stream, string asset)
    {
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        if (reader.ReadUInt32() != 0x46546c67 || reader.ReadUInt32() != 2 || reader.ReadUInt32() != stream.Length)
            throw new InvalidDataException($"{asset}: invalid GLB 2.0 header");
        int length = reader.ReadInt32();
        if (reader.ReadUInt32() != 0x4e4f534a || length < 2 || length > stream.Length - 20 || length > 64 * 1024 * 1024)
            throw new InvalidDataException($"{asset}: invalid JSON chunk");
        var g = JsonNode.Parse(reader.ReadBytes(length))!;
        var nodes = Items(g["nodes"]).ToArray();
        string Name(int i) => (string?)nodes[i]["name"] ?? $"Node_{i}";
        var parent = Enumerable.Repeat(-1, nodes.Length).ToArray();
        for (int i = 0; i < nodes.Length; i++)
            foreach (var child in Items(nodes[i]["children"])) parent[(int)child] = i;
        Joint Describe(int id)
        {
            var path = new Stack<string>();
            var world = Matrix4x4.Identity;
            for (int i = id; i >= 0; i = parent[i])
            {
                if (path.Count >= nodes.Length) throw new InvalidDataException("Cyclic node hierarchy");
                path.Push(Name(i));
                world *= Local(nodes[i]);
            }
            float[] Axis(Vector3 local)
            {
                var direction = Vector3.TransformNormal(local, world);
                return Components(direction.LengthSquared() > 0 ? Vector3.Normalize(direction) : Vector3.Zero);
            }
            return new(id, Name(id), string.Join('/', path), Components(world.Translation), Axis(Vector3.UnitX), Axis(Vector3.UnitY), Axis(Vector3.UnitZ));
        }
        var bones = Items(g["skins"]).SelectMany(s => Items(s["joints"])).Select(j => (int)j).Distinct().Select(Describe).ToArray();
        JsonNode Accessor(JsonNode? index) => g["accessors"]![(int)index!]!;
        var meshes = Items(g["meshes"]).Select((mesh, i) =>
        {
            var primitives = Items(mesh["primitives"]).ToArray();
            var bounds = Bounds.Union(primitives.Select(p =>
            {
                var pos = Accessor(p["attributes"]!["POSITION"]);
                return new Bounds(Floats(pos["min"]), Floats(pos["max"]));
            }));
            var names = Items(mesh["extras"]?["targetNames"]).Select(t => (string)t!).ToArray();
            int count = primitives.Max(p => Items(p["targets"]).Count());
            return new Surface((string?)mesh["name"] ?? $"Mesh_{i}", bounds,
                Enumerable.Range(0, count).Select(j => names.ElementAtOrDefault(j) ?? $"Target_{j}").ToArray());
        }).ToArray();
        var clips = Items(g["animations"]).Select((a, i) =>
        {
            var times = Items(a["samplers"]).Select(s => Accessor(s["input"])).ToArray();
            var tracks = Items(a["channels"]).Select(c => c["target"]!).Where(t => (string?)t["path"] == "weights")
                .SelectMany(t =>
                {
                    int index = (int)t["node"]!;
                    return meshes[(int)nodes[index]["mesh"]!].Morphs.Select(m => $"{Describe(index).Path}:{m}");
                }).ToArray();
            return new Clip((string?)a["name"] ?? $"Animation_{i}", times.Max(t => (float)t["max"]![0]!) - times.Min(t => (float)t["min"]![0]!), tracks);
        }).ToArray();
        return new(asset, (string?)g["asset"]?["extras"]?["front"], bones, meshes, clips);
    }

    // Name suggestions only; missing channels remain explicitly unbound. No bone indices or avatar convention.
    public static RigProfile Suggest(RigDump rig)
    {
        static string Key(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        static string? Match(IEnumerable<string> items, params string[] aliases) =>
            aliases.Select(a => items.FirstOrDefault(name => Key(name) == Key(a))).FirstOrDefault(s => s != null);
        string? Bone(params string[] aliases) => Match(rig.Bones.Select(b => b.Name), aliases);
        var bones = new Dictionary<string, string?>
        {
            ["root"] = Bone("Root") ?? rig.Bones.MinBy(b => b.Path.Count(c => c == '/'))?.Name,
            ["hips"] = Bone("Hips", "Pelvis"),
            ["spine"] = Bone("Spine"),
            ["chest"] = Bone("Chest", "Thorax"),
            ["neck"] = Bone("Neck"),
            ["head"] = Bone("Head", "Skull"),
            ["jaw"] = Bone("Jaw"),
            ["tail"] = Bone("Tail01", "Tail", "TailBase"),
        };
        var chains = new Dictionary<string, string[]>();
        var tail = rig.Bones.FirstOrDefault(b => b.Name == bones["tail"]);
        List<string> tailChain = [];
        while (tail != null)
        {
            tailChain.Add(tail.Name);
            var prefix = tail.Path + "/";
            tail = rig.Bones.FirstOrDefault(b => b.Path == prefix + b.Name && Key(b.Name).StartsWith("tail", StringComparison.Ordinal));
        }
        chains["tail"] = tailChain.ToArray();
        chains["skirtBack"] = new[] { Bone("SkirtTrain"), Bone("SkirtHem") }.OfType<string>().ToArray();
        var face = rig.Meshes.Where(m => m.Morphs.Length > 0).MaxBy(m => m.Morphs.Count(s => Key(s).Contains("blink")));
        string? Morph(params string[] names) => Match(face?.Morphs ?? [], names);
        var morphs = new Dictionary<string, string?> { ["smile"] = Morph("Smile", "Joy"), ["surprise"] = Morph("Surprise"), ["jaw"] = Morph("MouthOpen") };
        morphs["shy"] = Morph("Shy");
        foreach (string side in new[] { "L", "R" })
        {
            string full = side == "L" ? "Left" : "Right";
            foreach (string role in new[] { "Eye", "Ear", "HairNape", "WingBase" }) bones[role + side] = Bone(role + side, full + role, role + full);
            foreach (string role in new[] { "Blink", "GazeX", "GazeY" }) morphs[role + side] = Morph(role + side, role + full, full + role, role);
            void Chain(string key, params string[] parts)
            {
                var names = parts.Select(p => Bone(p + side, full + p, p + full)).OfType<string>().ToArray();
                chains[key + side] = names.Length == parts.Length ? names : [];
            }
            Chain("skirtSide", "SkirtSide");
            Chain("skirtFront", "SkirtFront");
            bones["clavicle" + side] = Bone("Clavicle" + side, full + "Clavicle");
            bones["toes" + side] = Bone("Toes" + side, full + "Toes");
            // Rays are parallel branches, not a serial four-link chain.
            Chain("wing", "WingBase", "WingArm");
            Chain("wingRays", "WingRay1", "WingRay2", "WingRay3", "WingRay4");
            Chain("hand", "UpperArm", "Forearm", "Hand");
            foreach (string digit in new[] { "thumb", "index", "middle", "ring", "little" })
                Chain(digit, digit + "1", digit + "2", digit + "3");
            Chain("foot", "Thigh", "Shin", "Foot");
        }
        var available = rig.Animations.Select(a => a.Name).ToArray();
        string idle = Match(available, "Idle", "Rest", "Breathe") ?? available.FirstOrDefault() ?? "";
        var clips = new Dictionary<string, string> { ["Idle"] = idle };
        foreach (string key in new[] { "Breathe", "Wave", "Listen", "Hello" }) clips[key] = Match(available, key) ?? idle;
        clips["Walk"] = Match(available, "Walk") ?? idle;
        BindMotionClips(clips, available);
        clips["SitRest"] = Match(available, "Seated", "Sit") ?? idle;
        return new(rig.Asset, rig.Front switch { "-Z" => 180, "+X" => -90, "-X" => 90, _ => 0 }, bones, chains, face?.Name, morphs, clips);
    }

    // Runtime passes AnimationPlayer names (including any library prefix).
    // Explicit custom mappings win; an old Run -> Walk alias is not a run.
    public static void BindMotionClips(Dictionary<string, string> clips, string[] names)
    {
        static string Key(string text) => new(text.Split('/')[^1].Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        void Bind(string role, params string[] aliases)
        {
            if (clips.TryGetValue(role, out var name) && name != clips["Idle"] && name != clips.GetValueOrDefault("Walk")) return;
            foreach (var alias in aliases)
            {
                var native = Array.Find(names, n => Key(n) == alias);
                if (native != null) { clips[role] = native; return; }
            }
            clips.Remove(role);
        }
        Bind("Run", "run", "jog", "trot", "running", "jogging", "runloop");
        Bind("Climb", "climb", "climbing", "climbup", "climbverticaledge", "climbloop");
        Bind("Mantle", "mantle", "pullup", "ledgegrab");
        Bind("Jump", "jump", "jumpup", "takeoff");
        Bind("Fall", "fall", "falling", "freefall", "fallloop");
        Bind("Land", "land", "landing", "landrecovery");
    }

    public static (RigProfile Profile, AppSettings Settings, RigDump Active) Scan(string root, Action<string>? print = null)
    {
        var files = Directory.EnumerateFiles(Path.Combine(root, "assets", "character"), "*.glb", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray();
        var dumps = files.Select(path =>
        {
            using var stream = File.OpenRead(path);
            return Read(stream, Path.GetRelativePath(root, path).Replace('\\', '/'));
        }).ToArray();
        if (dumps.Length == 0) throw new FileNotFoundException("No assets/character/*.glb");
        var config = Directory.CreateDirectory(Path.Combine(root, "config")).FullName;
        var dumpPath = Path.Combine(config, "rig_dump.json");
        var json = JsonSerializer.Serialize(dumps, Json);
        if (!File.Exists(dumpPath) || File.ReadAllText(dumpPath) != json) File.WriteAllText(dumpPath, json);
        print?.Invoke(json);
        T Load<T>(string file, T initial) where T : class
        {
            var path = Path.Combine(config, file);
            if (!File.Exists(path)) File.WriteAllText(path, JsonSerializer.Serialize(initial, Json));
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) ?? throw new InvalidDataException(file);
        }
        var profile = Load("rig_profile.json", Suggest(dumps.MaxBy(d => d.Bones.Length)!));
        var active = dumps.FirstOrDefault(d => d.Asset == profile.Asset) ?? throw new FileNotFoundException("Check rig_profile.json: " + profile.Asset);
        return (profile, Load("app_settings.json", new AppSettings()), active);
    }
}

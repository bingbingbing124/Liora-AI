using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using DesktopPet.Character;

namespace DesktopPet.MotionLab;

// Read only the embedded animation accessors. Never load images, scenes or external URIs.
// Each take decodes its own samplers, so a bad key cannot poison a sibling take.
internal sealed class Glb
{
    readonly JsonNode doc;
    readonly byte[] bin;
    readonly Bone[] bones;
    readonly HashSet<int> joints;
    JsonArray Animations => doc["animations"]!.AsArray();
    string Name(int i) => (string?)Animations[i]?["name"] ?? $"Animation_{i}";
    public Source Source => new(bones, Animations.Count, Name, Read);

    public Glb(byte[] bytes)
    {
        using var r = new BinaryReader(new MemoryStream(bytes));
        if (r.ReadUInt32() != 0x46546c67 || r.ReadInt32() != 2 || r.ReadInt32() != bytes.Length)
            throw new InvalidDataException("GLB 2.0 header");
        byte[] Chunk(int type)
        {
            int length = r.ReadInt32();
            if (r.ReadInt32() != type || length <= 0 || length > bytes.Length - r.BaseStream.Position)
                throw new InvalidDataException("Invalid GLB chunk");
            return r.ReadBytes(length);
        }
        doc = JsonNode.Parse(Chunk(0x4e4f534a)) ?? throw new InvalidDataException("Empty GLB");
        if (doc["buffers"]?.AsArray().Count != 1 || doc["buffers"]![0]!["uri"] != null ||
            doc["images"]?.AsArray().Any(x => x?["uri"] != null) == true)
            throw new InvalidDataException("Self-contained GLB required");
        bin = Chunk(0x004e4942);
        var nodes = doc["nodes"]!.AsArray();
        if (nodes.Count is < 1 or > 4096 || Animations.Count is < 1 or > 2048)
            throw new InvalidDataException("Node or take count");
        var parents = Enumerable.Repeat(-1, nodes.Count).ToArray();
        for (int i = 0; i < nodes.Count; i++)
            foreach (var child in nodes[i]!["children"]?.AsArray() ?? [])
            {
                int id = (int)child!;
                if (parents[id] != -1) throw new InvalidDataException("Multiple parents");
                parents[id] = i;
            }
        bones = nodes.Select((n, i) =>
        {
            var m = RigInspector.Local(n!);
            if (!Matrix4x4.Decompose(m, out var scale, out var rotation, out var offset) ||
                scale.X <= 0 || scale.Y <= 0 || scale.Z <= 0)
                throw new InvalidDataException("Invalid or reflected rest transform");
            return new Bone((string?)n!["name"] ?? $"Node_{i}", parents[i], offset, rotation);
        }).ToArray();
        joints = (doc["skins"]?.AsArray() ?? []).SelectMany(s => s!["joints"]!.AsArray()).Select(n => (int)n!).ToHashSet();
        foreach (int i in joints) _ = bones[i];
    }

    float[] Floats(JsonNode? index, string type, int width)
    {
        var a = doc["accessors"]![(int)index!]!;
        if ((int)a["componentType"]! != 5126 || (string?)a["type"] != type || a["sparse"] != null)
            throw new InvalidDataException($"Expected dense FLOAT {type}");
        var view = doc["bufferViews"]![(int)a["bufferView"]!]!;
        int count = (int)a["count"]!, stride = (int?)view["byteStride"] ?? 4 * width;
        int start = (int?)view["byteOffset"] ?? 0, offset = (int?)a["byteOffset"] ?? 0, length = (int)view["byteLength"]!;
        if ((int)view["buffer"]! != 0 || count is < 1 or > 100000 || stride < width * 4 ||
            start < 0 || offset < 0 || (long)start + length > bin.Length ||
            offset + (count - 1L) * stride + width * 4 > length)
            throw new InvalidDataException("Accessor bounds");
        var values = new float[count * width];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = BitConverter.ToSingle(bin, start + offset + i / width * stride + (i % width) * 4);
            if (!float.IsFinite(values[i])) throw new InvalidDataException("Non-finite key");
        }
        return values;
    }

    Take Read(int index)
    {
        var clip = Animations[index]!;
        Dictionary<int, Curve> rotations = [];
        Dictionary<int, Vector3[]> positions = [];
        float duration = 0, fps = 0;
        int ignored = 0, total = 0;
        foreach (var c in clip["channels"]!.AsArray())
        {
            var target = c!["target"]!;
            string path = (string)target["path"]!;
            if (path is not ("rotation" or "translation") || target["node"] == null) { ignored++; continue; }
            int id = (int)target["node"]!;
            _ = bones[id];
            if (path == "rotation" && joints.Count != 0 && !joints.Contains(id)) { ignored++; continue; }
            var sampler = clip["samplers"]![(int)c["sampler"]!]!;
            string mode = (string?)sampler["interpolation"] ?? "LINEAR";
            if (mode is not ("LINEAR" or "STEP")) throw new InvalidDataException("Unsupported interpolation " + mode);
            var t = Floats(sampler["input"], "SCALAR", 1);
            if ((total += t.Length) > 2_000_000) throw new InvalidDataException("Too many keys");
            for (int i = 0; i < t.Length; i++)
                if (t[i] < 0 || i > 0 && t[i] <= t[i - 1]) throw new InvalidDataException("Invalid key timeline");
            duration = Math.Max(duration, t[^1]);
            if (t.Length > 1) fps = Math.Max(fps, (t.Length - 1) / (t[^1] - t[0]));
            if (path == "translation")
            {
                var v = Floats(sampler["output"], "VEC3", 3);
                if (v.Length != t.Length * 3) throw new InvalidDataException("Translation count");
                positions.Add(id, Enumerable.Range(0, t.Length).Select(i => new Vector3(v[3*i], v[3*i+1], v[3*i+2])).ToArray());
                continue;
            }
            var q = Floats(sampler["output"], "VEC4", 4);
            if (q.Length != t.Length * 4) throw new InvalidDataException("Rotation count");
            var keys = new Quaternion[t.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                var value = new Quaternion(q[4*i], q[4*i+1], q[4*i+2], q[4*i+3]);
                if (Math.Abs(value.LengthSquared() - 1) > .005f) throw new InvalidDataException("Invalid rotation on " + bones[id].Name);
                keys[i] = Quaternion.Normalize(value);
            }
            rotations.Add(id, new(t, keys, mode == "STEP"));
        }
        return new(Name(index), duration, fps, rotations, positions, ignored);
    }
}

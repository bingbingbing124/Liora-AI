using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;

namespace DesktopPet.Core;

// Build once from the GLB's CPU-side binary chunk, not from RenderingServer or viewport pixels.
public static class SkinHull
{
    readonly record struct Channel(int Offset, int Stride, int Width, int Type);
    public static Dictionary<string, Vector3[]> Read(string file)
    {
        return Read(File.OpenRead(file));
    }
    public static Dictionary<string, Vector3[]> Read(Stream input)
    {
        using var reader = new BinaryReader(input);
        reader.BaseStream.Position = 12;
        int length = reader.ReadInt32();
        reader.ReadInt32();
        var g = JsonNode.Parse(reader.ReadBytes(length))!;
        if (reader.BaseStream.Position == reader.BaseStream.Length) return [];
        int size = reader.ReadInt32();
        if (reader.ReadUInt32() != 0x004e4942 || size < 0 || size > reader.BaseStream.Length - reader.BaseStream.Position) return [];
        var bytes = reader.ReadBytes(size);
        Channel Access(JsonNode? index, int components)
        {
            var a = g["accessors"]![(int)index!]!;
            if (a["bufferView"] == null || a["sparse"] != null) return default;
            var view = g["bufferViews"]![(int)a["bufferView"]!]!;
            if ((int)view["buffer"]! != 0) return default;
            int type = (int)a["componentType"]!;
            int width = type switch { 5121 => 1, 5123 => 2, 5126 => 4, _ => 0 };
            return new(((int?)view["byteOffset"] ?? 0) + ((int?)a["byteOffset"] ?? 0), (int?)view["byteStride"] ?? width * components, width, type);
        }
        float Value(Channel c, int row, int column)
        {
            int offset = c.Offset + row * c.Stride + column * c.Width;
            return c.Type switch { 5121 => bytes[offset], 5123 => BitConverter.ToUInt16(bytes, offset), 5126 => BitConverter.ToSingle(bytes, offset), _ => 0 };
        }
        var groups = new Dictionary<string, List<Vector3>>();
        var nodes = g["nodes"]!.AsArray();
        foreach (var node in nodes)
        {
            if (node?["skin"] == null || node["mesh"] == null) continue;
            var names = g["skins"]![(int)node["skin"]!]!["joints"]!.AsArray().Select(j => (string?)nodes[(int)j!]!["name"] ?? $"Node_{j}").ToArray();
            foreach (var primitive in g["meshes"]![(int)node["mesh"]!]!["primitives"]!.AsArray())
            {
                var a = primitive!["attributes"]!;
                if (a["JOINTS_0"] == null || a["WEIGHTS_0"] == null) continue;
                var pos = Access(a["POSITION"], 3);
                var ids = Access(a["JOINTS_0"], 4);
                var weights = Access(a["WEIGHTS_0"], 4);
                if (pos.Type != 5126 || ids.Width == 0 || weights.Width == 0) continue;
                int count = (int)g["accessors"]![(int)a["POSITION"]!]!["count"]!;
                for (int i = 0; i < count; i++)
                {
                    var p = new Vector3(Value(pos, i, 0), Value(pos, i, 1), Value(pos, i, 2));
                    // A weighted position is inside the hull of its contributing rigid transforms.
                    for (int k = 0; k < 4; k++)
                    {
                        float w = Value(weights, i, k);
                        if (w <= 0) continue;
                        string name = names[(int)Value(ids, i, k)];
                        if (!groups.TryGetValue(name, out var points)) groups[name] = points = [];
                        points.Add(p);
                    }
                }
            }
        }
        return groups.ToDictionary(pair => pair.Key, pair => Extremes(pair.Value));
    }
    static Vector3[] Extremes(List<Vector3> points)
    {
        var selected = new HashSet<Vector3>();
        for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++) for (int z = -1; z <= 1; z++)
                {
                    var axis = new Vector3(x, y, z);
                    if (axis == Vector3.Zero) continue;
                    float max = float.NegativeInfinity;
                    Vector3 best = default;
                    foreach (var p in points)
                    {
                        float dot = Vector3.Dot(axis, p);
                        if (dot > max) { best = p; max = dot; }
                    }
                    selected.Add(best);
                }
        return selected.ToArray();
    }

    public static Vector2[] Outline(List<Vector2> points, float margin)
    {
        static float Cross(Vector2 a, Vector2 b, Vector2 c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        static Vector2[] Convex(List<Vector2> input)
        {
            if (input.Count < 3) return input.ToArray();
            input.Sort((a, b) => a.X == b.X ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
            var hull = new List<Vector2>();
            void Push(Vector2 p, int start)
            {
                while (hull.Count >= start + 2 && Cross(hull[^2], hull[^1], p) <= 0) hull.RemoveAt(hull.Count - 1);
                hull.Add(p);
            }
            foreach (var p in input) Push(p, 0);
            int last = hull.Count - 1;
            for (int i = input.Count - 2; i >= 0; i--) Push(input[i], last);
            hull.RemoveAt(hull.Count - 1);
            return hull.ToArray();
        }
        var boundary = Convex(points);
        var expanded = new List<Vector2>(boundary.Length * 8);
        for (int i = 0; i < 8; i++)
        {
            float angle = MathF.Tau * i / 8;
            var offset = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * margin;
            foreach (var p in boundary) expanded.Add(p + offset);
        }
        return Convex(expanded);
    }
}

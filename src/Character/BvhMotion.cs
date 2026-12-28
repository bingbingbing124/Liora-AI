using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text.RegularExpressions;

namespace DesktopPet.Character;

// BVH offsets describe a translation-only rest hierarchy. Local rotations are
// composed in the declared CHANNELS order (not a fixed Euler convention).
public sealed record BvhMotion(string[] Names, int[] Parents, Vector3[] Offsets, Quaternion[][] Frames, float FrameTime)
{
    public Vector3[] RootPositions { get; init; } = [];
    public int[] RotationJoints { get; init; } = [];

    public static BvhMotion Parse(string text)
    {
        var tokens = Regex.Matches(text, @"[{}]|[^\s{}]+");
        int p = 0;
        string Take() => p < tokens.Count ? tokens[p++].Value : throw new InvalidDataException("Truncated BVH");
        void Expect(string value)
        {
            if (!Take().TrimEnd(':').Equals(value, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"Expected {value}");
        }
        int Count(int max)
        {
            int n = int.Parse(Take(), CultureInfo.InvariantCulture);
            return n >= 0 && n <= max ? n : throw new InvalidDataException("Invalid BVH count");
        }
        float Number()
        {
            float f = float.Parse(Take(), CultureInfo.InvariantCulture);
            return float.IsFinite(f) ? f : throw new InvalidDataException("Invalid BVH number");
        }
        List<string> names = [];
        List<int> parents = [];
        List<Vector3> offsets = [];
        List<(int Id, Vector3 Axis, bool Rotation)> channels = [];
        void Joint(int parent, int depth)
        {
            if (depth > 128 || names.Count >= 1024) throw new InvalidDataException("Excessive BVH hierarchy");
            int id = names.Count;
            names.Add(Take()); parents.Add(parent);
            Expect("{"); Expect("OFFSET"); offsets.Add(new(Number(),Number(),Number()));
            Expect("CHANNELS");
            int count = Count(9);
            for (int i = 0; i < count; i++)
            {
                string key = Take().ToLowerInvariant();
                var axis = key[0] switch { 'x' => Vector3.UnitX, 'y' => Vector3.UnitY, 'z' => Vector3.UnitZ, _ => throw new InvalidDataException(key) };
                if (key[1..] is not ("position" or "rotation")) throw new InvalidDataException(key);
                channels.Add((id,axis,key[1..] == "rotation"));
            }
            while (true)
            {
                switch (Take().ToUpperInvariant())
                {
                    case "}": return;
                    case "JOINT": Joint(id, depth+1); break;
                    case "END": Expect("Site"); Expect("{"); Expect("OFFSET"); Number(); Number(); Number(); Expect("}"); break;
                    default: throw new InvalidDataException("Invalid BVH joint");
                }
            }
        }
        Expect("HIERARCHY"); Expect("ROOT"); Joint(-1,0); Expect("MOTION");
        Expect("Frames"); int length = Count(36000); Expect("Frame"); Expect("Time"); float step = Number();
        if (length < 2 || step <= 0 || length * names.Count > 2000000 || tokens.Count-p != length * channels.Count)
            throw new InvalidDataException("Invalid BVH frame data");
        var frames = new Quaternion[length][];
        var positions = new Vector3[length];
        HashSet<int> animated = [];
        foreach (var channel in channels)
            if (channel.Rotation) animated.Add(channel.Id);
        for (int k = 0; k < length; k++)
        {
            var frame = frames[k] = new Quaternion[names.Count];
            Array.Fill(frame, Quaternion.Identity);
            foreach (var channel in channels)
            {
                float value = Number();
                if (channel.Rotation) frame[channel.Id] *= Quaternion.CreateFromAxisAngle(channel.Axis, value * (MathF.PI / 180));
                else if (channel.Id == 0) positions[k] += channel.Axis * value;
            }
        }
        return new(names.ToArray(),parents.ToArray(),offsets.ToArray(),frames,step)
        {
            RootPositions = positions, RotationJoints = [.. animated]
        };
    }
}

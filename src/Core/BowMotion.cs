using System;
using System.IO;
using System.Linq;
using System.Numerics;
using DesktopPet.Character;

namespace DesktopPet.Core;

// Approved source profile: translation-only rest, Y up, +Z forward, rotation deltas
// in character axes. Do not infer roles from other rigs or import their root motion.
public sealed record BowMotion(int Version, float Step, float[][] Neck, float[][] Head)
{
    public static BowMotion ConvertBvh(string text)
    {
        if (text.Length > 65536) throw new InvalidDataException("BVH size");
        var source = BvhMotion.Parse(text);
        if (!source.Names.SequenceEqual(new[] { "Column", "Pivot", "Crown" }) ||
            !source.Parents.SequenceEqual(new[] { -1, 0, 1 }) ||
            source.Offsets.Skip(1).Any(v => v.X != 0 || v.Y <= 0 || v.Z != 0))
            throw new InvalidDataException("Expected Column / Pivot / Crown on +Y");
        static float[] Components(Quaternion q) => [q.X, q.Y, q.Z, q.W];
        var clip = new BowMotion(1, source.FrameTime, source.Frames.Select(f => Components(f[1])).ToArray(),
            source.Frames.Select(f => Components(f[2])).ToArray());
        clip.Validate();
        return clip;
    }

    public void Validate()
    {
        if (Version != 1 || Neck == null || Head == null || Neck.Length != Head.Length ||
            Neck.Length is < 3 or > 600 || !float.IsFinite(Step) || Step is < .004f or > .2f || Step * (Neck.Length - 1) > 10)
            throw new InvalidDataException("Invalid bow timeline");
        foreach (var track in new[] { Neck, Head })
        {
            bool animated = false;
            foreach (var q in track)
            {
                if (q == null || q.Length != 4 || q.Any(v => !float.IsFinite(v)) ||
                    MathF.Abs(q.Sum(v => v * v) - 1) > .0001f || q[3] < .96f)
                    throw new InvalidDataException("Invalid bow rotation");
                animated |= q[3] < .9999f;
            }
            if (!animated) throw new InvalidDataException("Missing bow movement");
        }
    }
}

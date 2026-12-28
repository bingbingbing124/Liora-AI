using System;
using System.Numerics;

namespace DesktopPet.Core;

// Small, object-local collision envelopes in reference pixels. They follow the
// moving part (book cover, chopsticks, coin) rather than the assembly origin.
public enum GripShape { Free, Block, Round, Rim, Slice, Sticks, Disc, Ball }

public readonly record struct GripVolume(GripShape Shape, Vector3 Size)
{
    public float Clearance(Vector3 p)
    {
        switch (Shape)
        {
            case GripShape.Free: return float.PositiveInfinity;
            case GripShape.Ball: return p.Length() - Size.X;
            case GripShape.Block:
                var q = Vector3.Abs(p) - Size;
                return Vector3.Max(q, Vector3.Zero).Length() + Math.Min(0, Math.Max(q.X, Math.Max(q.Y, q.Z)));
            case GripShape.Round:
                return Math.Max(MathF.Sqrt(p.X * p.X + p.Z * p.Z) - Size.X, Math.Abs(p.Y) - Size.Y);
            case GripShape.Rim:
                return Math.Max(MathF.Sqrt(p.X * p.X + p.Z * p.Z) - Size.X - Size.Z * p.Y, Math.Abs(p.Y) - Size.Y);
            case GripShape.Slice:
                return Math.Max(Math.Max(p.Y, Math.Abs(p.Z) + .25f * p.Y - .28f),
                    (MathF.Sqrt(p.X * p.X + p.Y * p.Y) - 23.8f));
            case GripShape.Sticks:
                float dz = Math.Abs(p.Z) - Size.Z;
                return MathF.Sqrt(p.Y * p.Y + dz * dz) - Size.X;
            case GripShape.Disc:
                return Math.Max(MathF.Sqrt(p.X * p.X + p.Y * p.Y) - Size.X, Math.Abs(p.Z) - Size.Z);
            default: throw new ArgumentOutOfRangeException();
        }
    }
}

public static class FingerContact
{
    // Back off the entire chain, so the distal pad can stop an earlier
    // knuckle from folding through a thin panel. All lengths stay fixed.
    public static Vector3 Limit(GripVolume body, Vector3 joint, Vector3 straight, Vector3 inward,
        Vector3 lengths, Vector3 target, float radius)
    {
        if (body.Shape == GripShape.Free) return target;
        // If the base is already near the surface, don't demand full pad
        // clearance there. Increase the margin continuously towards the PIP.
        float baseGap = Math.Min(radius, body.Clearance(joint));
        const int samples = 12;
        bool Fits(Vector3 angles)
        {
            var p = joint;
            for (int j = 0; j < 3; j++)
            {
                float a = angles[j];
                var step = lengths[j] / samples * (straight * MathF.Cos(a) + inward * MathF.Sin(a));
                for (int i = 0; i < samples; i++)
                {
                    p += step;
                    float needed = j == 0 ? float.Lerp(baseGap, radius, (i + 1) / (float)samples) : radius;
                    if (body.Clearance(p) < needed) return false;
                }
            }
            return true;
        }
        if (Fits(target)) return target;
        var open = new Vector3(-.38f, -.32f, -.27f);
        if (!Fits(open)) return open;
        for (int j = 0; j < 9; j++)
        {
            var mid = (open + target) * .5f;
            if (Fits(mid)) open = mid;
            else target = mid;
        }
        return open;
    }
}

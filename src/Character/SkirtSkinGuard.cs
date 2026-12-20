using System;
using System.Numerics;

namespace DesktopPet.Character;

// Bind-space clearance, measured over the entire finite panel and limb
// segments, not just the (usually much more distant) free end of a panel.
public static class SkirtSkinGuard
{
    public const float FrontLimit = 15 * MathF.PI / 180;
    public static Vector3 Drape(Vector3 origin, Vector3 axis, float length, Vector3 outward, ReadOnlySpan<Capsule> spheres)
    {
        for (int pass = 0; pass < 4; pass++)
            foreach (var sphere in spheres)
            {
                var delta = sphere.A - origin;
                float distance = delta.Length();
                if (sphere.Radius <= 0 || distance <= sphere.Radius ||
                    RestDistance(origin, origin + axis * length, sphere) >= sphere.Radius) continue;
                var pole = delta / distance;
                var tangent = outward - pole * Vector3.Dot(outward, pole);
                if (tangent.LengthSquared() < .00001f) continue;
                float s = MathF.Min(1, 1.005f * sphere.Radius / distance);
                axis = pole * MathF.Sqrt(1 - s * s) + Vector3.Normalize(tangent) * s;
            }
        return axis;
    }
    public static float EffectiveRadius(float configured, float distance) => MathF.Min(configured, distance * .82f);
    public static float RestDistance(Vector3 start, Vector3 end, Capsule limb)
    {
        Vector3 u = end - start, v = limb.B - limb.A, r = start - limb.A;
        float a = u.LengthSquared(), b = Vector3.Dot(u, v), c = v.LengthSquared();
        float d = Vector3.Dot(u, r), e = Vector3.Dot(v, r);
        if (a < 1e-12f) return Vector3.Distance(start, limb.Closest(start));
        if (c < 1e-12f) return Vector3.Distance(limb.A, new Capsule(start, end, 0).Closest(limb.A));
        float det = a * c - b * b;
        float s = det > 1e-12f ? Math.Clamp((b * e - c * d) / det, 0, 1) : 0;
        float t = Math.Clamp((b * s + e) / c, 0, 1);
        s = Math.Clamp((b * t - d) / a, 0, 1);
        return (r + u * s - v * t).Length();
    }
    public static float Pitch(Vector3 v) => MathF.Atan2(v.Z, -v.Y);
    public static Vector3 AtPitch(Vector3 rest, float angle)
    {
        float span = MathF.Sqrt(MathF.Max(0, 1 - rest.X * rest.X));
        return new(rest.X, -span * MathF.Cos(angle), span * MathF.Sin(angle));
    }
    // Work in the hip rest frame. Keep the sewn-in lateral angle and never
    // route a collision normal into vertical translation of the waistband.
    public static Vector3 Front(Vector3 rest, Vector3 desired, float sit, float thigh)
    {
        float neutral = Pitch(rest);
        float seated = Math.Clamp(thigh - .075f, neutral, 85 * MathF.PI / 180);
        float upper = float.Lerp(neutral + FrontLimit, seated, sit);
        // Do not let a sudden turn fold the short hem backwards through
        // a raised knee. This is a pitch bound, not a translating push.
        float edge = Math.Clamp(.65f * thigh + .10f, neutral, neutral + .245f);
        float lower = float.Lerp(edge, seated - .08f, sit);
        float pitch = Math.Clamp(Pitch(desired), lower, MathF.Max(lower, upper));
        return AtPitch(rest, MathF.Min(pitch, 85 * MathF.PI / 180));
    }
    public static Vector3 Flare(Vector3 origin, Vector3 axis, float length, Vector3 lateral, ReadOnlySpan<Capsule> limbs, float padding = 0)
    {
        var initial = axis;
        float adjustment = 0;
        for (int k = 0; k < 8; k++)
        {
            float overlap = 0;
            foreach (var limb in limbs)
                overlap = MathF.Max(overlap, limb.Radius + padding - RestDistance(origin, origin + axis * length, limb));
            if (overlap <= .0001f) break;
            adjustment = MathF.Min(.20f, adjustment + 1.3f * overlap / length);
            axis = Vector3.Normalize(initial + lateral * adjustment);
        }
        return axis;
    }
}

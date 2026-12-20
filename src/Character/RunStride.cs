using System;

namespace DesktopPet.Character;

public static class SprintStride
{
    public const float Speed = RunStride.Speed * 1.6f, Length = .54f, Stance = .31f;
    public static float Advance(float cycle, float distance, float height) => (cycle + distance / (height * Length)) % 1;
    public static float Sweep(float phase) => (.5f * Stance - phase) * Length;
    public static float Bounce(float phase)
    {
        float t = phase % .5f;
        if (t < Stance) return -.009f - .007f * MathF.Sin(t * MathF.PI / Stance);
        float flight = (t - Stance) / (.5f - Stance);
        return -.009f + .044f * 4 * flight * (1 - flight);
    }
    public static (float Thigh, float Flexion, float Toe) Recovery(float phase)
    {
        if (phase < .49f) return Ease((-5, 14, 0), (-21, 91, 37), (phase - Stance) / (.49f - Stance));
        if (phase < .73f) return Ease((-21, 91, 37), (46, 96, 25), (phase - .49f) / .24f);
        if (phase < .89f) return Ease((46, 96, 25), (31, 39, 5), (phase - .73f) / .16f);
        return Ease((31, 39, 5), (17, 14, 0), (phase - .89f) / .11f);
    }
    static (float, float, float) Ease((float X, float Y, float Z) a, (float X, float Y, float Z) b, float phase)
    {
        float t = MotionDynamics.Smooth(phase);
        return (float.Lerp(a.X, b.X, t), float.Lerp(a.Y, b.Y, t), float.Lerp(a.Z, b.Z, t));
    }
}

// Distances are fractions of standing height. One revolution = two steps.
// The support foot sweeps back by exactly the distance the viewport travels.
public static class RunStride
{
    // A short stance leaves half of every step airborne (~0.19 s at 124 px/s,
    // up from ~0.10 s), so the hop stays light instead of being yanked back down.
    public const float Length = .355f, Stance = .25f;
    public const float Speed = 124;
    public static float Advance(float cycle, float distance, float height) => (cycle + distance / (height * Length)) % 1;
    public static float Sweep(float phase) => (.5f * Stance - phase) * Length;
    // Hip height over one step, u = 0 at touchdown and Stance/.5 at toe-off:
    // knees absorb the landing, push off, hang briefly at the apex, then float
    // down, easing off just before touchdown. The dip stays shallow because the
    // boots land nearly under the hips, where a small drop bends the knee a lot. Cubic Hermite keys keep the velocity continuous throughout
    // (no kink at touchdown or toe-off), and every segment is monotonic.
    static readonly (float U, float Y, float Slope)[] hop =
    [
        (0, .0035f, -.10f),
        (.12f, -.0005f, 0),
        (Stance / .5f, .0075f, .17f),
        (.75f, .030f, 0),
        (1, .0035f, -.10f),
    ];
    public static float Bounce(float phase)
    {
        float u = phase % .5f / .5f;
        int i = 0;
        while (i < hop.Length - 2 && u >= hop[i + 1].U) i++;
        var (u0, y0, m0) = hop[i];
        var (u1, y1, m1) = hop[i + 1];
        float span = u1 - u0, t = (u - u0) / span, t2 = t * t, t3 = t2 * t;
        float y = (2 * t3 - 3 * t2 + 1) * y0 + (t3 - 2 * t2 + t) * span * m0 + (3 * t2 - 2 * t3) * y1 + (t3 - t2) * span * m1;
        return -.0048f + y;
    }
    // 0 on the ground, rising to 1 at the apex of each hop.
    public static float Air(float phase)
    {
        float u = phase % .5f / .5f, toeOff = Stance / .5f;
        return u < toeOff ? 0 : MathF.Sin(MathF.PI * (u - toeOff) / (1 - toeOff));
    }
    public static float Swing(float phase) => MathF.Cos((phase + .09f) * MathF.Tau);
    public static float Elbow(float phase) => 105 + 3.5f * Swing(phase);
    // Heel leaves the floor before the thigh accelerates forward. Flexion is
    // measured between the actual shaft directions, not local Euler angles.
    public static (float Thigh, float Flexion, float Toe) Recovery(float phase)
    {
        // Heel tucked higher and the knee lifted a little more for a light skip.
        if (phase < .51f) return Blend((-1, 11, 0), (-8, 64, 28), (phase - Stance) / (.51f - Stance));
        if (phase < .74f) return Blend((-8, 64, 28), (27, 52, 13), (phase - .51f) / .23f);
        if (phase < .89f) return Blend((27, 52, 13), (17, 22, 2), (phase - .74f) / .15f);
        return Blend((17, 22, 2), (13, 10, 0), (phase - .89f) / .11f);
    }
    static (float, float, float) Blend((float X, float Y, float Z) a, (float X, float Y, float Z) b, float phase)
    {
        float t = MotionDynamics.Smooth(phase);
        return (float.Lerp(a.X, b.X, t), float.Lerp(a.Y, b.Y, t), float.Lerp(a.Z, b.Z, t));
    }
}

using System;
using System.Numerics;

namespace DesktopPet.Character;

// Independent of body idle clips and gaze timers. X is anatomical left,
// Y is up, Z is forward. All equilibrium directions lie in the sagittal plane.
public sealed class TailBrain
{
    readonly Random random;
    float clock, next, age = 10, duration;
    int gesture;
    public int Gestures { get; private set; }
    public float TimeToNext => next;
    public const float Period = 4.8f;
    public TailBrain(int? seed = null)
    {
        random = seed.HasValue ? new Random(seed.Value) : new Random();
        next = 6 + 6 * random.NextSingle();
    }
    float wag;
    public void StopHappy() => wag = 0;
    public void Happy() => wag = 2.2f;
    public void Advance(float dt, bool relaxed)
    {
        clock = (clock + dt) % Period;
        wag = MathF.Max(0, wag - dt);
        age += dt;
        if (!relaxed) { age = 10; return; }
        next -= dt;
        if (next > 0) return;
        gesture = random.Next(3);
        duration = 1.45f + random.NextSingle() * 1.25f;
        next = 6 + 6 * random.NextSingle();
        age = 0;
        Gestures++;
    }
    public static Vector3 Neutral(float u)
    {
        float down = .38f + .55f * MathF.Sin(MathF.PI * u) - .52f * MotionDynamics.Smooth((u - .66f) / .34f);
        return new(0, -MathF.Sin(down), -MathF.Cos(down));
    }
    public Vector3 Direction(float u, float relaxed, float hang, float delight = 0, float wary = 0)
    {
        var aim = Neutral(u);
        float phase = MathF.Tau * clock / Period;
        float wave = .78f * MathF.Sin(phase - u * 2.65f) + .39f * MathF.Sin(phase - u * 7.2f);
        aim.X = (.18f + .82f * relaxed) * wave;
        if (age < duration && relaxed > 0)
        {
            float t = age / duration;
            float envelope = MathF.Pow(MathF.Sin(t * MathF.PI), 2) * relaxed;
            float curl = gesture switch
            {
                0 => 1.18f * MotionDynamics.Smooth((u - .58f) / .42f),
                1 => .48f * MathF.Sin(t * MathF.Tau - u * 2.1f) * u,
                _ => 2.35f * MotionDynamics.Smooth((u - .46f) / .54f)
            };
            aim = Vector3.Transform(aim, Quaternion.CreateFromAxisAngle(Vector3.UnitX, envelope * curl));
        }
        if (wag <= 0)
        {
            aim.X *= 1 - .72f * wary;
            aim.X += delight * .42f * MathF.Sin(phase * 3 - u * 4);
            aim.Y += u * (.31f * delight - .19f * wary);
        }
        if (wag > 0)
        {
            float joy = MathF.Sin(MathF.PI * wag / 2.2f);
            aim.X += joy * (.38f + u * .6f) * MathF.Sin(13 * wag + 3 * u);
            aim.Y += .48f * u * joy;
        }
        aim.X *= 1 - hang;
        return Vector3.Normalize(aim);
    }
}

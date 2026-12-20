using System;
using System.Numerics;

namespace DesktopPet.Character;

// One stroke is one change of grip. Integrate the displacement analytically
// so that dropped frames cannot desynchronize hands and the climbing anchor.
public readonly record struct ClimbStroke(float Height, float Left, float Right, float WeightShift)
{
    public const float Seconds = .43f;
    public const float Rise = 106 * Seconds;
    public static ClimbStroke At(float time)
    {
        float cycles = time / Seconds;
        int step = (int)cycles;
        float t = cycles - step;
        float side = (step & 1) == 0 ? 1 : -1;
        float pull = MotionDynamics.Smooth(t / .72f);
        float transfer = MotionDynamics.Smooth((t - .48f) / .52f);
        float height = (step + .96f * pull + .04f * t) * Rise;
        // The high hand closes in as the body rises; the other reaches
        // above it during the pause. The opposite knee drives the step.
        return new(height, side > 0 ? 1 - pull : transfer, side > 0 ? transfer : 1 - pull, side * (1 - 2 * transfer));
    }
}

// Angle from downward vertical towards the model's forward direction. This
// is a fixed stance flexion curve, not a scene/desktop contact or ray solver.
public readonly record struct KneeBend(float Thigh, float Shin)
{
    public static KneeBend At(Vector2 upper, Vector2 lower, float sink)
    {
        float a = upper.Length(), b = lower.Length();
        if (a < .0001f || b < .0001f || sink <= 0) return default;
        var goal = upper + lower - new Vector2(sink, 0);
        float d = Math.Clamp(goal.Length(), MathF.Abs(a - b) + .00001f, a + b);
        float angle = MathF.Atan2(goal.Y, goal.X);
        float Offset(float x, float y) => MathF.Acos(Math.Clamp((x * x + d * d - y * y) / (2 * x * d), -1, 1));
        return new(angle + Offset(a, b) - MathF.Atan2(upper.Y, upper.X),
            angle - Offset(b, a) - MathF.Atan2(lower.Y, lower.X));
    }
}

// Absolute segment deflections in radians. Differences between adjacent
// segments become local rotations; never sum a chain of absolute angles.
public sealed class MotionDynamics
{
    struct Spring
    {
        public float Value;
        float velocity;
        public void Step(float target, float frequency, float damping, float dt)
        {
            velocity += ((target - Value) * frequency * frequency - 2 * damping * frequency * velocity) * dt;
            Value += velocity * dt;
        }
    }
    Spring chest, pelvis, thigh, shin, wing, hair, airPitch, bank, lift;
    public float Chest => chest.Value;
    public float Pelvis => pelvis.Value;
    public float Thigh => thigh.Value;
    public float Shin => shin.Value;
    public float Wing => wing.Value;
    public float Hair => hair.Value;
    public float Pitch => airPitch.Value;
    public float Bank => bank.Value;
    public float Vertical => lift.Value;
    public float Drag { get; private set; }
    public float Air { get; private set; }
    public float Trot { get; private set; }
    public float Climb { get; private set; }
    public static float Smooth(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }
    public void Advance(float dt, Vector2 velocity, float swing, bool dragging, bool airborne, bool climbing, float speed)
    {
        dt = Math.Clamp(dt, 0, .1f);
        float Blend(float value, float target, float rate) => float.Lerp(value, target, 1 - MathF.Exp(-dt * rate));
        Drag = Blend(Drag, dragging ? 1 : 0, 18);
        Air = Blend(Air, airborne ? 1 : 0, 16);
        Trot = Blend(Trot, Smooth((speed - 74) / (RunStride.Speed - 74)), 11);
        Climb = Blend(Climb, climbing ? 1 : 0, 14);
        float x = MathF.Tanh(velocity.X / 850), y = MathF.Tanh(velocity.Y / 800);
        float drive = dragging ? x * .34f + swing * .32f : airborne ? x * .18f : 0;
        int count = Math.Max(1, (int)MathF.Ceiling(dt * 240));
        float h = dt / count;
        for (int i = 0; i < count; i++)
        {
            chest.Step(drive, 31, .82f, h);
            pelvis.Step(chest.Value, 23, .68f, h);
            thigh.Step(pelvis.Value, 19, .62f, h);
            shin.Step(thigh.Value, 16, .59f, h);
            wing.Step(pelvis.Value, 15, .62f, h);
            hair.Step(wing.Value, 12, .62f, h);
            lift.Step(airborne || dragging ? y : 0, 17, .79f, h);
            airPitch.Step(airborne ? y * .33f : 0, 19, .85f, h);
            bank.Step(airborne ? x * .24f : 0, 17, .8f, h);
        }
    }
}

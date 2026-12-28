using System;
using System.Numerics;
using System.Collections.Generic;
using DesktopPet.Character;

namespace DesktopPet.Core;

public enum GrabPart { Body, LeftHand, RightHand, LeftFoot, RightFoot, Tail }

// All offsets refer to the pet centre at mouse-down, in logical pixels.
public readonly record struct GripHit(GrabPart Part, Vector2 Root, Vector2 End, float Reach, int Link = -1)
{
    public bool Leg => Part is GrabPart.LeftFoot or GrabPart.RightFoot;
    public bool Left => Part is GrabPart.LeftHand or GrabPart.LeftFoot;
}
public readonly record struct PickBone(GripHit Hit, Vector2 A, Vector2 B, float Radius, float Depth)
{
    public static GripHit Nearest(IEnumerable<PickBone> bones, Vector2 mouse)
    {
        float best = float.PositiveInfinity, z = float.NegativeInfinity;
        GripHit selected = default;
        foreach (var bone in bones)
        {
            var ab = bone.B - bone.A;
            float t = Math.Clamp(Vector2.Dot(mouse - bone.A, ab) / MathF.Max(.0001f, ab.LengthSquared()), 0, 1);
            float d = Vector2.Distance(mouse, bone.A + t * ab);
            if (d > bone.Radius) continue;
            float score = d / bone.Radius;
            // At a screen crossing, favour the visible (nearer) segment.
            if (score > best + .13f || MathF.Abs(score - best) <= .13f && bone.Depth <= z) continue;
            best = score;
            selected = bone.Hit;
            z = bone.Depth;
        }
        return selected;
    }
}

public sealed partial class PetMotion
{
    Vector2 pressedAt, endBias, hangOffset;
    float inverted, liftAge;
    Suspension suspension;
    float releaseTime, releaseDuration, releaseAngle, releaseSpeed;
    internal float ReleasedPoseWeight => releaseDuration > 0 && !Grounded
        ? 1 - MotionDynamics.Smooth(releaseTime / MathF.Min(.16f, releaseDuration)) : 0;
    public float TorsoLag => suspension.TorsoLag;
    public float HeadLag => suspension.HeadLag;
    public float LegLag => suspension.LegLag;
    public float Struggle => suspension.Struggle;
    public float TailLook => suspension.Look;
    bool InverseGrip => Grip.Leg || Grip.Part == GrabPart.Tail;
    public GripHit Grip { get; private set; }
    public float GrabResistance { get; set; } = 1;
    public float Inversion => inverted;
    public float Swing => Angle - HangAngle;
    float HangAngle => (Grip.Left ? -1 : 1) * 3.05f * inverted;
    public Vector2 GripTarget { get; private set; }
    public Vector2 PullVector => Dragging ? (lastPoint - pressedAt) / StandHeight : default;
    public bool LimbHeld => Dragging && Grip.Part != GrabPart.Body;
    // Lifted by a foot or by the tail she turns upside down.
    public bool HangingInverted => LimbHeld && !Grounded && InverseGrip;

    void ClearGrip()
    {
        Grip = default;
        inverted = liftAge = 0;
        suspension = default;
        releaseTime = releaseDuration = 0;
        endBias = hangOffset = default;
    }
    void StartGrip(Vector2 cursor, GripHit hit)
    {
        ClearGrip();
        Grip = hit;
        pressedAt = cursor;
        endBias = Center + hit.End - cursor;
        GripTarget = cursor + endBias;
        if (hit.Part != GrabPart.Body && Grounded && PeekHandle == 0 && !Climbing) return;
        EndPeek();
        ClearSupport();
        Grounded = false;
        hangOffset = hit.End;
    }
    void DragLimb(Vector2 cursor, float dt, float swing)
    {
        var delta = cursor - pressedAt;
        var target = cursor + endBias;
        if (Grounded)
        {
            // Leave room for the pelvis to lower as she braces against an upward pull.
            float padding = Grip.Part == GrabPart.Tail ? Math.Clamp(delta.Y, -.022f * StandHeight, 0)
                : StandHeight * (Grip.Leg ? .062f : .067f);
            float reach = Vector2.Distance(target, Center + Grip.Root);
            // A foot or the tail pulled well up lifts her off her feet.
            bool liftLeg = (Grip.Leg || Grip.Part == GrabPart.Tail) && delta.Y < -.305f * StandHeight;
            bool tailLimit = Grip.Part == GrabPart.Tail && Vector2.Distance(Center, target) > ViewportHalf - .11f * StandHeight;
            if (!liftLeg && !tailLimit && reach <= Grip.Reach + padding)
            {
                GripTarget = target;
                Angle = angularSpeed = 0;
                return;
            }
            hangOffset = target - Center;
            ClearSupport();
            Grounded = false;
        }
        liftAge += dt;
        if (InverseGrip)
        {
            // The part beyond the cursor adds no length to the load-bearing chain.
            float span = MathF.Max(0, Grip.Reach - endBias.Y);
            float length = StandHeight * .17f + MathF.Min(span, ViewportHalf - .18f * StandHeight);
            if (Grip.Part == GrabPart.Tail) length += .18f * span;
            var drive = Math.Clamp((-delta.Y / StandHeight - .13f) / .32f, .22f, 1);
            suspension.Step(dt, lastVelocity, StandHeight, length, settings.Gravity * UserScale,
                Math.Clamp(GrabResistance, .6f, 1.5f), drive);
            inverted = suspension.Inversion;
            swing = suspension.Swing;
        }
        Angle = HangAngle + swing;
        GripTarget = cursor + Rotate(endBias, Angle);
        // Ease the loaded hand above the shoulder. Preserve the clicked
        // offset while the body rotates about the ankle, not its own hips.
        var axis = Grip.Leg || Grip.Part == GrabPart.Tail ? new Vector2(0, 1) :
            new Vector2(Grip.Left ? .28f : -.28f, -.935f);
        var suspended = Grip.Root + axis * MathF.Min(Grip.Reach * (Grip.Leg ? .99756f : .96f), ViewportHalf - .19f * StandHeight);
        if (Grip.Part == GrabPart.Tail)
        {
            float max = ViewportHalf - StandHeight * .12f;
            suspended /= MathF.Max(1, suspended.Length() / max);
        }
        var offset = Vector2.Lerp(hangOffset, suspended, 1 - MathF.Exp(-12 * liftAge));
        var center = GripTarget - Rotate(offset, Angle);
        SetLimits(center);
        Center = Vector2.Clamp(center, Lower, Upper);
    }

    // Keep the roll continuous on release. Finish turning upright before the
    // expected floor contact, leaving the existing collision response in charge.
    void ReleaseInverted(float rollSpeed)
    {
        float v = Velocity.Y, g = settings.Gravity;
        float drop = MathF.Max(0, Upper.Y - Center.Y);
        float flight = (MathF.Sqrt(v * v + 2 * g * drop) - v) / g;
        releaseDuration = Math.Clamp(.85f * flight, .08f, .36f);
        releaseAngle = Angle;
        releaseSpeed = Math.Clamp(rollSpeed, -5, 5);
    }

    void RecoverRoll(float dt)
    {
        if (releaseTime >= releaseDuration || Grounded)
        {
            Angle *= MathF.Exp(-12 * dt);
            releaseDuration = 0;
            return;
        }
        releaseTime += dt;
        float u = MathF.Min(1, releaseTime / releaseDuration);
        Angle = (1 - u) * (1 - u) * ((1 + 2 * u) * releaseAngle + u * releaseDuration * releaseSpeed);
    }
}

// Screen-space pendulum under an accelerating grip. Substep both the load
// and its followers so a change in input cadence does not change their order.
struct Suspension
{
    Vector2 velocity;
    float angle, speed, flipSpeed;
    float trunk, trunkSpeed, head, headSpeed, leg, legSpeed;
    public float Inversion { get; private set; }
    public float Swing => .94f * MathF.Tanh(angle / .94f);
    public float Speed => speed * (1 - Swing * Swing / (.94f * .94f));
    public float TorsoLag => .44f * MathF.Tanh((trunk - Swing) / .55f);
    public float HeadLag => .25f * MathF.Tanh((head - trunk) / .38f);
    public float LegLag => .38f * MathF.Tanh((leg - Swing) / .55f);
    public float Struggle { get; private set; }
    public float Look { get; private set; }

    public void Step(float dt, Vector2 input, float height, float length, float gravity, float resistance, float lift)
    {
        if (dt <= 0) return;
        int count = (int)MathF.Ceiling(dt * 240);
        float h = dt / count;
        float omega = MathF.Sqrt(gravity / length);
        var limited = input / MathF.Max(1, input.Length() / (height * 8));
        for (int i = 0; i < count; i++)
        {
            // The tangential impulse depends on the change of pivot velocity.
            var impulse = (limited - velocity) * (1 - MathF.Exp(-h * 55));
            velocity += impulse;
            float a = Swing;
            speed += (impulse.X * MathF.Cos(a) + impulse.Y * MathF.Sin(a)) / length;
            speed -= h * (omega * omega * angle + omega * .94f * resistance * speed);
            angle += speed * h;
            Inversion = Follow(Inversion, ref flipSpeed, lift, 15, 1, h);
            trunk = Follow(trunk, ref trunkSpeed, Swing, 17, .76f, h);
            head = Follow(head, ref headSpeed, trunk, 15, .73f, h);
            leg = Follow(leg, ref legSpeed, Swing, 12, .66f, h);
            float effort = MathF.Min(1, velocity.Length() / (height * 3) + .09f * MathF.Abs(Speed));
            Struggle = float.Lerp(Struggle, effort, 1 - MathF.Exp(-h * (effort > Struggle ? 12 : 3)));
            Look = float.Lerp(Look, MathF.Tanh(2.4f * trunk), 1 - MathF.Exp(-h * 6));
        }
    }

    static float Follow(float value, ref float rate, float goal, float frequency, float damping, float h)
    {
        rate += h * frequency * (frequency * (goal - value) - 2 * damping * rate);
        return value + h * rate;
    }
}

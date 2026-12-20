using System;
using System.Numerics;
using System.Collections.Generic;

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
    public GripHit Grip { get; private set; }
    public float GrabResistance { get; set; } = 1;
    public float Inversion => inverted;
    public float Swing => Angle - HangAngle;
    float HangAngle => (Grip.Left ? -1 : 1) * 3.05f * inverted;
    public Vector2 GripTarget { get; private set; }
    public Vector2 PullVector => Dragging ? (lastPoint - pressedAt) / StandHeight : default;
    public bool LimbHeld => Dragging && Grip.Part != GrabPart.Body;
    // Lifted by a foot or by the tail she turns upside down.
    public bool HangingInverted => LimbHeld && !Grounded && (Grip.Leg || Grip.Part == GrabPart.Tail);

    void ClearGrip()
    {
        Grip = default;
        inverted = liftAge = 0;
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
        float padding = StandHeight * (Grip.Leg ? .062f : Grip.Part == GrabPart.Tail ? .09f : .067f);
        if (Grounded)
        {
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
        if (Grip.Leg || Grip.Part == GrabPart.Tail)
        {
            float inversion = Math.Clamp((-delta.Y / StandHeight - .13f) / .32f, .22f, 1);
            inverted = float.Lerp(inverted, inversion, 1 - MathF.Exp(-9 * dt));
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
}

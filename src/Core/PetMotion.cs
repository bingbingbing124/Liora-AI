using System;
using System.Collections.Generic;
using System.Numerics;
using DesktopPet.Character;

namespace DesktopPet.Core;

public sealed class ThrowHistory
{
    readonly Queue<(double Time, Vector2 Point)> samples = new();
    public void Reset(double time, Vector2 point) { samples.Clear(); Add(time, point); }
    public void Add(double time, Vector2 point)
    {
        samples.Enqueue((time, point));
        while (samples.Count > 1 && samples.Peek().Time < time - .100001) samples.Dequeue();
    }
    public Vector2 Release(double time, Vector2 point, float limit)
    {
        Add(time, point);
        var first = samples.Peek();
        if (time - first.Time < .008) return Vector2.Zero;
        var velocity = (point - first.Point) / (float)(time - first.Time);
        return velocity / MathF.Max(1, velocity.Length() / limit);
    }
}

public sealed partial class PetMotion
{
    readonly AppSettings settings;
    Vector2 half;
    readonly ThrowHistory history = new();
    Vector2 grab, lastPoint, lastVelocity;
    double lastTime;
    float angularSpeed, springSpeed, retainedImpact;
    public float ViewportHalf => settings.ViewportSize * .5f * UserScale;
    public float UserScale { get; private set; } = 1;
    public float Recovery { get; private set; }
    public Vector2 Center { get; private set; }
    public Vector2 Velocity { get; private set; }
    public float Angle { get; private set; }
    public Vector2 GrabOffset => grab;
    public Vector2 DragVelocity => lastVelocity;
    public float LandingCompression { get; private set; }
    public bool Dragging { get; private set; }
    public bool Grounded { get; private set; }
    public float ImpactSpeed { get; private set; }
    public bool Tumbling { get; private set; }
    public Vector2 Upper { get; private set; }
    public Vector2 Lower { get; private set; }
    // Easter egg: count fast swings in alternating directions while lifted.
    // Three or more and she lands dizzy, then flops into a duck sit.
    int shakeSegments, shakeSign;
    bool dizzyPending;

    public PetMotion(AppSettings settings, float aspect, Vector2 workSize, Func<float>? fallRoll = null)
    {
        this.settings = settings;
        roll = fallRoll ?? Random.Shared.NextSingle;
        half = new Vector2(aspect, 1) * (settings.CharacterHeight * .5f);
        Lower = half;
        ResizeWorkArea(workSize);
        Recall();
    }
    public void ResizeWorkArea(Vector2 size) => Upper = Vector2.Max(half, size - half);
    public void Recall()
    {
        ClearPlay();
        EndHabit();
        CancelRoute();
        EndPeek();
        ClearGrip();
        ClearSupport();
        ignore = 0;
        surprise = 0;
        Mode = Travel.Stand;
        if (desktop != null)
        {
            var work = desktop.Primary.Work;
            path = work.X;
            Center = Vector2.Max(work.Min + half, work.Max - half - new Vector2(60, 0));
            SetLimits(Center);
        }
        else Center = new(MathF.Max(half.X, Upper.X - 60), Upper.Y);
        Velocity = Vector2.Zero;
        LandingCompression = Recovery = retainedImpact = springSpeed = Angle = angularSpeed = ImpactSpeed = 0;
        Dragging = Tumbling = false;
        Grounded = true;
    }
    static Vector2 Rotate(Vector2 v, float a) => Vector2.Transform(v, Matrix3x2.CreateRotation(a));
    public void Grab(Vector2 cursor, double now, GripHit hit = default)
    {
        ClearPlay();
        EndHabit();
        CancelRoute();
        StartGrip(cursor, hit);
        ignore = 0;
        surprise = 0;
        grab = Rotate(cursor - Center, -Angle);
        lastPoint = cursor;
        lastTime = now;
        history.Reset(now, cursor);
        shakeSegments = shakeSign = 0;
        dizzyPending = false;
        Velocity = lastVelocity = Vector2.Zero;
        Tumbling = false;
        Dragging = true;
        LandingCompression = Recovery = retainedImpact = springSpeed = angularSpeed = 0;
    }
    public void Drag(Vector2 cursor, double now)
    {
        if (!Dragging) return;
        history.Add(now, cursor);
        float dt = (float)(now - lastTime);
        if (dt > .001f)
        {
            var v = (cursor - lastPoint) / dt;
            // Pivot acceleration drives a damped, forced pendulum; clockwise in screen space.
            float step = MathF.Min(dt, .05f);
            if (!InverseGrip)
            {
                float acceleration = Math.Clamp((v.X - lastVelocity.X) / dt, -18000, 18000);
                float length = MathF.Max(60, half.Y * .55f - grab.Y);
                float swing = Swing;
                float damping = 5.5f * (.8f + .2f * GrabResistance);
                angularSpeed += step * ((acceleration * MathF.Cos(swing) - settings.Gravity * MathF.Sin(swing)) / length - damping * angularSpeed);
                Angle = HangAngle + Math.Clamp(swing + step * angularSpeed, -.62f, .62f);
            }
            lastPoint = cursor; lastVelocity = v; lastTime = now;
            if (!Grounded && MathF.Abs(v.X) > 1.2f * StandHeight && Math.Sign(v.X) != shakeSign)
            {
                shakeSign = Math.Sign(v.X);
                shakeSegments++;
            }
        }
        if (LimbHeld) { DragLimb(cursor, Math.Clamp(dt, 0, .05f), Swing); return; }
        var target = cursor - Rotate(grab, Angle);
        SetLimits(target);
        Center = Vector2.Clamp(target, Lower, Upper);
    }
    public void CancelGrab()
    {
        ClearGrip();
        Dragging = false;
        Velocity = default;
        tryClimb = false;
    }
    public void Release(Vector2 cursor, double now)
    {
        if (!Dragging) return;
        Drag(cursor, now);
        if (LimbHeld && Grounded) { CancelGrab(); return; }
        Velocity = history.Release(now, cursor, settings.MaxThrowSpeed);
        bool invertedRelease = HangingInverted;
        float rollSpeed = suspension.Speed;
        if (invertedRelease && Velocity != Vector2.Zero)
        {
            var radius = Center - GripTarget;
            var carried = Velocity + new Vector2(-radius.Y, radius.X) * (.35f * rollSpeed);
            Velocity = carried / MathF.Max(1, carried.Length() / settings.MaxThrowSpeed);
        }
        dizzyPending = shakeSegments >= 3;
        ClearGrip();
        if (invertedRelease) ReleaseInverted(rollSpeed);
        Tumbling = Velocity.Length() > 1450;
        Dragging = false;
        tryClimb = true;
    }
    public void Step(float elapsed)
    {
        float incoming = TravelSpeed;
        travelDistance = TravelSpeed = ImpactSpeed = 0;
        if (Busy && AdvancePlay(Math.Clamp(elapsed, 0, .1f))) return;
        if (Dragging)
        {
            if (Grounded) UpdateSupport(elapsed);
            return;
        }
        if (PeekHandle != 0 && UpdatePeek(Math.Clamp(elapsed, 0, .1f))) return;
        UpdateSupport(elapsed);
        AdvanceHabit(elapsed);
        if (Climbing) return;
        if (AdvancePointer(Math.Clamp(elapsed, 0, .1f), incoming)) return;
        if (AdvanceRoute(Math.Clamp(elapsed, 0, .1f))) return;
        // Substep even on slow machines to keep spring, collisions and friction stable.
        for (float left = Math.Clamp(elapsed, 0, .1f); left > 0; left -= 1f / 120)
        {
            float dt = MathF.Min(left, 1f / 120);
            Recovery = MathF.Max(0, Recovery - dt);
            springSpeed += (-settings.Stiffness * LandingCompression - settings.Damping * springSpeed) * dt;
            LandingCompression = Math.Clamp(LandingCompression + springSpeed * dt, -.10f, .22f);
            // Flight banks through the spine rather than spinning the whole viewport rig.
            RecoverRoll(dt);
            var v = Velocity;
            if (Grounded)
            {
                v.X *= MathF.Exp(-8 * dt);
                if (MathF.Abs(v.X) < 1) v.X = 0;
                if (anchor.Handle == 0) Center = Vector2.Clamp(new(Center.X, Upper.Y), Lower, Upper);
            }
            else Fall(ref v, dt);
            var p = Center + v * dt;
            if (Grounded) Patrol(ref p, v, dt);
            else SetLimits(p);
            if ((p.X <= Lower.X && v.X < 0) || (p.X >= Upper.X && v.X > 0)) v.X *= -settings.Restitution;
            if (p.Y <= Lower.Y && v.Y < 0) v.Y *= -settings.Restitution;
            var ledge = !Grounded && v.Y >= 0 ? Landing(p) : null;
            if ((ledge != null || p.Y >= Upper.Y) && !Grounded && v.Y >= 0)
            {
                ImpactSpeed = MathF.Max(ImpactSpeed, v.Y);
                retainedImpact = MathF.Max(retainedImpact, v.Y);
                v.X *= .72f;
                // Flexion absorbs most vertical energy. Only a hard fling gets
                // a small rebound; wall/ceiling restitution is unchanged.
                v.Y = Tumbling ? -v.Y * settings.Restitution * .35f : 0;
                Grounded = -v.Y < 135;
                p.Y = ledge?.Y - half.Y ?? Upper.Y;
                if (Grounded)
                {
                    LandAfterTug();
                    if (dizzyPending && Habit == Habit.None)
                    {
                        Habit = Habit.Dizzy;
                        HabitTime = 0;
                        Mode = Travel.Stand;
                    }
                    dizzyPending = false;
                    EndPounce();
                    // The spring acts on the skeleton while the feet are in
                    // contact, never on a still-airborne first bounce.
                    if (retainedImpact > 100)
                    {
                        Recovery = Math.Clamp(.24f + retainedImpact * .00021f, .32f, .52f);
                        springSpeed = MathF.Max(springSpeed, MathF.Min(4.4f, retainedImpact * .0034f));
                    }
                    retainedImpact = 0;
                    eligible = Gliding = false;
                    LiftAcceleration = 0;
                    v.Y = 0;
                    ignore = 0;
                    if (ledge is { } edge)
                    {
                        path = edge.Span;
                        p.X = Math.Clamp(p.X, path.Start, MathF.Max(path.Start, path.End - .01f));
                        anchor.Attach(Array.Find(desktop!.Windows, w => w.Handle == edge.Handle), new(p.X, edge.Y));
                    }
                    else if (desktop != null) path = desktop.Nearest(p).Work.X;
                }
                Tumbling = false;
                Angle = 0;
            }
            Velocity = v;
            Center = Vector2.Clamp(p, Lower, Upper);
        }
        TravelSpeed = elapsed > 0 ? MathF.Min(Mode == Travel.FastRun ? SprintStride.Speed : RunStride.Speed, travelDistance / (elapsed * UserScale)) : 0;
        pauseForScale = MathF.Max(0, pauseForScale - elapsed);
    }
}

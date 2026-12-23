using System;
using System.Numerics;
using DesktopPet.Character;

namespace DesktopPet.Core;

public enum PouncePhase { None, Tracking, Grab, Jump, Fly, Touch, Return }

public sealed partial class PetMotion
{
    public PouncePhase Pounce { get; private set; }
    public Vector2 PointerTarget { get; private set; }
    public bool WingPounce { get; private set; }
    public bool GrabbingPointer => Pounce == PouncePhase.Grab;
    public bool Reaching => GrabbingPointer || Pounce is PouncePhase.Jump or PouncePhase.Fly or PouncePhase.Touch;
    public float ReachBlend { get; private set; }
    public float Tap => GrabbingPointer ? MotionDynamics.Smooth((pounceTime - .24f) / .10f)
        * (1 - MotionDynamics.Smooth((pounceTime - .34f) / .12f)) : 0;
    float pounceTime, ascentDuration, headOffset, runSpeed;
    Vector2 takeoff, summit, previousPointer, pointerSpeed;
    nint jumpSupport;
    bool PointerFlying => WingPounce && Pounce is PouncePhase.Fly or PouncePhase.Touch;

    // Rest lengths to the fingertip at 100%, left in X and right in Y.
    const float FallbackArmRatio = .31f;
    const float ReachFraction = .72f;
    const float MinimumGap = 35;
    Vector2 armLengths;
    public void SetArmLengths(Vector2 lengths) => armLengths = lengths;
    public float GrabDistance(int facing)
    {
        float length = facing > 0 ? armLengths.X : armLengths.Y;
        if (length <= 0) length = FallbackArmRatio * settings.CharacterHeight;
        return MathF.Max(MinimumGap, ReachFraction * length * UserScale);
    }

    // Distances are expressed at 100% scale. Enter the cone at its shallow
    // boundary. For very high/low targets use the nearest diagonal available.
    static (float Min, float Max) LaunchBand(float above)
    {
        float near = above / MathF.Tan(65 * MathF.PI / 180);
        float far = above / MathF.Tan(35 * MathF.PI / 180);
        // Keep a small capture band when the angle and distance limits
        // barely overlap, so a moving target cannot hold us one pixel short.
        return (Math.Clamp(near, 80, 216), Math.Clamp(far, 84, 220));
    }
    public static PouncePhase PointerAction(float dx, float above, float standoff = ReachFraction * FallbackArmRatio * 270)
    {
        float gap = MathF.Abs(dx);
        if (above <= 40) return above >= -116 && gap >= standoff && gap <= standoff + 1.5f ? PouncePhase.Grab : PouncePhase.None;
        var band = LaunchBand(above);
        if (gap < band.Min || gap > band.Max) return PouncePhase.None;
        return above <= 260 ? PouncePhase.Jump : PouncePhase.Fly;
    }

    bool visualPounce;
    public bool ChasePointer(Vector2 position, float headY, bool visualOnly = false)
    {
        if (!Chase(position.X)) return false;
        visualPounce = visualOnly;
        Pounce = PouncePhase.Tracking;
        previousPointer = position;
        TrackPointer(position, headY);
        return true;
    }
    public void TrackPointer(Vector2 position, float headY)
    {
        // Only sample real input. The cursor is never captured or moved.
        if (GrabbingPointer)
        {
            float gap = (position.X - Center.X) * Facing;
            float range = GrabDistance(Facing);
            if (gap >= MathF.Max(MinimumGap, range * .93f) && gap <= range * 1.07f &&
                Vector2.Distance(position, PointerTarget) < .1f * StandHeight) PointerTarget = position;
            return;
        }
        if (Pounce != PouncePhase.Tracking) return;
        PointerTarget = position;
        headOffset = Center.Y - headY;
    }
    void EndPounce()
    {
        visualPounce = false;
        Pounce = PouncePhase.None;
        WingPounce = false;
        pounceTime = ReachBlend = runSpeed = 0;
        pointerSpeed = default;
        jumpSupport = 0;
    }
    bool ApproachPointer(float dt, float incoming)
    {
        if (!Grounded) { EndPounce(); chaseX = null; return false; }
        var sample = (PointerTarget - previousPointer) / MathF.Max(dt, .001f);
        previousPointer = PointerTarget;
        pointerSpeed = sample.Length() > 3 * StandHeight ? default :
            Vector2.Lerp(pointerSpeed, sample, 1 - MathF.Exp(-dt * 14));
        float unit = StandHeight / 270;
        float dx = (PointerTarget.X - Center.X) / unit;
        float above = (Center.Y - headOffset - PointerTarget.Y) / unit;
        float lo = MathF.Max(Lower.X, path.Start + FootInset), hi = MathF.Min(Upper.X, path.End - FootInset);
        if (lo > hi) { EndPounce(); chaseX = null; Mode = Travel.Stand; return false; }
        int sign = dx == 0 ? (Center.X - lo >= hi - Center.X ? 1 : -1) : Math.Sign(dx);
        float standoff = GrabDistance(sign);
        var action = PointerAction(dx, above, standoff / unit);
        bool elevated = above > 40;
        if (action == PouncePhase.None)
        {
            // A target already overhead needs a run-up on the open side.
            bool groundTarget = !elevated && above >= -116;
            var band = LaunchBand(above);
            bool tooClose = MathF.Abs(dx) < (elevated ? band.Min : groundTarget ? standoff / unit : 35);
            // Aim inside the cone. Stopping at its moving outer
            // boundary would let a receding cursor outrun the launch test.
            float gap = elevated ? .5f * (band.Max + band.Min) * unit : groundTarget ? standoff : 0;
            float x = PointerTarget.X - sign * gap;
            if (elevated && tooClose && (x < lo || x > hi))
            {
                float other = PointerTarget.X + sign * gap;
                if (MathF.Abs(Math.Clamp(other, lo, hi) - PointerTarget.X) >
                    MathF.Abs(Math.Clamp(x, lo, hi) - PointerTarget.X)) x = other;
            }
            float goal = Math.Clamp(x, lo, hi);
            // A low target must stay on the same side even on a short ledge.
            float room = (PointerTarget.X - goal) * sign;
            if (groundTarget && (room < MinimumGap || MathF.Abs(room - standoff) > 3 * unit))
            { EndPounce(); chaseX = null; Mode = Travel.Stand; return false; }
            if (MathF.Abs(goal - Center.X) > .001f)
            {
                chaseX = goal;
                if (tooClose) Mode = Travel.FastRun;
                else if (Mode == Travel.Stand) Mode = Travel.LightJog;
                return false;
            }
            // A short ledge can limit the run-up. Keep both feet on it.
            if (elevated && MathF.Abs(dx) is > .01f and <= 220.01f) action = above <= 260 ? PouncePhase.Jump : PouncePhase.Fly;
            else if (groundTarget) action = PouncePhase.Grab;
            else { EndPounce(); chaseX = null; Mode = Travel.Stand; return false; }
        }
        Mode = Travel.Stand;
        chaseX = null;
        direction = sign;
        pounceTime = 0;
        if (action == PouncePhase.Grab)
        {
            Pounce = action;
            return true;
        }
        WingPounce = action == PouncePhase.Fly;
        takeoff = Center;
        jumpSupport = anchor.Handle;
        runSpeed = incoming * UserScale;
        float Duration(float rise) => WingPounce ? MathF.Max(.45f, rise / (1.3f * StandHeight)) :
            MathF.Sqrt(2 * rise / settings.Gravity);
        float time = Duration(MathF.Max(0, Center.Y - PointerTarget.Y - .461f * StandHeight));
        var lead = pointerSpeed * MathF.Min(.48f, time);
        PointerTarget += lead / MathF.Max(1, lead.Length() / (.15f * StandHeight));
        float y = MathF.Min(Center.Y - .125f * StandHeight, PointerTarget.Y + .461f * StandHeight);
        summit = Vector2.Clamp(new(PointerTarget.X, y), Lower, Upper);
        ascentDuration = Duration(MathF.Max(0, takeoff.Y - summit.Y));
        if (ascentDuration < .02f) { EndPounce(); return false; }
        ClearSupport();
        Grounded = false;
        WingPhase = 0;
        Pounce = action;
        return true;
    }
    bool AdvancePointer(float dt, float incoming)
    {
        if (Pounce == PouncePhase.None) return false;
        if (Pounce == PouncePhase.Tracking && !ApproachPointer(dt, incoming)) return false;
        pounceTime += dt;
        if (GrabbingPointer)
        {
            ReachBlend = MotionDynamics.Smooth(pounceTime / .18f) * (1 - MotionDynamics.Smooth((pounceTime - .54f) / .21f));
            if (!Grounded || pounceTime >= .75f) { EndPounce(); return false; }
            return true;
        }
        if (Pounce is PouncePhase.Jump or PouncePhase.Fly)
        {
            float t = MathF.Min(1, pounceTime / ascentDuration);
            var old = Center;
            float dx = summit.X - takeoff.X;
            // A ballistic intercept has constant horizontal speed. The wing
            // arc carries the run into its first stroke and eases into hover.
            float x = takeoff.X + dx * t;
            float y = float.Lerp(takeoff.Y, summit.Y, t * (2 - t));
            if (WingPounce)
            {
                WingPhase = (WingPhase + dt * MathF.Tau * 2.58f) % MathF.Tau;
                float entry = Math.Clamp(runSpeed * ascentDuration, .65f * MathF.Abs(dx), 2 * MathF.Abs(dx));
                x = takeoff.X + dx * MotionDynamics.Smooth(t) + MathF.CopySign(entry, dx) * t * (1 - t) * (1 - t);
                y += .035f * StandHeight * MathF.Sin(WingPhase) * MathF.Sin(MathF.PI * t);
            }
            Center = new(x, MathF.Max(Lower.Y, y));
            Velocity = (Center - old) / MathF.Max(dt, .00001f);
            ReachBlend = .16f + .84f * MotionDynamics.Smooth(t);
            if (t < 1) return true;
            Pounce = PouncePhase.Touch;
            Velocity = default;
            pounceTime = 0;
        }
        if (Pounce == PouncePhase.Touch)
        {
            if (WingPounce) WingPhase = (WingPhase + dt * MathF.Tau * 2.58f) % MathF.Tau;
            if (pounceTime < (WingPounce ? .25f : .07f)) return true;
            Gliding = WingPounce;
            Pounce = PouncePhase.Return;
            pounceTime = 0;
        }
        ReachBlend = 1 - MotionDynamics.Smooth(pounceTime / .18f);
        // Short hops retrace the horizontal displacement. The regular
        // downward sweep performs the contact and drives knee recovery.
        if (!WingPounce && !Grounded)
        {
            float t = MathF.Min(1, pounceTime / ascentDuration);
            Center = new(float.Lerp(summit.X, takeoff.X, MotionDynamics.Smooth(t)), Center.Y);
        }
        return false;
    }
    bool ReturningToTakeoff()
    {
        if (Pounce != PouncePhase.Return || WingPounce || desktop == null) return false;
        if (jumpSupport == 0) return true;
        foreach (var edge in desktop.Ledges)
            if (edge.Handle == jumpSupport && edge.Span.Contains(takeoff.X) &&
                MathF.Abs(edge.Y - takeoff.Y - half.Y) < .1f) return true;
        return false;
    }
}

using System;
using System.Numerics;
using DesktopPet.Character;
using DesktopPet.World;

namespace DesktopPet.Core;

public sealed partial class PetMotion
{
    Route? route;
    uint routePid;
    public nint Destination => route?.Goal.Handle ?? AnchorHandle;
    public uint ProcessOf(nint handle) => desktop == null || handle == 0 ? 0 :
        Array.Find(desktop.Windows, w => w.Handle == handle).ProcessId;
    public bool HasWindow(nint handle, uint pid)
    {
        if (desktop != null)
            foreach (var window in desktop.Windows)
                if (window.Handle == handle && window.ProcessId == pid) return true;
        return false;
    }
    public void CancelJourney()
    {
        if (PeekHandle != 0) { Choose(Travel.Stand); return; }
        if (!Navigating && !Climbing) return;
        if (Climbing) { Drop(); return; }
        CancelRoute();
        Mode = Travel.Stand;
        if (!Grounded && !Dragging) BeginFall();
    }
    float windup, flightTime, fallStart, departureY;
    float? chaseX;
    bool eligible, settling;
    readonly Func<float> roll;
    public bool Preparing => route.HasValue && windup > 0;
    public bool Navigating => route.HasValue || chaseX.HasValue || PeekHandle != 0 || Pounce != PouncePhase.None;
    public RouteKind? RouteType => route?.Kind;
    public float Crouch => Preparing ? MathF.Sin(MathF.PI * windup / .23f) : 0;
    public bool Flapping => PlayWings || Gliding || PeekFlying || PointerFlying || route?.Kind == RouteKind.Flight && !Preparing && !settling;
    public float WingPhase { get; private set; }
    public bool Gliding { get; private set; }
    public float LiftAcceleration { get; private set; }
    public float CatchBlend => route is { Kind: RouteKind.Catch } r && !Preparing
        ? MotionDynamics.Smooth(1 - (r.Arc.Duration - flightTime) / .18f) : 0;
    public int CatchFacing => route is { Right: true } ? -1 : 1;
    public Vector2 CatchPoint => route is { Kind: RouteKind.Catch } r
        ? r.Target + new Vector2(CatchFacing * GripOffset, 0) : anchor.Contact;
    public float CatchLip => route is { Kind: RouteKind.Catch } r ? r.Goal.Y : ClimbLip;
    public bool CanResize => !Busy && Grounded && !Dragging && !Navigating && !Peeking && !Climbing && Recovery <= 0 &&
        anchor.Velocity == default && Velocity == default;
    // Diagnostics only: the first CanResize term that fails, or "" when settled.
    public string ResizeBlocker => Busy ? $"busy:{Play}" : !Grounded ? "airborne" : Dragging ? "dragging" :
        Navigating ? "navigating" : Peeking ? "peeking" : Climbing ? "climbing" : Recovery > 0 ? "landing-recovery" :
        anchor.Velocity != default ? "support-window-moving" : Velocity != default ? $"moving({Velocity.X:F0},{Velocity.Y:F0})" : "";

    void CancelRoute()
    {
        EndPounce();
        route = null;
        chaseX = null;
        eligible = Gliding = settling = false;
        windup = flightTime = LiftAcceleration = 0;
    }
    public void Choose(Travel mode)
    {
        EndHabit();
        if (Busy) ReleasePlay(true);
        if (PeekHandle != 0) { ExitPeek(mode); return; }
        if (Pounce == PouncePhase.Tracking || GrabbingPointer) EndPounce();
        chaseX = null;
        if (Preparing) CancelRoute();
        Mode = mode;
    }
    public bool Chase(float x)
    {
        if (!CanResize || desktop == null) return false;
        float lo = MathF.Max(Lower.X, path.Start + FootInset), hi = MathF.Min(Upper.X, path.End - FootInset);
        if (lo >= hi) return false;
        chaseX = Math.Clamp(x, lo, hi);
        float distance = MathF.Abs(chaseX.Value - Center.X);
        Mode = distance > StandHeight * 1.15f ? Travel.FastRun : distance > StandHeight * .4f ? Travel.LightJog : Travel.Walk;
        return true;
    }
    public bool GoTo(Vector2 pointer, bool taskbar = false, bool preferClimb = false)
    {
        if (PeekHandle != 0) { ExitPeek(Travel.Stand); return false; }
        if (desktop == null || !CanResize) return false;
        var monitor = desktop.Nearest(pointer);
        nint handle = 0;
        foreach (var window in desktop.Windows)
        {
            if (taskbar ? window.Bar == BarEdge.Bottom && monitor.Bounds.Contains(window.Bounds.Min) : window.Bounds.Contains(pointer))
            { handle = window.Handle; break; }
        }
        if (!taskbar && handle == 0) return false;
        return PlanDestination(pointer, monitor, handle, preferClimb, false);
    }
    public bool FlyTo(nint handle, uint pid)
    {
        if (desktop == null || !CanResize || handle == 0) return false;
        var target = Array.Find(desktop.Windows, w => w.Handle == handle && w.ProcessId == pid && w.Bar == BarEdge.None);
        if (target.Handle == 0) return false;
        var point = (target.Bounds.Min + target.Bounds.Max) / 2;
        return PlanDestination(point, desktop.Nearest(point), handle, false, true);
    }
    internal Vector2 SafeGoal { get; private set; }
    public bool GoToSafePlace(string place, Vector2 cursor)
    {
        if (desktop == null || !CanResize || place is not ("come_near" or "lower_right" or "lower_left")) return false;
        bool near = place == "come_near";
        if (near && !DesktopRecovery.Writable(cursor)) return false;
        var screen = desktop.Nearest(near ? cursor : Center);
        var area = screen.Work;
        float lo = area.Left + half.X + 12, hi = area.Right - half.X - 12;
        if (hi < lo || area.Y.Length < StandHeight) return false;
        float side = near ? cursor.X + (cursor.X < (lo + hi) / 2 ? 1 : -1) * (half.X + 32) :
            place == "lower_right" ? hi : lo;
        float x = Math.Clamp(side, lo, hi);
        if (!PlanDestination(new(x, area.Bottom - 1), screen, 0, false, true)) return false;
        SafeGoal = new(x, area.Bottom - half.Y);
        return true;
    }
    bool PlanDestination(Vector2 pointer, MonitorArea monitor, nint handle, bool preferClimb, bool fly)
    {
        if (desktop == null) return false;
        WalkableLedge? selected = null;
        float distance = float.PositiveInfinity, goalX = 0;
        void Consider(WalkableLedge e)
        {
            var m = e.Handle == 0 ? monitor : desktop.Nearest(new(Math.Clamp(pointer.X, e.Span.Start, e.Span.End - .001f), e.Y));
            float lo = MathF.Max(e.Span.Start + FootInset, m.Work.Left + half.X);
            float hi = MathF.Min(e.Span.End - FootInset, m.Work.Right - half.X);
            if (hi < lo || e.Y < m.Work.Top + StandHeight || e.Y > m.Work.Bottom + .01f) return;
            float x = Math.Clamp(pointer.X, lo, hi);
            if (MathF.Abs(pointer.X - x) >= distance) return;
            distance = MathF.Abs(pointer.X - x);
            selected = e;
            goalX = x;
        }
        if (handle == 0) Consider(new(0, monitor.Work.Bottom, monitor.Work.X));
        else foreach (var e in desktop.Ledges) if (e.Handle == handle) Consider(e);
        if (selected is not { } edge) return false;
        if (MathF.Abs(edge.Y - Center.Y - half.Y) < .01f && path.Contains(goalX) && edge.Span.Contains(Center.X)) return Chase(goalX);
        Mode = Travel.Stand;
        routePid = ProcessOf(edge.Handle);
        route = fly ? new Route(RouteKind.Flight, edge, new(goalX, edge.Y - half.Y), default)
            : new PlatformNavGraph(desktop, StandHeight, settings.Gravity).Plan(Center, edge, goalX, preferClimb);
        direction = goalX > Center.X ? 1 : -1;
        windup = .23f;
        return true;
    }
    bool GoalValid(Route r)
    {
        if (r.Goal.Handle == 0) return MathF.Abs(desktop!.Nearest(r.Target).Work.Bottom - r.Goal.Y) < .01f;
        if (!HasWindow(r.Goal.Handle, routePid)) return false;
        foreach (var e in desktop!.Ledges)
        {
            if (e.Handle != r.Goal.Handle || MathF.Abs(e.Y - r.Goal.Y) > .01f) continue;
            if (r.Kind != RouteKind.Catch && e.Span.Contains(r.Target.X)) return true;
            if (r.Kind == RouteKind.Catch)
            {
                var w = Array.Find(desktop.Windows, item => item.Handle == e.Handle);
                float wallX = r.Right ? w.Bounds.Right : w.Bounds.Left;
                return MathF.Abs(wallX + (r.Right ? GripOffset : -GripOffset) - r.Target.X) < .01f &&
                    Reachable(w, r.Right, r.Target.Y, out _);
            }
        }
        return false;
    }
    bool AdvanceRoute(float dt)
    {
        if (route is not { } r) return false;
        if (!GoalValid(r) || Preparing && !Grounded)
        {
            CancelRoute();
            if (!Grounded) { surprise = .55f; BeginFall(); }
            return false;
        }
        if (Preparing)
        {
            windup -= dt;
            if (windup > 0) return true;
            if (r.Kind != RouteKind.Flight && Vector2.DistanceSquared(Center, r.Arc.Start) > .01f)
            { CancelRoute(); return false; }
            ClearSupport();
            departureY = Center.Y;
            Grounded = false;
            Velocity = r.Kind == RouteKind.Flight ? new(0, -StandHeight * .65f) : r.Arc.Velocity;
            WingPhase = 0;
            return true;
        }
        if (r.Kind == RouteKind.Flight) return Fly(r, dt);
        float nextTime = MathF.Min(flightTime + dt, r.Arc.Duration);
        var next = r.Arc.At(nextTime);
        var crossing = Landing(next);
        bool arrived = nextTime >= r.Arc.Duration;
        if (crossing != null && !arrived && crossing.Value.Handle != r.Goal.Handle)
        { CancelRoute(); return false; }
        flightTime = nextTime;
        Center = arrived ? r.Target : next;
        SetLimits(Center);
        Velocity = r.Arc.Velocity + Vector2.UnitY * (settings.Gravity * nextTime);
        if (!arrived) return true;
        CancelRoute();
        if (r.Kind == RouteKind.Catch)
        {
            var w = Array.Find(desktop!.Windows, item => item.Handle == r.Goal.Handle);
            StartClimb(w, r.Right, r.Right ? w.Bounds.Right : w.Bounds.Left);
            return true;
        }
        // The ordinary swept landing owns the spring, ankle plant and anchor.
        Velocity = new(0, Velocity.Y);
        return false;
    }

    bool Fly(Route r, float dt)
    {
        var destination = r.Target;
        SetLimits(Center);
        float hover = MathF.Max(Lower.Y, destination.Y - .085f * StandHeight);
        float cruise = MathF.Max(Lower.Y, MathF.Min(hover, departureY) - .12f * StandHeight);
        for (float left = dt; left > 0; left -= 1f / 120)
        {
            float h = MathF.Min(left, 1f / 120);
            var v = Velocity;
            float dx = destination.X - Center.X;
            float vx = Math.Clamp(dx * 4.8f, -1.76f * StandHeight, 1.76f * StandHeight);
            v.X = float.Lerp(v.X, vx, 1 - MathF.Exp(-14 * h));
            if (!settling)
            {
                // Upstroke unloads the body. Downstroke accelerates it
                // upward at exactly the phase used by both wing roots.
                WingPhase = (WingPhase + h * MathF.Tau * 2.28f) % MathF.Tau;
                float y = MathF.Abs(dx) > .9f * StandHeight ? MathF.Min(hover, cruise) : hover;
                float desired = Math.Clamp((y - Center.Y) * 4, -StandHeight * .91f, StandHeight * .78f);
                // Cruise needs enough impulse to briefly reverse vertical
                // speed on recovery. Soften it for the final hover.
                float strength = 8.2f + 8.4f * Math.Clamp(-desired / (.9f * StandHeight), 0, 1);
                LiftAcceleration = StandHeight * strength * MathF.Sin(WingPhase);
                v.Y += ((desired - v.Y) * 7 - LiftAcceleration) * h;
                if (MathF.Abs(dx) < .025f * StandHeight && Center.Y <= destination.Y && Center.Y > hover - .1f * StandHeight && v.Y >= -20)
                {
                    settling = true;
                    v.Y = Math.Clamp(v.Y, 0, 50);
                    LiftAcceleration = 0;
                }
            }
            else
            {
                v.Y = MathF.Min(StandHeight * .64f, v.Y + settings.Gravity * h);
            }
            var p = Center + v * h;
            if (p.Y < Lower.Y) { p.Y = Lower.Y; v.Y = MathF.Max(0, v.Y); }
            if (settling && p.Y >= destination.Y)
            {
                Center = new(Math.Clamp(p.X, r.Goal.Span.Start, r.Goal.Span.End - .01f), destination.Y);
                Velocity = new(0, v.Y);
                CancelRoute();
                return false;
            }
            Velocity = v;
            Center = p;
        }
        return true;
    }

    void BeginFall()
    {
        CancelRoute();
        fallStart = Center.Y;
        if (Velocity.Y > 520 || Tumbling || desktop == null) return;
        var next = Landing(new(Center.X, Upper.Y));
        float room = (next?.Y - half.Y ?? Upper.Y) - Center.Y;
        eligible = room >= StandHeight * 1.12f && roll() < .30f;
    }
    void Fall(ref Vector2 v, float dt)
    {
        if (eligible && v.Y > 0 && Center.Y - fallStart > .30f * StandHeight)
        {
            eligible = false;
            if (Upper.Y - Center.Y > .48f * StandHeight && Landing(Center + Vector2.UnitY * (.48f * StandHeight)) == null)
            { Gliding = true; WingPhase = 0; }
        }
        if (!Gliding) { v.Y += settings.Gravity * dt; return; }
        WingPhase = (WingPhase + dt * MathF.Tau * 1.68f) % MathF.Tau;
        LiftAcceleration = StandHeight * 2.3f * MathF.Sin(WingPhase);
        v.Y += ((.46f * StandHeight - v.Y) * 10 - LiftAcceleration) * dt;
        v.X *= MathF.Exp(-2.4f * dt);
    }
}

using System;
using System.Numerics;
using DesktopPet.World;
using DesktopPet.Character;

namespace DesktopPet.Core;

public enum Travel { Stand, Walk, LightJog, Run = LightJog, Sit, FastRun }

public sealed partial class PetMotion
{
    readonly WindowAnchorController anchor = new();
    DesktopTopology? desktop;
    nint ignore;
    bool rightWall, tryClimb;
    float pull, surprise, climbTime, travelDistance;
    public ClimbStroke Stroke { get; private set; }
    public float Mantle => pull;
    public float TravelSpeed { get; private set; }
    public float TravelDistance => travelDistance;
    public float SurfaceBelow(float x)
    {
        if (Peeking) return Center.Y + StandHeight * 1.6f;
        if (Grounded && (anchor.Handle == 0 || path.Contains(x))) return Center.Y + half.Y;
        return desktop?.Nearest(new(x, Center.Y)).Work.Bottom ?? Upper.Y + half.Y;
    }
    int direction = -1;
    Interval path;
    public Travel Mode { get; set; }
    public int Facing => Climbing ? (rightWall ? -1 : 1) : direction;
    public bool Climbing { get; private set; }
    public bool PullingUp => Climbing && pull > 0;
    public bool Surprised => surprise > 0;
    public nint AnchorHandle => anchor.Handle;
    public float Lean => Peeking ? 0 : anchor.Lean;
    public bool Moving => !Grounded || Dragging || Navigating || Peeking || Mode is Travel.Walk or Travel.LightJog or Travel.FastRun || anchor.Velocity != default || Velocity != default;
    public float HalfHeight => half.Y;
    float StandHeight => 2 * half.Y;
    float GripOffset => PlatformNavGraph.WallStandoff(StandHeight);
    float FootInset => half.Y * .15f;

    public void SetDesktop(DesktopTopology value)
    {
        desktop = value;
        SetLimits(Center);
    }
    void SetLimits(Vector2 point)
    {
        if (desktop == null) return;
        var monitor = desktop.Nearest(point);
        var area = monitor.Work;
        var screen = monitor.Bounds;
        var min = area.Min + half;
        var max = area.Max - half;
        // Internal monitor seams are not walls. Keep real outer edges and
        // the local work-area floor even for non-rectangular arrangements.
        // Adjacency is tested on the monitor bounds, not the work areas: a
        // taskbar on the shared edge (e.g. the bottom bar of a monitor stacked
        // above) shrinks the work area and must not seal the seam into a
        // ceiling. That taskbar stays a one-way ledge she can land on.
        foreach (var other in desktop.Monitors)
        {
            var r = other.Work;
            var b = other.Bounds;
            if (r.Y.Contains(point.Y))
            {
                if (MathF.Abs(b.Right - screen.Left) < .01f) min.X = r.Left + half.X;
                if (MathF.Abs(b.Left - screen.Right) < .01f) max.X = r.Right - half.X;
            }
            if (r.X.Contains(point.X))
            {
                if (MathF.Abs(b.Bottom - screen.Top) < .01f) min.Y = r.Top + half.Y;
                if (MathF.Abs(b.Top - screen.Bottom) < .01f) max.Y = r.Bottom - half.Y;
            }
        }
        Lower = min;
        Upper = Vector2.Max(min, max);
    }
    void ClearSupport()
    {
        anchor.Clear();
        Climbing = tryClimb = false;
        pull = 0;
    }
    void Drop()
    {
        if (PeekHandle != 0) EndPeek();
        ignore = anchor.Handle;
        Velocity = anchor.Velocity / MathF.Max(1, anchor.Velocity.Length() / settings.MaxThrowSpeed);
        ClearSupport();
        Grounded = false;
        surprise = .55f;
        BeginFall();
    }
    bool Reachable(DesktopWindow w, bool right, float y, out WalkableLedge top)
    {
        var b = w.Bounds;
        float corner = right ? b.Right - w.Radius : b.Left + w.Radius;
        top = default;
        // Both the route up and the destination must remain exposed.
        foreach (var wall in desktop!.Walls)
        {
            if (wall.Handle != w.Handle || wall.Right != right || wall.Span.Start > b.Top + w.Radius + .01f ||
                y > wall.Span.End || y < b.Top) continue;
            foreach (var ledge in desktop.Ledges)
            {
                if (ledge.Handle != w.Handle || ledge.Span.Length < 2 * FootInset ||
                    MathF.Abs((right ? ledge.Span.End : ledge.Span.Start) - corner) > .01f) continue;
                float landing = corner + (right ? -FootInset : FootInset);
                if (b.Top < desktop.Nearest(new(landing, b.Top)).Work.Top + StandHeight) continue;
                top = ledge;
                return true;
            }
        }
        return false;
    }
    void CatchWall()
    {
        tryClimb = false;
        if (desktop == null || Velocity.Length() > 180) return;
        foreach (var wall in desktop.Walls)
        {
            float distance = (Center.X - wall.X) * (wall.Right ? 1 : -1);
            // Preserve the release capture range even with the closer stance.
            if (distance < 0 || distance > .205f * StandHeight + 24 || !wall.Span.Contains(Center.Y)) continue;
            var w = Array.Find(desktop.Windows, item => item.Handle == wall.Handle);
            if (!Reachable(w, wall.Right, Center.Y, out _)) continue;
            float x = wall.X + (wall.Right ? GripOffset : -GripOffset);
            if (x < Lower.X || x > Upper.X) continue;
            StartClimb(w, wall.Right, wall.X);
            break;
        }
    }
    void StartClimb(DesktopWindow window, bool right, float x)
    {
        rightWall = right;
        anchor.Attach(window, new(x, Center.Y));
        Center = new(x + (right ? GripOffset : -GripOffset), Center.Y);
        Velocity = default;
        climbTime = 0;
        Stroke = ClimbStroke.At(0);
        Climbing = true;
        Angle = 0;
    }
    void Climb(float dt)
    {
        var w = Array.Find(desktop!.Windows, item => item.Handle == anchor.Handle);
        var contact = anchor.Contact;
        if (!Reachable(w, rightWall, contact.Y, out var ledge)) { Drop(); return; }
        float sign = rightWall ? 1 : -1;
        var outside = new Vector2(contact.X + sign * GripOffset, contact.Y);
        if (outside.X < Lower.X || outside.X > Upper.X) { Drop(); return; }
        // Begin the mantle when the hands, not the body center, reach the lip.
        float gripY = ledge.Y + half.Y * .56f;
        if (pull == 0 && contact.Y > gripY + .01f)
        {
            var previous = Stroke;
            climbTime += dt;
            Stroke = ClimbStroke.At(climbTime);
            contact.Y = MathF.Max(gripY, contact.Y - (Stroke.Height - previous.Height) * UserScale);
            anchor.SetContact(contact);
            Center = new(outside.X, contact.Y);
            return;
        }
        pull = MathF.Min(1, pull + dt / .62f);
        float t = pull * pull * (3 - 2 * pull);
        var end = new Vector2(rightWall ? ledge.Span.End - FootInset : ledge.Span.Start + FootInset, ledge.Y - half.Y);
        Center = new(float.Lerp(outside.X, end.X, t * t), float.Lerp(outside.Y, end.Y, t));
        if (pull < 1) return;
        Climbing = false;
        pull = 0;
        Grounded = true;
        direction = rightWall ? -1 : 1;
        path = ledge.Span;
        anchor.SetContact(new(Center.X, ledge.Y));
    }
    void UpdateSupport(float elapsed)
    {
        surprise = MathF.Max(0, surprise - elapsed);
        if (desktop == null) return;
        SetLimits(Center);
        if (tryClimb) CatchWall();
        if (anchor.Handle == 0)
        {
            path = desktop.Nearest(Center).Work.X;
            if (!Grounded) return;
            foreach (var top in desktop.Ledges)
            {
                if (MathF.Abs(top.Y - (Upper.Y + half.Y)) < .01f && top.Span.Contains(Center.X))
                {
                    path = top.Span;
                    break;
                }
            }
            if (Center.Y < Upper.Y - .5f) { Grounded = false; BeginFall(); }
            return;
        }
        if (!anchor.Follow(desktop, elapsed, settings.DetachThreshold)) { Drop(); return; }
        var contact = anchor.Contact;
        SetLimits(contact);
        if (Climbing) { Climb(elapsed); return; }
        foreach (var edge in desktop.Ledges)
        {
            if (edge.Handle != anchor.Handle || !edge.Span.Contains(contact.X) || contact.X < Lower.X || contact.X > Upper.X ||
                edge.Y - half.Y < Lower.Y || edge.Y - half.Y > Upper.Y) continue;
            path = edge.Span;
            Center = new(contact.X, edge.Y - half.Y);
            return;
        }
        Drop();
    }
    // Unfold the knees just before a downward contact. Reuse the very same
    // one-way sweep as collision detection, including the ignored support.
    public float Touchdown
    {
        get
        {
            if (Grounded) return 1;
            if (Dragging || Climbing || Busy || Velocity.Y <= 0) return 0;
            const float lead = .115f;
            var end = Center + Velocity * lead + Vector2.UnitY * (.5f * settings.Gravity * lead * lead);
            float surface = Landing(end)?.Y - half.Y ?? Upper.Y;
            return MotionDynamics.Smooth((end.Y - surface) / MathF.Max(.01f, end.Y - Center.Y));
        }
    }
    // Swept one-way platforms: no catching on ascent or on hidden portions.
    WalkableLedge? Landing(Vector2 next)
    {
        if (desktop == null || next.Y <= Center.Y) return null;
        WalkableLedge? best = null;
        float start = Center.Y + half.Y;
        bool returning = ReturningToTakeoff();
        foreach (var edge in desktop.Ledges)
        {
            if (edge.Handle == ignore || returning && edge.Handle != jumpSupport || edge.Y < start - .01f || edge.Y > next.Y + half.Y ||
                edge.Y >= Upper.Y + half.Y || best.HasValue && edge.Y >= best.Value.Y) continue;
            float x = Center.X + (next.X - Center.X) * ((edge.Y - start) / (next.Y - Center.Y));
            if (edge.Span.Contains(x)) best = edge;
        }
        return best;
    }
    void Patrol(ref Vector2 p, Vector2 v, float dt)
    {
        if (desktop == null) return;
        float lo = MathF.Max(Lower.X, path.Start + FootInset), hi = MathF.Min(Upper.X, path.End - FootInset);
        if (pauseForScale > 0) return;
        else if ((chaseX.HasValue || Mode is Travel.Walk or Travel.LightJog or Travel.FastRun) && hi > lo && Recovery <= 0 && MathF.Abs(v.X) < 1)
        {
            float step = (Mode switch { Travel.Walk => 67, Travel.FastRun => SprintStride.Speed, _ => RunStride.Speed }) * UserScale * dt;
            if (chaseX is float goal)
            {
                float dx = Math.Clamp(goal, lo, hi) - p.X;
                if (dx != 0) direction = Math.Sign(dx);
                if (MathF.Abs(dx) <= step) { step = MathF.Abs(dx); chaseX = null; Mode = Travel.Stand; }
            }
            p.X += direction * step;
            if (p.X >= hi) direction = -1;
            else if (p.X <= lo) direction = 1;
            p.X = Math.Clamp(p.X, lo, hi);
            travelDistance += MathF.Abs(p.X - Center.X);
        }
        if (anchor.Handle == 0) return;
        if (!path.Contains(p.X))
        {
            // Sliding off an edge retains horizontal momentum.
            anchor.Clear(); Grounded = false; BeginFall();
        }
        else anchor.SetContact(new(p.X, p.Y + half.Y));
    }
}

using System;
using System.Numerics;

namespace DesktopPet.World;

public readonly record struct JumpArc(Vector2 Start, Vector2 Velocity, float Gravity, float Duration)
{
    public Vector2 At(float t) => Start + Velocity * t + Vector2.UnitY * (.5f * Gravity * t * t);
    public float ApexY => Start.Y - Velocity.Y * Velocity.Y / (2 * Gravity);
    public float DescendThrough(float y)
    {
        float discriminant = Velocity.Y * Velocity.Y + 2 * Gravity * (y - Start.Y);
        return discriminant < 0 ? float.PositiveInfinity : (MathF.Sqrt(discriminant) - Velocity.Y) / Gravity;
    }
}

public enum RouteKind { Jump, Catch, Flight }
public readonly record struct Route(RouteKind Kind, WalkableLedge Goal, Vector2 Target, JumpArc Arc, bool Right = false);

// Edges are built on demand from the current stance. Re-evaluate against
// exposed intervals after topology changes, never cache HWND geometry.
public sealed class PlatformNavGraph(DesktopTopology world, float height, float gravity)
{
    // Both the catch arc and the live anchor end at the same stance.
    public static float WallStandoff(float height) => height * (22f / 270);
    public static bool TryArc(Vector2 start, Vector2 end, float gravity, float lift, float ceiling, float maxSpeed, out JumpArc arc)
    {
        arc = default;
        if (gravity <= 0 || lift <= 0 || maxSpeed <= 0) return false;
        float apex = MathF.Max(ceiling, MathF.Min(start.Y, end.Y) - lift);
        if (apex > MathF.Min(start.Y, end.Y) - .5f) return false;
        float up = MathF.Sqrt(2 * (start.Y - apex) / gravity);
        float down = MathF.Sqrt(2 * (end.Y - apex) / gravity);
        var v = new Vector2((end.X - start.X) / (up + down), -gravity * up);
        if (MathF.Abs(v.X) > maxSpeed || !float.IsFinite(v.X)) return false;
        arc = new(start, v, gravity, up + down);
        return true;
    }

    public bool Clear(JumpArc arc, float until)
    {
        // The runtime's ledges are one-way. Test each exact descending
        // crossing, including a narrow obstacle between two physics ticks.
        foreach (var ledge in world.Ledges)
        {
            float t = arc.DescendThrough(ledge.Y - height * .5f);
            if (t > .0001f && t < until - .0001f && ledge.Span.Contains(arc.At(t).X)) return false;
        }
        return true;
    }

    public Route Plan(Vector2 start, WalkableLedge goal, float x, bool preferClimb = false)
    {
        var target = new Vector2(x, goal.Y - height * .5f);
        float ceiling = MathF.Max(world.Nearest(start).Work.Top, world.Nearest(target).Work.Top) + height * .5f;
        bool CanJump(Vector2 end, out JumpArc arc) =>
            TryArc(start, end, gravity, .23f * height, ceiling, 1.93f * height, out arc) &&
            start.Y - arc.ApexY <= height * .94f && Clear(arc, arc.Duration);
        if (!preferClimb && CanJump(target, out var direct))
            return new(RouteKind.Jump, goal, target, direct);

        var window = Array.Find(world.Windows, w => w.Handle == goal.Handle);
        float best = float.PositiveInfinity;
        var route = new Route(RouteKind.Flight, goal, target, default);
        if (window.Bar != BarEdge.None || goal.Y >= start.Y + height * .5f) return route;
        foreach (var wall in world.Walls)
        {
            if (wall.Handle != goal.Handle || wall.Span.Start > goal.Y + window.Radius + .01f) continue;
            float sign = wall.Right ? 1 : -1;
            float corner = wall.X - sign * window.Radius;
            if (MathF.Abs((wall.Right ? goal.Span.End : goal.Span.Start) - corner) > .01f) continue;
            float gripX = wall.X + sign * WallStandoff(height);
            var area = world.Nearest(new(gripX, goal.Y)).Work;
            if (gripX < area.Left + height * .39f || gripX > area.Right - height * .39f) continue;
            float y = MathF.Min(wall.Span.End - .07f * height, MathF.Min(start.Y - height * .08f, goal.Y + .76f * height));
            if (!wall.Span.Contains(y) || y < goal.Y + .18f * height) continue;
            var catchAt = new Vector2(gripX, y);
            float cost = MathF.Abs(start.X - gripX) + .15f * MathF.Abs(gripX - x);
            if (cost >= best || !CanJump(catchAt, out var arc)) continue;
            route = new(RouteKind.Catch, goal, catchAt, arc, wall.Right);
            best = cost;
        }
        return route;
    }
}

using System;
using System.Numerics;
using System.Linq;

namespace DesktopPet.World;

public readonly record struct DesktopRect(float Left, float Top, float Right, float Bottom)
{
    public Interval X => new(Left, Right);
    public Interval Y => new(Top, Bottom);
    public Vector2 Min => new(Left, Top);
    public Vector2 Max => new(Right, Bottom);
    public bool Contains(Vector2 p) => X.Contains(p.X) && Y.Contains(p.Y);
    public DesktopRect Scale(float s) => new(Left * s, Top * s, Right * s, Bottom * s);
    public bool Matches(DesktopRect other) => Vector2.DistanceSquared(Min, other.Min) <= 2 && Vector2.DistanceSquared(Max, other.Max) <= 2;
}
public enum BarEdge { None, Left, Top, Right, Bottom }
public readonly record struct DesktopWindow(nint Handle, DesktopRect Bounds, float Radius = 0, BarEdge Bar = BarEdge.None,
    uint ProcessId = 0, bool Maximized = false, bool Pushable = true);
public readonly record struct MonitorArea(DesktopRect Bounds, DesktopRect Work, bool Primary, float DpiScale = 1, string Device = "");
// Native snapshots use physical pixels, front to back, including negative virtual origins.
public sealed record DesktopSnapshot(DesktopRect VirtualScreen, MonitorArea[] Monitors, DesktopWindow[] Windows, bool Fullscreen);
public readonly record struct WalkableLedge(nint Handle, float Y, Interval Span);
public readonly record struct ClimbableWall(nint Handle, float X, Interval Span, bool Right);
public sealed record DesktopTopology(MonitorArea[] Monitors, DesktopWindow[] Windows, WalkableLedge[] Ledges, ClimbableWall[] Walls)
{
    public MonitorArea Primary => Monitors.First(m => m.Primary);
    public MonitorArea Nearest(Vector2 p)
    {
        float best = float.PositiveInfinity;
        MonitorArea found = default;
        foreach (var m in Monitors)
        {
            if (m.Bounds.Contains(p)) return m;
            float d = Vector2.DistanceSquared(p, Vector2.Clamp(p, m.Bounds.Min, m.Bounds.Max));
            if (d < best) { found = m; best = d; }
        }
        return found;
    }
}

public static class DesktopPolicy
{
    public static bool ShouldHide(DesktopRect frame, MonitorArea monitor, bool maximized, bool caption, bool exclusive, bool presentation)
    {
        if (exclusive || presentation) return true;
        if (caption || maximized && frame.Matches(monitor.Work)) return false;
        return frame.Matches(monitor.Bounds);
    }

    // Clip to the currently exposed strip, not the full dock reservation during auto-hide.
    public static DesktopRect WorkWithBar(MonitorArea m, DesktopWindow bar)
    {
        var r = bar.Bounds;
        var b = m.Bounds;
        var w = m.Work;
        if (r.X.Clip(b.X).Length <= 0 || r.Y.Clip(b.Y).Length <= 0) return w;
        return bar.Bar switch
        {
            BarEdge.Bottom => w with { Bottom = MathF.Min(w.Bottom, r.Top) },
            BarEdge.Top => w with { Top = MathF.Max(w.Top, r.Bottom) },
            BarEdge.Left => w with { Left = MathF.Max(w.Left, r.Right) },
            BarEdge.Right => w with { Right = MathF.Min(w.Right, r.Left) },
            _ => w
        };
    }
}

using System;
using System.Numerics;

namespace DesktopPet.World;

// Side points out of the app: -1 left, 0 top, +1 right. The contact
// is the midpoint between the hands. All distances are logical pixels.
public readonly record struct PeekSite(DesktopWindow Window, Vector2 Point, int Side, Interval Span)
{
    public Vector2 Staging(float height) => Point + (Side == 0
        ? new Vector2(0, -.5f * height) : new Vector2(Side * .19f, .22f) * height);
}
public static class PeekPlanner
{
    public static PeekSite? Nearest(DesktopTopology world, Vector2 center, float height, float halfWidth, nint support, nint avoidForeground = 0)
    {
        PeekSite? app = null, bar = null;
        float best = float.PositiveInfinity, fallback = float.PositiveInfinity;
        foreach (var w in world.Windows)
        {
            var box = w.Bounds;
            bool taskbar = w.Bar == BarEdge.Bottom;
            if (!taskbar && w.Bar != BarEdge.None) continue;
            if (!taskbar && Array.Exists(world.Monitors, m => box.Matches(m.Bounds) || box.Matches(m.Work))) continue;
            void Candidate(Vector2 point, int side, Interval span)
            {
                var site = new PeekSite(w, point, side, span);
                float cost = Vector2.DistanceSquared(center, site.Staging(height));
                if (w.Handle == avoidForeground) cost += 1e9f;
                if (taskbar)
                {
                    if (cost < fallback) { bar = site; fallback = cost; }
                    return;
                }
                if (side == 0 && w.Handle == support) cost *= .20f;
                if (cost < best) { best = cost; app = site; }
            }
            foreach (var e in world.Ledges)
            {
                if (e.Handle != w.Handle) continue;
                var m = world.Nearest(new((e.Span.Start + e.Span.End) / 2, e.Y)).Work;
                if (e.Y < m.Top + height || e.Y > m.Bottom + .1f) continue;
                float lo = MathF.Max(e.Span.Start + .146f * height, m.Left + halfWidth);
                float hi = MathF.Min(e.Span.End - .146f * height, m.Right - halfWidth);
                if (lo <= hi) Candidate(new(Math.Clamp(center.X, lo, hi), e.Y), 0, e.Span);
            }
            if (taskbar) continue;
            foreach (var e in world.Walls)
            {
                if (e.Handle != w.Handle) continue;
                int side = e.Right ? 1 : -1;
                var m = world.Nearest(new(e.X - side, (e.Span.Start + e.Span.End) * .5f)).Work;
                float room = side > 0 ? m.Right - e.X : e.X - m.Left;
                if (room < .22f * height || box.X.Length < .68f * height) continue;
                // Leave room for the horn above the high hand and enough
                // real glass underneath to conceal the boots and long hem.
                float lo = MathF.Max(e.Span.Start, m.Top) + .29f * height;
                float hi = MathF.Min(e.Span.End - .155f * height, MathF.Min(m.Bottom, box.Bottom) - .79f * height);
                if (lo > hi) continue;
                Candidate(new(e.X, Math.Clamp(center.Y - .22f * height, lo, hi)), side, e.Span);
            }
        }
        return app ?? bar;
    }
    public static bool Exposed(DesktopTopology world, nint handle, int side, Vector2 contact, float height)
    {
        float pad = height * .142f;
        if (side == 0)
        {
            foreach (var e in world.Ledges)
                if (e.Handle == handle && MathF.Abs(contact.Y - e.Y) < .1f &&
                    e.Span.Contains(contact.X - pad) && e.Span.Contains(contact.X + pad)) return true;
        }
        else
        {
            var box = Array.Find(world.Windows, w => w.Handle == handle).Bounds;
            if (box.X.Length < .68f * height || contact.Y + .79f * height > box.Bottom + .1f ||
                contact.Y - .29f * height < box.Top - .1f) return false;
            foreach (var e in world.Walls)
                if (e.Handle == handle && e.Right == (side > 0) && MathF.Abs(contact.X - e.X) < .1f &&
                    e.Span.Contains(contact.Y - .10f * height) && e.Span.Contains(contact.Y + .15f * height)) return true;
        }
        return false;
    }
}

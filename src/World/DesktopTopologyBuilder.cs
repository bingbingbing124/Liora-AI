using System;
using System.Collections.Generic;
using System.Linq;

namespace DesktopPet.World;

public static class DesktopTopologyBuilder
{
    // Do subtraction in physical pixels, then convert once to the fixed viewport scale.
    public static DesktopTopology Build(DesktopSnapshot snapshot, float dpi = 1, bool interact = true)
    {
        float s = 1 / dpi;
        var monitors = snapshot.Monitors.Select(m => m with { Bounds = m.Bounds.Scale(s), Work = m.Work.Scale(s) }).ToArray();
        List<WalkableLedge> tops = [];
        List<ClimbableWall> sides = [];
        List<DesktopWindow> front = [];
        foreach (var w in snapshot.Windows)
        {
            var b = w.Bounds;
            if (b.X.Length <= 0 || b.Y.Length <= 0 || (!interact && w.Bar == BarEdge.None)) continue;
            foreach (var monitor in snapshot.Monitors)
            {
                var screen = monitor.Bounds;
                if (screen.Y.Contains(b.Top))
                    foreach (var part in Visible(b.X, screen.X, b.Top, true)) tops.Add(new(w.Handle, b.Top * s, part));
                if (w.Bar != BarEdge.None) continue;
                foreach (bool right in new[] { false, true })
                {
                    // The last pixel belongs to the frame; Right itself is outside it.
                    float x = right ? b.Right - 1 : b.Left;
                    if (screen.X.Contains(x))
                        foreach (var part in Visible(b.Y, screen.Y, x, false)) sides.Add(new(w.Handle, (right ? b.Right : b.Left) * s, part, right));
                }
            }
            front.Add(w);

            IEnumerable<Interval> Visible(Interval edge, Interval screen, float line, bool horizontal)
            {
                var source = new Interval(edge.Start + w.Radius, edge.End - w.Radius).Clip(screen);
                if (source.Length <= 0) yield break;
                List<Interval> cuts = [];
                foreach (var other in front)
                {
                    var r = other.Bounds;
                    var axis = horizontal ? r.Y : r.X;
                    if (!axis.Contains(line)) continue;
                    var along = horizontal ? r.X : r.Y;
                    float radius = other.Radius;
                    float d = MathF.Min(line - axis.Start, axis.End - 1 - line);
                    float inset = d >= radius ? 0 : radius - MathF.Sqrt(MathF.Max(0, d * (2 * radius - d)));
                    cuts.Add(new(along.Start + inset, along.End - inset));
                }
                foreach (var visible in IntervalSubtractor.Subtract(source, cuts)) yield return new(visible.Start * s, visible.End * s);
            }
        }
        return new(monitors, front.Select(w => w with { Bounds = w.Bounds.Scale(s), Radius = w.Radius * s }).ToArray(), tops.ToArray(), sides.ToArray());
    }
}

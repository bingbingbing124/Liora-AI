using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace DesktopPet.World;

public readonly record struct PhantomWindow(DesktopRect Bounds, float Radius, int Index)
{
    public float Z => CoordinateMapper.Plane(Index);
    // Clockwise on a screen with +Y down. The polygon approximates the
    // shader's rounded box to a fraction of a pixel at desktop resolutions.
    public Vector2[] Contour()
    {
        var b = Bounds;
        float r = Math.Clamp(Radius, 0, .5f * MathF.Min(b.X.Length, b.Y.Length));
        if (r == 0) return [b.Min, new(b.Right,b.Top), b.Max, new(b.Left,b.Bottom)];
        Vector2[] centers = [new(b.Right-r,b.Top+r), new(b.Right-r,b.Bottom-r), new(b.Left+r,b.Bottom-r), new(b.Left+r,b.Top+r)];
        int n = Math.Max(4, (int)Math.Ceiling(Math.Sqrt(2 * r)));
        var points = new Vector2[(n + 1) * 4];
        for (int i = 0; i < 4; i++)
            for (int j = 0; j <= n; j++)
            {
                float a = (i - 1 + (float)j / n) * MathF.PI * .5f;
                points[i * (n + 1) + j] = centers[i] + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r;
            }
        return points;
    }
    public static PhantomWindow[] Overlap(DesktopWindow[] windows, nint target, CoordinateMapper map, Vector2 origin)
    {
        int k = Array.FindIndex(windows, w => w.Handle == target);
        if (k < 0 || target == 0) return [];
        List<PhantomWindow> planes = [];
        for (int j = 0; j <= k; j++)
        {
            var local = map.Local(windows[j].Bounds, origin);
            if (local.Right <= 0 || local.Bottom <= 0 || local.Left >= map.PhysicalSize || local.Top >= map.PhysicalSize) continue;
            // A bottom-bar peek ends at the owner's screen edge. Do not
            // expose the rest of the body on a monitor stacked underneath.
            if (j == k && windows[j].Bar == BarEdge.Bottom)
                local = local with { Bottom = MathF.Max(local.Bottom, map.PhysicalSize) };
            planes.Add(new(local, windows[j].Radius, j));
        }
        return planes.Count > 0 && planes[^1].Index == k ? planes.ToArray() : [];
    }
}

// One convex hull would close the gaps between the wrists or fill a hole.
// Keep separate convex pieces for the native window region and for hit tests.
public sealed record VisibleRegion(Vector2[][] Pieces)
{
    public static VisibleRegion Clip(Vector2[] body, IEnumerable<Vector2[]> front, PhantomWindow[] planes)
    {
        List<Vector2[]> parts = [body];
        for (int i = planes.Length - 1; i >= 0; i--)
        {
            var cutter = planes[i].Contour();
            List<Vector2[]> next = [];
            foreach (var part in parts) Subtract(part, cutter, next);
            if (i == planes.Length - 1) next.AddRange(front.Where(p => p.Length >= 3));
            parts = next;
        }
        return new(parts.ToArray());
    }
    static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
    static void Subtract(Vector2[] polygon, Vector2[] cutter, List<Vector2[]> result)
    {
        // Each outside fragment is final. Only the inside fragment can
        // intersect the remaining half-planes of this convex rounded box.
        for (int i = 0; i < cutter.Length && polygon.Length >= 3; i++)
        {
            Vector2 a = cutter[i], edge = cutter[(i + 1) % cutter.Length] - a;
            List<Vector2> inside = [], outside = [];
            var prev = polygon[^1];
            float u = Cross(edge, prev - a);
            foreach (var p in polygon)
            {
                float v = Cross(edge, p - a);
                if ((u < 0) != (v < 0))
                {
                    var meet = Vector2.Lerp(prev, p, u / (u - v));
                    inside.Add(meet); outside.Add(meet);
                }
                (v < 0 ? outside : inside).Add(p);
                prev = p; u = v;
            }
            if (outside.Count >= 3) result.Add(outside.ToArray());
            polygon = inside.ToArray();
        }
    }
    public bool Contains(Vector2 point)
    {
        foreach (var shape in Pieces)
        {
            bool left = false, right = false;
            var a = shape[^1];
            foreach (var b in shape)
            {
                float cross = Cross(b - a, point - a);
                left |= cross > .001f;
                right |= cross < -.001f;
                if (left && right) break;
                a = b;
            }
            if (left != right) return true;
        }
        return false;
    }
}

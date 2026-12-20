using System;
using System.Numerics;
using DesktopPet.World;

namespace DesktopPet.Core.Ai;

public static class BubbleLayout
{
    public static bool Overlap(DesktopRect a, DesktopRect b) =>
        a.Left < b.Right && a.Right > b.Left && a.Top < b.Bottom && a.Bottom > b.Top;

    public static DesktopRect? Place(DesktopRect screen, DesktopRect body, Vector2 size, float gap,
        DesktopRect? avoid = null, DesktopRect? second = null)
    {
        float w = size.X, h = size.Y;
        if (screen.X.Length < w || screen.Y.Length < h) return null;
        DesktopRect? best = null;
        float score = float.MaxValue;
        float x = (body.Left + body.Right - w) * .5f;
        float y = body.Top - h - gap;
        void Try(float left, float top, float cost)
        {
            left = Math.Clamp(MathF.Round(left), screen.Left, screen.Right - w);
            top = Math.Clamp(MathF.Round(top), screen.Top, screen.Bottom - h);
            var r = new DesktopRect(left, top, left + w, top + h);
            if (Overlap(body, r) || avoid is { } a && Overlap(r, a) || second is { } b && Overlap(r, b)) return;
            float d = MathF.Abs(left - x) + MathF.Abs(top - y) + cost;
            if (d >= score) return;
            score = d;
            best = r;
        }
        void Around(DesktopRect anchor)
        {
            float cx = (anchor.Left + anchor.Right - w) * .5f;
            Try(cx, anchor.Top - h - gap, 0);
            Try(anchor.Left - gap - w, anchor.Top, 10);
            Try(anchor.Right + gap, anchor.Top, 10);
            Try(cx, anchor.Bottom + gap, 20);
            Try(anchor.Left - gap - w, anchor.Bottom - h, 20);
            Try(anchor.Right + gap, anchor.Bottom - h, 20);
        }
        Around(body);
        if (avoid is { } first) Around(first);
        if (second is { } other) Around(other);
        return best;
    }

    public static Vector2 Slide(DesktopRect from, DesktopRect to, DesktopRect body, float progress)
    {
        float t = Math.Clamp(progress, 0, 1);
        var p = Vector2.Lerp(from.Min, to.Min, t * t * (3 - 2 * t));
        p = new(MathF.Round(p.X), MathF.Round(p.Y));
        return Overlap(new(p.X, p.Y, p.X + to.X.Length, p.Y + to.Y.Length), body) ? to.Min : p;
    }
}

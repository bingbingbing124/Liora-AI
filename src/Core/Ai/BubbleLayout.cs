using System;
using System.Numerics;
using DesktopPet.World;

namespace DesktopPet.Core.Ai;

public readonly record struct BubblePlacementState(DesktopRect? Pending, float PendingSeconds);

public static class BubbleLayout
{
    public static bool Overlap(DesktopRect a, DesktopRect b) =>
        a.Left < b.Right && a.Right > b.Left && a.Top < b.Bottom && a.Bottom > b.Top;

    public static DesktopRect? Place(DesktopRect screen, DesktopRect body, Vector2 size, float gap,
        DesktopRect? avoid = null, DesktopRect? second = null, float? headX = null)
    {
        float w = size.X, h = size.Y;
        if (screen.X.Length < w || screen.Y.Length < h) return null;
        DesktopRect? best = null;
        float score = float.MaxValue;
        float x = (headX ?? (body.Left + body.Right) * .5f) - w * .5f;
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
        if (headX.HasValue) Try(x, y, 0);
        Around(body);
        if (avoid is { } first) Around(first);
        if (second is { } other) Around(other);
        return best;
    }

    public static (DesktopRect? Position, BubblePlacementState State) Stabilize(
        DesktopRect screen, DesktopRect body, Vector2 size, DesktopRect? proposed, DesktopRect? current,
        DesktopRect? avoid, float dt, BubblePlacementState state, DesktopRect? second = null,
        float settleSeconds = .18f)
    {
        if (proposed is not { } next) return (null, default);
        bool currentFits = current is { } held &&
            MathF.Abs(held.X.Length - size.X) <= 1 && MathF.Abs(held.Y.Length - size.Y) <= 1 &&
            held.Left >= screen.Left && held.Top >= screen.Top && held.Right <= screen.Right && held.Bottom <= screen.Bottom &&
            !Overlap(body, held) && (avoid is not { } a || !Overlap(a, held)) &&
            (second is not { } b || !Overlap(b, held));
        if (!currentFits) return (next, default);

        var stable = current!.Value;
        float dx = MathF.Abs(next.Left - stable.Left), dy = MathF.Abs(next.Top - stable.Top);
        bool relocation = dx >= size.X * .2f || dy >= size.Y * .75f;
        if (!relocation) return (next, default);

        bool samePending = state.Pending is { } pending &&
            MathF.Abs(pending.Left - next.Left) <= 16 && MathF.Abs(pending.Top - next.Top) <= 16;
        float duration = samePending ? state.PendingSeconds + Math.Clamp(dt, 0, .1f) : 0;
        if (duration >= settleSeconds) return (next, default);
        return (stable, new(next, duration));
    }

    // Keep the reply above the head when a shorter history panel fits there.
    public static float HistoryRoom(DesktopRect work, DesktopRect body, Vector2 reply,
        DesktopRect? input, float gap, float dpi)
    {
        float above = Math.Min(body.Top, input?.Top ?? body.Top) - work.Top - gap - reply.Y;
        // Quantize constrained sizes so breathing doesn't resize a native window every frame.
        float room = above >= 112 * dpi ? above / dpi : (work.Y.Length - reply.Y) / dpi;
        return room >= 300 ? 300 : Math.Max(80, MathF.Floor(room / 24) * 24);
    }

    // The upper shadow margin of the reply doubles as the gap below the prompt.
    // Stabilize the pair together to preserve reading order near screen edges.
    public static (DesktopRect? Reply, DesktopRect? Prompt, BubblePlacementState State) Dialogue(
        DesktopRect screen, DesktopRect body, float headX, Vector2 reply, Vector2 prompt,
        float gap, DesktopRect? input, DesktopRect? previousReply, float dt, BubblePlacementState state)
    {
        var size = new Vector2(reply.X, reply.Y + prompt.Y);
        var proposed = Place(screen, body, size, gap, input, headX: headX);
        if (proposed == null && prompt.Y > 0)
            return Dialogue(screen, body, headX, reply, Vector2.Zero, gap, input, previousReply, dt, state);
        DesktopRect? previous = previousReply is { } r ? r with { Top = r.Top - prompt.Y } : null;
        var stable = Stabilize(screen, body, size, proposed, previous, input, dt, state);
        if (stable.Position is not { } group) return (null, null, default);
        var lower = group with { Top = group.Top + prompt.Y };
        DesktopRect? upper = prompt.Y > 0
            ? new(group.Right - prompt.X, group.Top, group.Right, lower.Top) : null;
        return (lower, upper, stable.State);
    }
}

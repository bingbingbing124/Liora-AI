using System;
using System.Numerics;

namespace DesktopPet.Behavior;

public enum AttentionKind { None, Passing, Hover, Foreground, Welcome }

public readonly record struct Expression(Feeling Feeling, AttentionKind Attention = AttentionKind.None,
    Vector2 Look = default, float Welcome = 0, float Sleepy = 0, bool Speaking = false);

public sealed class Attention
{
    double until, next, nextHover, hoverSince = double.NaN;
    Vector2 previous, look;
    AttentionKind kind;
    bool sampled, hovered;
    double last;

    public void Clear()
    {
        sampled = hovered = false;
        hoverSince = double.NaN;
        until = next = nextHover = 0;
        kind = AttentionKind.None;
    }

    // Logical positions relative to the projected head. A fast pass may skip the head entirely.
    public Expression Sample(double now, Vector2 offset, Vector2 cursor, float radius,
        Vector2? foreground, Feeling feeling, bool pointerEnabled)
    {
        if (now < last || now - last > .5) Clear();
        var delta = cursor - previous;
        float speed = sampled && now > last ? delta.Length() / (float)(now - last) : 0;
        previous = cursor;
        last = now;
        sampled = pointerEnabled;
        if (now >= until || !pointerEnabled && kind != AttentionKind.Foreground) kind = AttentionKind.None;
        bool above = pointerEnabled && MathF.Abs(offset.X) < radius * .35f &&
            offset.Y >= -radius * .62f && offset.Y < radius * .12f;
        if (!above) hovered = false;
        if (!above || speed > 30) hoverSince = double.NaN;
        else if (double.IsNaN(hoverSince)) hoverSince = now;
        if (above && !hovered && now >= nextHover && now - hoverSince >= .5)
        {
            hovered = true;
            kind = AttentionKind.Hover;
            look = new(feeling.Reserved ? -.46f : .18f, feeling.Reserved ? .24f : -.59f);
            until = now + 1.6;
            next = until + 2;
            nextHover = next;
        }
        else if (now >= next && pointerEnabled && speed > 90)
        {
            float t = Math.Clamp(Vector2.Dot(offset, delta) / MathF.Max(.01f, delta.LengthSquared()), 0, 1);
            if ((offset - t * delta).Length() < radius * 1.45f)
            {
                kind = AttentionKind.Passing;
                look = Vector2.Clamp(offset / radius, -Vector2.One, Vector2.One) * .72f;
                until = now + (speed > 500 ? .48 : .95);
                next = until + 2;
            }
        }
        if (now >= next && foreground is { } target)
        {
            kind = AttentionKind.Foreground;
            look = target / MathF.Max(radius, target.Length()) * .73f;
            until = now + .78;
            next = until + 4;
        }
        return new(feeling, kind, kind == AttentionKind.None ? default : look);
    }

    public static double WelcomeDuration(Reunion reunion) =>
        reunion switch { Reunion.Brief => 1, Reunion.Overnight => 2.5, Reunion.LongAway => 3, _ => 1.6 };

    public static Expression Welcome(Reunion reunion, double elapsed, Feeling feeling, float night)
    {
        double duration = WelcomeDuration(reunion);
        if (elapsed < 0 || elapsed >= duration) return new(feeling);
        float wave = (float)Math.Sin(Math.PI * elapsed / duration);
        float smile = reunion switch { Reunion.Brief => .18f, Reunion.Overnight => .46f, Reunion.LongAway => .9f, _ => .36f };
        float sleepy = reunion == Reunion.Overnight ? .85f : .4f * night;
        return new(feeling, AttentionKind.Welcome, new(.22f * wave, (sleepy - .4f) * wave),
            feeling.Reserved ? 0 : smile * wave, sleepy * wave);
    }
}

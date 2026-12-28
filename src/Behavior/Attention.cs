using System;
using System.Numerics;

namespace DesktopPet.Behavior;

public enum AttentionKind { None, Passing, Hover, Foreground, Welcome, Curious }
public enum LookChannels { None, Eyes, EyesAndHead }

public readonly record struct Expression(Feeling Feeling, AttentionKind Attention = AttentionKind.None,
    Vector2 Look = default, float Welcome = 0, float Sleepy = 0, bool Speaking = false, float Proximity = 0)
{
    public bool Tracking => Attention is AttentionKind.Passing or AttentionKind.Curious;
}

public sealed class Attention
{
    readonly Random random;
    double last, until, nextFocus, nextHover, farDue, hoverSince = double.NaN;
    Vector2 previous, anchor, look;
    AttentionKind kind;
    bool sampled, hovered, nearby;

    public Attention(Random? random = null) => this.random = random ?? new Random();

    public void Clear()
    {
        sampled = hovered = nearby = false;
        previous = anchor = look = default;
        hoverSince = double.NaN;
        until = nextFocus = nextHover = farDue = 0;
        kind = AttentionKind.None;
    }

    // Screen-space capsule from the projected head down the torso. All units are logical pixels.
    static float Distance(Vector2 offset, float radius)
    {
        offset.Y -= Math.Clamp(offset.Y, 0, radius * 1.18f);
        return offset.Length() / radius;
    }

    public Expression Sample(double now, Vector2 offset, Vector2 cursor, float radius,
        Vector2? foreground, Feeling feeling, bool pointerEnabled)
    {
        if (now < last || now - last > .5 || sampled && !pointerEnabled) Clear();
        last = now;
        // A frame exactly on the deadline may round down by a few ULPs.
        if (now + 1e-8 >= until) kind = AttentionKind.None;
        if (pointerEnabled)
        {
            if (!sampled)
            {
                previous = anchor = cursor;
                farDue = now + 4 + random.NextDouble() * 8;
            }
            // Measure displacement from the last meaningful position, not speed per frame.
            var delta = cursor - previous;
            previous = cursor;
            float threshold = Math.Max(2, radius * .02f);
            bool moved = Vector2.DistanceSquared(cursor, anchor) >= threshold * threshold;
            if (moved) anchor = cursor;
            float distance = Distance(offset, radius);
            bool wasNear = nearby;
            nearby = distance <= (wasNear ? 1.28f : 1.04f);
            // A very fast pass can miss the near zone entirely between samples.
            float t = Math.Clamp(Vector2.Dot(offset, delta) / Math.Max(.01f, delta.LengthSquared()), 0, 1);
            bool crossed = !nearby && !wasNear && moved && Distance(offset - t * delta, radius) <= 1.04f;
            bool above = Math.Abs(offset.X) < radius * .35f && offset.Y >= -radius * .62f && offset.Y < radius * .12f;
            if (!above) hovered = false;
            if (!above || moved) hoverSince = double.NaN;
            else if (double.IsNaN(hoverSince)) hoverSince = now;

            bool approaching = !wasNear && kind == AttentionKind.Curious;
            if (crossed || nearby && (moved || approaching))
            {
                kind = AttentionKind.Passing;
                until = now + (crossed ? .48 : .72);
                nextFocus = until + 2;
                farDue = Math.Max(farDue, until + 6);
            }
            else if (above && !hovered && now >= nextHover && now - hoverSince >= .5)
            {
                hovered = true;
                kind = AttentionKind.Hover;
                look = new(feeling.Reserved ? -.46f : .18f, feeling.Reserved ? .24f : -.59f);
                until = now + 1.6;
                nextFocus = nextHover = until + 2;
                farDue = Math.Max(farDue, until + 6);
            }
            else if (wasNear && !nearby)
            {
                farDue = Math.Max(farDue, now + 6);
                if (kind == AttentionKind.Passing) until = Math.Min(until, now + .28);
            }
            else if (!nearby && kind == AttentionKind.None && now >= farDue)
            {
                kind = AttentionKind.Curious;
                until = now + random.Next(3, 11);
                farDue = until + 12 + random.NextDouble() * 20;
                nextFocus = until + 1;
            }
            sampled = true;
            if (kind is AttentionKind.Passing or AttentionKind.Curious)
            {
                float near = Math.Clamp((2.1f - distance) / 1.4f, 0, 1);
                near *= near * (3 - 2 * near);
                // A soft centre avoids a full reversal when crossing the head pivot.
                float length = MathF.Sqrt(offset.LengthSquared() + .10f * radius * radius);
                return new(feeling, kind, offset / length * (.79f + .21f * near), Proximity: near);
            }
        }
        if (now >= nextFocus && foreground is { } target)
        {
            kind = AttentionKind.Foreground;
            look = target / MathF.Max(radius, target.Length()) * .73f;
            until = now + .78;
            nextFocus = until + 4;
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

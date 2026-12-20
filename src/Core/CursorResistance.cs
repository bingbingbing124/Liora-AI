using System;
using System.Numerics;

namespace DesktopPet.Core;

public readonly record struct SafetySample(bool Button, bool Escape, bool Typing, bool Blocked, float Idle, nint Foreground,
    bool JustPressed = false)
{
    public bool Cancel => Button || Escape || Typing || Blocked;
}

public enum TugStrength { Strong, Medium, VisualOnly }

public struct ButtonEdges(int down)
{
    int previous = down;
    public bool Sample(int current)
    {
        bool pressed = (current & ~previous) != 0;
        previous = current;
        return pressed;
    }
}

// A latch keeps its original three turns. A tug needs four fast reversals.
public sealed class ShakeOff(int reversals = 3)
{
    public const double Window = .45;
    public const float Peak = 1600;
    readonly double[] times = new double[reversals];
    int count;
    double lastFast;
    Vector2 heading;

    public bool Sample(Vector2 displacement, float dt, double now)
    {
        if (dt <= 0 || displacement.LengthSquared() <= Peak * Peak * dt * dt) return false;
        var direction = Vector2.Normalize(displacement);
        bool reverse = now - lastFast <= Window && Vector2.Dot(direction, heading) < -.65f;
        heading = direction;
        lastFast = now;
        if (!reverse) return false;
        times[count++ % times.Length] = now;
        return count >= times.Length && now - times[count % times.Length] <= Window + 1e-6;
    }
}

public enum CursorWrite { Applied, Resample, Refused }

public sealed class CursorResistance(Vector2 origin, Vector2 anchor, TugStrength strength)
{
    readonly ShakeOff shake = new(4);
    float accumX, accumY;
    public Vector2 LastAppliedCursorPos { get; private set; } = new(MathF.Round(origin.X), MathF.Round(origin.Y));
    public Vector2 UserVelocity { get; private set; }
    public bool Released { get; private set; }
    public static float Pulse(float time) => .5f - .5f * MathF.Cos(time * MathF.Tau / .45f);

    public bool Step(Vector2 rawPos, float dt, double elapsed, bool cancel, Func<Vector2, CursorWrite> commit)
    {
        var userDelta = rawPos - LastAppliedCursorPos;
        if (Released || cancel || !float.IsFinite(dt) || dt <= 0 || !float.IsFinite(userDelta.LengthSquared()) ||
            elapsed >= 4.5 || strength == TugStrength.VisualOnly) return Release();
        UserVelocity = userDelta / dt;
        if (shake.Sample(userDelta, dt, elapsed)) return Release();

        var away = LastAppliedCursorPos - anchor;
        if (away.LengthSquared() < 1e-5f) away = rawPos - anchor;
        var axis = away.LengthSquared() > 0 ? Vector2.Normalize(away) : Vector2.Zero;
        float damping = strength == TugStrength.Strong ? .75f : .68f;
        var advance = userDelta - axis * (damping * MathF.Max(0, Vector2.Dot(userDelta, axis)));
        var toChest = anchor - (LastAppliedCursorPos + advance + new Vector2(accumX, accumY));
        float speed = strength == TugStrength.Strong ? 180 + 60 * Pulse((float)elapsed) : 150 + 60 * Pulse((float)elapsed);
        float length = toChest.Length();
        if (length > 0) advance += toChest * MathF.Min(1, speed * MathF.Min(dt, .025f) / length);

        // Round the displacement, not the absolute coordinate. Keep fractions
        // across zero-step ticks and across negative virtual-screen positions.
        accumX += advance.X;
        accumY += advance.Y;
        var whole = new Vector2(MathF.Round(accumX), MathF.Round(accumY));
        var next = LastAppliedCursorPos + whole;
        if (next != rawPos)
        {
            // Even a zero effective step needs a write if damping cancels a
            // user's integer movement. Otherwise that movement leaks through.
            var result = commit(next);
            if (result == CursorWrite.Refused) return Release();
            if (result == CursorWrite.Resample)
            {
                // Only a fraction may carry across an uncommitted sample.
                // Never accumulate deferred integer motion for the next tick.
                accumX -= whole.X;
                accumY -= whole.Y;
                LastAppliedCursorPos = rawPos;
                return true;
            }
        }
        accumX -= whole.X;
        accumY -= whole.Y;
        LastAppliedCursorPos = next;
        return true;
    }
    bool Release() { Released = true; return false; }
}

using System;
using System.Numerics;

namespace DesktopPet.Character;

public readonly record struct Capsule(Vector3 A, Vector3 B, float Radius)
{
    public Vector3 Closest(Vector3 p)
    {
        var ab = B - A;
        return A + ab * Math.Clamp(Vector3.Dot(p - A, ab) / MathF.Max(ab.LengthSquared(), .00001f), 0, 1);
    }
    public float Clearance(Vector3 p) => Vector3.Distance(p, Closest(p)) - Radius;
    public Vector3 Push(Vector3 p, Vector3 outward)
    {
        var c = Closest(p);
        var offset = p - c;
        if (offset.LengthSquared() >= Radius * Radius) return p;
        // Do not flip a front panel behind the thigh when the knee passes
        // through it between frames. Project along the panel's outside normal.
        float along = Vector3.Dot(offset, outward);
        float clearance = Radius * 1.002f;
        return p + outward * (MathF.Sqrt(MathF.Max(0, clearance * clearance - offset.LengthSquared() + along * along)) - along);
    }
}

// All coordinates here are desktop-world logical pixels, with Y pointing up.
// The previous point is the implicit Verlet velocity. Length and contact
// constraints are solved in world space before converting back to bone poses.
public sealed class SpringChain
{
    readonly Vector3[] previous, guide;
    readonly float[] lengths;
    readonly bool tail;
    Vector3 lastRoot;
    float lastDt;
    float unpin;
    bool ready;
    public Vector3[] Points { get; }
    public Vector3 Velocity(int i) => (Points[i] - previous[i]) / MathF.Max(.0001f, lastDt);
    public SpringChain(float[] lengths, bool tail)
    {
        this.lengths = lengths;
        this.tail = tail;
        Points = new Vector3[lengths.Length];
        previous = new Vector3[lengths.Length];
        guide = new Vector3[lengths.Length];
    }
    static Vector3 Unit(Vector3 v, Vector3 fallback) => v.LengthSquared() < 1e-8f ? fallback : Vector3.Normalize(v);
    public static Vector3 OnSphere(Vector3 root, Vector3 direction, float length, float floor, Vector3 fallback)
    {
        var unit = Unit(direction, fallback);
        float y = Math.Clamp((floor - root.Y) / length, -1, 1);
        if (unit.Y < y)
        {
            var horizontal = Unit(new(unit.X, 0, unit.Z), Vector3.UnitZ);
            unit = horizontal * MathF.Sqrt(MathF.Max(0, 1 - y * y)) + Vector3.UnitY * y;
        }
        return root + unit * length;
    }
    public void Reset() => ready = false;
    public void Correct(int link, Vector3 end)
    {
        if (!tail) previous[link] += end - Points[link];
        else if (Vector3.DistanceSquared(end, Points[link]) > .001f) previous[link] = end;
        Points[link] = end;
    }
    public void Step(float dt, Vector3 root, ReadOnlySpan<Vector3> rest, Vector3 acceleration, float scale,
        float hang, Vector3 outward, ReadOnlySpan<Capsule> obstacles, Func<float, float> floor, bool reset = false,
        float centerX = 0, float halfWidth = float.PositiveInfinity, int obstaclesPerLink = 0,
        float viewportBottom = float.NegativeInfinity, float viewportTop = float.PositiveInfinity,
        Vector3 angularVelocity = default, float contactWeight = 1, int pin = -1, Vector3 anchor = default)
    {
        if (!ready || reset || tail && Vector3.DistanceSquared(root, lastRoot) > scale * scale)
        {
            lastRoot = root;
            var p = root;
            for (int i = 0; i < Points.Length; i++)
            {
                p += rest[i] * lengths[i];
                Points[i] = previous[i] = p;
            }
            ready = true;
            unpin = 0;
            lastDt = 1f / 120;
        }
        if (dt <= 0) return;
        if (!tail)
        {
            // In the translating waist frame a large cursor jump cannot
            // become implicit velocity. Only the filtered forces drive lag.
            var shift = root - lastRoot;
            for (int i = 0; i < Points.Length; i++)
            {
                Points[i] += shift;
                previous[i] += shift;
            }
            lastRoot = root;
        }
        int count = Math.Max(1, (int)MathF.Ceiling(dt * 120 - 1e-5f));
        float h = dt / count;
        // Split the two sides of a tail grip. The free tip integrates from
        // the moving pin instead of getting stretched from the pelvis each frame.
        bool pinned = tail && (uint)pin < Points.Length;
        var from = pinned ? Points[pin] : default;
        for (int sub = 1; sub <= count; sub++)
        {
            // Reintroduce the rest cones gradually when the tail is let go.
            unpin = pinned ? 1 : MathF.Max(0, unpin - h * 7);
            float slack = pinned ? 0 : unpin;
            var basePoint = Vector3.Lerp(lastRoot, root, (float)sub / count);
            var grip = Vector3.Lerp(from, anchor, (float)sub / count);
            var target = basePoint;
            for (int i = 0; i < Points.Length; i++)
            {
                float u = (float)i / Math.Max(1, Points.Length - 1);
                float stiffness = tail ? float.Lerp(510, 34, MathF.Sqrt(u)) : float.Lerp(275, 125, u);
                float drag = tail ? float.Lerp(10, 5, u) : 13;
                var axis = rest[i];
                if (tail) axis = Unit(Vector3.Lerp(axis, -Vector3.UnitY, hang * (.12f + .66f * u)), axis);
                if (pinned && i == pin + 1) target = grip;
                target += axis * lengths[i];
                guide[i] = axis;
                var v = (Points[i] - previous[i]) * (h / lastDt) * MathF.Exp(-drag * h);
                var a = acceleration + (target - Points[i]) * stiffness;
                if (!tail)
                {
                    var start = i == 0 ? basePoint : Points[i - 1];
                    var contacts = obstaclesPerLink == 0 ? obstacles : obstacles.Slice(i * obstaclesPerLink, obstaclesPerLink);
                    a += Vector3.Cross(angularVelocity, Points[i] - basePoint) * 3;
                    a += contactWeight * Repulsion(start, Points[i], v / h, lengths[i], outward, contacts);
                }
                previous[i] = Points[i];
                Points[i] += v + a * (h * h);
            }
            // Share strain in both directions before the final pinned pass.
            for (int iteration = 0; iteration < 3; iteration++)
            {
                for (int i = Points.Length - 1; i > 0; i--)
                {
                    if (pinned && i == pin + 1) continue;
                    var d = Points[i] - Points[i - 1];
                    var correction = (d - Unit(d, guide[i]) * lengths[i]) * .5f;
                    Points[i] -= correction;
                    Points[i - 1] += correction;
                }
                Points[0] = basePoint + Unit(Points[0] - basePoint, guide[0]) * lengths[0];
                if (pinned) Points[pin] = grip;
            }
            var origin = basePoint;
            var lastDirection = guide[0];
            for (int i = 0; i < Points.Length; i++)
            {
                if (pinned && i == pin)
                {
                    origin = Points[i] = grip;
                    lastDirection = guide[i];
                    continue;
                }
                float length = lengths[i];
                var axis = Unit(Points[i] - origin, guide[i]);
                if (tail)
                {
                    // Limit extreme folds without imposing the same orientation on every link.
                    axis = Cone(axis, guide[i], float.Lerp(i == 0 ? .7f : 1.45f, MathF.PI, slack));
                    if (i > 0) axis = Cone(axis, lastDirection, float.Lerp(1.04f, MathF.PI, slack));
                }
                else axis = Cone(axis, guide[i], 1.03f);
                float level = floor(origin.X + axis.X * length);
                if (!tail) level = MathF.Max(level, viewportBottom);
                // Reserve the last few links a descending arc instead of
                // pancaking the tip against the bottom of the fixed viewport.
                if (tail) level = MathF.Max(level, viewportBottom + hang * .62f * length * Math.Min(3, Points.Length - i - 1));
                var point = OnSphere(origin, axis, length, level, guide[i]);
                // Keep the particle inside the *fixed* transparent viewport.
                // Fold excess reach into depth without shortening a link or
                // moving it below the platform.
                float x = Math.Clamp(point.X, centerX - halfWidth, centerX + halfWidth);
                if (x != point.X || point.Y > viewportTop)
                {
                    point.Y = MathF.Min(point.Y, viewportTop);
                    float dx = x - origin.X, dy = point.Y - origin.Y;
                    float dz = MathF.Sqrt(MathF.Max(0, length * length - dx * dx - dy * dy));
                    point = new(x, point.Y, origin.Z + MathF.CopySign(dz, point.Z - origin.Z));
                    previous[i].X = x;
                }
                // Constraints must not inject kinetic energy after a teleport or a fast turn.
                var velocity = point - previous[i];
                float limit = scale * h * 5.5f;
                if (velocity.LengthSquared() > limit * limit) previous[i] = point - Vector3.Normalize(velocity) * limit;
                if (point.Y <= level + .01f) previous[i].Y = point.Y;
                Points[i] = point;
                lastDirection = (point - origin) / length;
                origin = point;
            }
            lastDt = h;
        }
        lastRoot = root;
    }
    static Vector3 Cone(Vector3 axis, Vector3 center, float angle)
    {
        float cos = Vector3.Dot(axis, center);
        if (cos >= MathF.Cos(angle)) return axis;
        var tangent = axis - cos * center;
        return tangent.LengthSquared() < 1e-7f ? center : center * MathF.Cos(angle) + Vector3.Normalize(tangent) * MathF.Sin(angle);
    }
    public static Vector3 Repulsion(Vector3 origin, Vector3 end, Vector3 velocity, float length,
        Vector3 outward, ReadOnlySpan<Capsule> obstacles)
    {
        if (obstacles.IsEmpty) return default;
        // The geometric clearance is a spring target, never a position
        // assignment. Use one sewn-in normal for both legs and damp rebound.
        var clear = PreventClipping(origin, end, length, float.NegativeInfinity, outward, obstacles);
        float penetration = Vector3.Dot(clear - end, outward);
        if (penetration <= 0) return default;
        float pressure = MathF.Min(1750 * penetration, 125 * length);
        float response = pressure - 55 * Vector3.Dot(velocity, outward);
        return outward * Math.Clamp(response, 0, 125 * length);
    }
    public static Vector3 PreventClipping(Vector3 origin, Vector3 end, float length, float floor,
        Vector3 outward, ReadOnlySpan<Capsule> obstacles)
    {
        // The attachment itself is sewn into the waist. Test multiple points
        // below it, including the thigh crossing on long, single-bone panels.
        for (int pass = 0; pass < 6; pass++)
        {
            bool changed = false;
            for (int sample = 3; sample <= 8; sample++)
            {
                float t = sample / 8f;
                foreach (var capsule in obstacles)
                {
                    var p = Vector3.Lerp(origin, end, t);
                    var correction = capsule.Push(p, outward) - p;
                    if (correction.LengthSquared() < 1e-8f) continue;
                    end = OnSphere(origin, end - origin + correction / t, length, floor, outward);
                    changed = true;
                }
            }
            if (!changed) break;
        }
        return end;
    }
}

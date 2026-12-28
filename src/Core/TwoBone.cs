using System;
using System.Numerics;

namespace DesktopPet.Core;

public readonly record struct LimbSolution(Vector3 Joint, Vector3 End);

public static class TwoBone
{
    // Pole is a direction in the same coordinate frame as the endpoints.
    public static LimbSolution Solve(Vector3 root, Vector3 goal, Vector3 pole, float a, float b)
    {
        if (a <= 0 || b <= 0) throw new ArgumentOutOfRangeException(nameof(a));
        var d = goal - root;
        var axis = d.LengthSquared() < 1e-10f ? -Vector3.UnitY : Vector3.Normalize(d);
        var bend = pole - axis * Vector3.Dot(pole, axis);
        if (bend.LengthSquared() < 1e-8f)
            bend = Vector3.Cross(axis, MathF.Abs(axis.X) > .9f ? Vector3.UnitY : Vector3.UnitX);
        float length = Math.Clamp(d.Length(), MathF.Max(.00001f, MathF.Abs(a - b)), a + b);
        float along = (a * a - b * b + length * length) / (2 * length);
        float rise = MathF.Sqrt(MathF.Max(0, a * a - along * along));
        return new(root + axis * along + Vector3.Normalize(bend) * rise, root + axis * length);
    }

    public static void PullTail(Vector3 root, Span<Vector3> points, ReadOnlySpan<float> lengths, int held, Vector3 goal)
    {
        if (held < 0 || held >= points.Length) return;
        static Vector3 Along(Vector3 from, Vector3 towards, float length)
        {
            var delta = towards - from;
            return from + (delta.LengthSquared() < 1e-9f ? -Vector3.UnitZ : Vector3.Normalize(delta)) * length;
        }
        // A straight two-link chain pulled back along its own axis cannot
        // leave that line by alternating length projections alone.
        if (held == 1)
        {
            var solved = Solve(root, goal, points[0] - root, lengths[0], lengths[1]);
            points[0] = solved.Joint;
            points[1] = solved.End;
        }
        else for (int k = 0; k < 32; k++)
        {
            points[held] = goal;
            for (int i = held - 1; i >= 0; i--) points[i] = Along(points[i + 1], points[i], lengths[i + 1]);
            for (int i = 0; i <= held; i++) points[i] = Along(i == 0 ? root : points[i - 1], points[i], lengths[i]);
            if (Vector3.DistanceSquared(points[held], goal) < .0025f) break;
        }
        for (int i = held + 1; i < points.Length; i++) points[i] = Along(points[i - 1], points[i], lengths[i]);
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace DesktopPet.World;

// Half-open desktop intervals: adjacent pixels never occlude one another.
public readonly record struct Interval(float Start, float End)
{
    public float Length => End - Start;
    public bool Contains(float point) => Start <= point && point < End;
    public Interval Clip(Interval other) => new(MathF.Max(Start, other.Start), MathF.Min(End, other.End));
}

public static class IntervalSubtractor
{
    public static IEnumerable<Interval> Subtract(Interval source, IEnumerable<Interval> blockers)
    {
        float cursor = source.Start;
        foreach (var cut in blockers.OrderBy(i => i.Start))
        {
            if (cursor >= source.End || cut.Start >= source.End) break;
            if (cut.Length <= 0 || cut.End <= cursor) continue;
            if (cut.Start > cursor) yield return new(cursor, cut.Start);
            cursor = cut.End;
        }
        if (cursor < source.End) yield return new(cursor, source.End);
    }
}

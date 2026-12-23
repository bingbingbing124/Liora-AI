using System;
using System.Linq;
using System.Numerics;
using System.Text.Json.Serialization;
using DesktopPet.World;

namespace DesktopPet.Behavior;

// Rows of three, relative to the current work area. No screen or window identity.
public sealed record Habits(int Play, int Rest, int[] Seats)
{
    public static Habits Empty => new(0, 0, new int[6]);
    [JsonIgnore] public bool Valid => Play is >= -30 and <= 30 && Rest is >= -30 and <= 30 &&
        Seats is { Length: 6 } && Seats.All(x => x is >= -12 and <= 12);

    public Habits Feedback(Interaction kind) => kind switch
    {
        Interaction.Pat or Interaction.Click => this with { Play = Math.Min(30, Play + 1) },
        Interaction.Shake => this with { Play = Math.Max(-30, Play - 1) },
        _ => this
    };
    public Habits Visit(int area, bool moved)
    {
        if (area is < 0 or >= 6) return this;
        var next = (int[])Seats.Clone();
        next[area] = Math.Clamp(next[area] + (moved ? -3 : 1), -12, 12);
        return this with { Seats = next, Rest = Math.Clamp(Rest + (moved ? -1 : 1), -30, 30) };
    }

    public Weights Adjust(Weights drift) => Play == 0 && Rest == 0 ? drift :
        drift with { Playful = Play * .004f, Lazy = Rest * .004f };

    public static int Area(DesktopRect work, Vector2 point)
    {
        if (!work.Contains(point) || !float.IsFinite(work.X.Length + work.Y.Length)) return -1;
        int col = Math.Min(2, (int)(3 * ((point.X - work.Left) / work.X.Length)));
        return col + (point.Y >= (work.Top + work.Bottom) / 2 ? 3 : 0);
    }

    // Score only the reachable portion of the current support. No new routes.
    public float Choose(DesktopRect work, Vector2 center, float lo, float hi, float fallback)
    {
        if (Area(work, center) < 0 || !(lo < hi) || !(fallback >= lo && fallback <= hi) || lo < work.Left || hi >= work.Right ||
            !float.IsFinite(lo + hi)) return fallback;
        float Score(float x)
        {
            int value = Seats[Area(work, new(x, center.Y))];
            return (Math.Abs(value) < 2 ? 0 : value) - 2 * Math.Abs(x - fallback) / work.X.Length;
        }
        float best = fallback, score = Score(best);
        foreach (float x in new[] { lo, Math.Clamp((work.Left + work.Right) / 2, lo, hi), hi })
        {
            float candidate = Score(x);
            if (candidate > score) { best = x; score = candidate; }
        }
        return best;
    }
}

// Keep sub-minute time and movement samples in RAM only. A grab alone isn't a relocation.
public sealed class JournalSampler
{
    double last = double.NaN, seconds, settled, nextPlay;
    DateOnly day;
    int area = -1, lifted = -1;
    Vector2 initial, pressed;
    DesktopRect screen;

    public void ResetMinutes() => seconds = 0;
    public void ResetLearning()
    {
        nextPlay = 0;
        area = lifted = -1;
        settled = 0;
    }

    public void Break()
    {
        last = double.NaN;
        area = lifted = -1;
        settled = 0;
    }

    // Take the origin before Wake() changes the resting pose. Only commit on a real release.
    public void Press(DesktopRect work, Vector2 position, bool resting)
    {
        lifted = resting ? Habits.Area(work, position) : -1;
        pressed = position;
    }

    public Journal Release(Journal journal, Vector2 position, float threshold)
    {
        int origin = lifted;
        lifted = -1;
        return origin >= 0 && Vector2.Distance(position, pressed) >= threshold
            ? journal.Learn(h => h.Visit(origin, true)) : journal;
    }

    public Journal Interact(Journal journal, DateTimeOffset clock, double time, Interaction kind)
    {
        journal = journal.Note(DayNote.LocalDay(clock), d => d.Record(kind));
        if (!journal.Learning || time < nextPlay || kind is not (Interaction.Pat or Interaction.Click or Interaction.Shake))
            return journal;
        nextPlay = time + 60;
        return journal.Learn(h => h.Feedback(kind));
    }

    public Journal Sample(Journal journal, DateTimeOffset clock, double time, DesktopRect work, Vector2 position,
        bool resting)
    {
        var today = DayNote.LocalDay(clock);
        double dt = time - last;
        if (dt is not (>= 0 and <= 2)) { Break(); dt = 0; }
        last = time;
        if (journal.Enabled)
        {
            if (day != today) { day = today; seconds = dt = 0; }
            seconds += dt;
            if (seconds >= 60)
            {
                seconds -= 60;
                journal = journal.Note(today, d => d with { Minutes = Math.Min(1500, d.Minutes + 1) });
            }
        }
        if (!journal.Learning) return journal;
        if (screen != work)
        {
            screen = work;
            area = -1;
            settled = 0;
        }
        int here = resting ? Habits.Area(work, position) : -1;
        if (here != area || here < 0 || Vector2.Distance(position, initial) > 3)
        {
            area = here;
            if (here >= 0) initial = position;
            settled = 0;
        }
        else if ((settled += dt) >= 120)
        {
            settled -= 120;
            journal = journal.Learn(h => h.Visit(area, false));
        }
        return journal;
    }
}

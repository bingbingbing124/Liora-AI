using System;
using System.Numerics;
using DesktopPet.Character;

namespace DesktopPet.World;

// All coordinates and stroke lengths here are physical pixels.
public readonly record struct PushPlan(DesktopWindow Window, DesktopRect Work, int Sign, float ContactY, int Distance, bool Inside)
{
    public Vector2 Contact(float dx)
    {
        float x = (Sign > 0) != Inside ? Window.Bounds.Left : Window.Bounds.Right;
        // A maximized app gets a brace on the inner frame. Never use the
        // virtual monitor boundary or issue a move for this animation.
        return new(x + dx - (Inside ? Sign * 12 : 0), ContactY);
    }
    public bool SafeAt(float dx)
    {
        var b = Window.Bounds;
        return Candidate(Window) && !Inside && !Window.Maximized && b.X.Length < Work.X.Length * .92f &&
            Distance is >= 80 and <= 160 && Sign is 1 or -1 && dx * Sign >= 0 && dx * Sign <= Distance &&
            b.Left >= Work.Left && b.Right <= Work.Right && b.Left + dx >= Work.Left && b.Right + dx <= Work.Right &&
            b.Top >= Work.Top && b.Bottom <= Work.Bottom;
    }

    static bool Candidate(DesktopWindow w) => w.Handle != 0 && w.ProcessId != 0 && w.Pushable &&
        w.Bar == BarEdge.None && w.Bounds.X.Length >= 120 && w.Bounds.Y.Length >= 60;

    public static PushPlan? Find(DesktopTopology world, Vector2 pet, Vector2? pointer, float height, int requested, nint avoid = 0)
    {
        PushPlan? result = null;
        float best = float.PositiveInfinity;
        bool hasFloat = Array.Exists(world.Windows, w => Candidate(w) && !w.Maximized);
        var selected = pointer is { } p ? Array.Find(world.Windows, w => w.Bounds.Contains(p)) : default;
        if (selected.Handle != 0 && !Candidate(selected)) return null;
        foreach (var w in world.Windows)
        {
            if (!Candidate(w) || w.Handle == avoid || w.Maximized && hasFloat) continue;
            var b = w.Bounds;
            var area = world.Nearest((b.Min + b.Max) / 2).Work;
            if (!w.Maximized && b.X.Length >= .92f * area.X.Length) continue;
            foreach (var wall in world.Walls)
            {
                if (wall.Handle != w.Handle || wall.X != (wall.Right ? b.Right : b.Left)) continue;
                float low = MathF.Max(wall.Span.Start + .06f * height, area.Top + .27f * height);
                float high = MathF.Min(wall.Span.End - .06f * height, area.Bottom - .76f * height);
                if (low > high || wall.X < area.Left || wall.X > area.Right) continue;
                float y = Math.Clamp(pet.Y - .25f * height, low, high);
                float room = wall.Right ? b.Left - area.Left : area.Right - b.Right;
                float outside = wall.Right ? area.Right - wall.X : wall.X - area.Left;
                if (!w.Maximized && outside < .39f * height) continue;
                int sign = (wall.Right ? -1 : 1) * (w.Maximized ? -1 : 1);
                int count = w.Maximized ? 0 : (int)MathF.Min(Math.Clamp(requested, 80, 160), room);
                var plan = new PushPlan(w, area, sign, y, count, w.Maximized);
                if (!w.Maximized && !plan.SafeAt(sign * count)) continue;
                float cost = Vector2.Distance(plan.Contact(0) + new Vector2(-sign * .216f, .251f) * height, pet);
                if (w.Handle == selected.Handle) cost -= 100000;
                if (cost < best) { result = plan; best = cost; }
            }
        }
        return result;
    }
    // Diagnostics only: describe the window under the pointer when Find returns null.
    public static string Explain(DesktopTopology world, Vector2? pointer)
    {
        if (pointer is not { } p) return "automatic search: no eligible floating window";
        var w = Array.Find(world.Windows, w => w.Bounds.Contains(p));
        if (w.Handle == 0) return $"no window under pointer ({p.X:F0},{p.Y:F0}) and no other eligible window";
        var b = w.Bounds;
        var area = world.Nearest((b.Min + b.Max) / 2).Work;
        return $"pointer window 0x{w.Handle:X} bounds=({b.Left:F0},{b.Top:F0})-({b.Right:F0},{b.Bottom:F0}) " +
            $"work=({area.Left:F0},{area.Top:F0})-({area.Right:F0},{area.Bottom:F0}) pushable={w.Pushable} " +
            $"maximized={w.Maximized} widthRatio={b.X.Length / area.X.Length:F2} " +
            $"exposedSides={Array.FindAll(world.Walls, x => x.Handle == w.Handle).Length}";
    }
}

public enum PushResult { Waiting, Moved, Blocked, Lost }

public sealed class WindowPush(PushPlan plan)
{
    public PushPlan Plan { get; } = plan;
    public float Actual { get; private set; }
    public int Requested { get; private set; }
    public bool Accepted { get; private set; }
    public bool Blocked { get; private set; } = plan.Window.Maximized;
    public bool Complete => Actual * Plan.Sign == Plan.Distance && !Blocked;
    public bool Moving { get; private set; }
    double firstRequest = double.NaN, thirtyRequested = double.NaN;
    public static float Stroke(float elapsed)
    {
        // Four smooth power strokes. Even an 80 px move requests 32 px by
        // 0.40 s, leaving compositor time before the first stall decision.
        float t = Math.Clamp(elapsed / 1.42f, 0, 1);
        float cycles = 4 * (1.42f * t - .42f * t * t);
        float whole = MathF.Floor(cycles);
        return (whole + MotionDynamics.Smooth((cycles - whole - .05f) / .9f)) / 4;
    }

    // The observation is sampled BEFORE this tick's command. An earlier OS
    // message may still be in flight. Intermediate confirmations are valid.
    public PushResult Advance(DesktopWindow current, float elapsed, double now, Func<PushPlan, int, bool> tryMove)
    {
        var b = current.Bounds;
        var start = Plan.Window.Bounds;
        if (current.Handle == 0 || current.Handle != Plan.Window.Handle || current.ProcessId != Plan.Window.ProcessId ||
            current.Bar != BarEdge.None || !current.Pushable) return PushResult.Lost;
        if (current.Maximized || Blocked) { Blocked = true; return PushResult.Blocked; }
        float dx = b.Left - start.Left;
        if (b.Top != start.Top || b.Bottom != start.Bottom || b.X.Length != start.X.Length ||
            !Plan.SafeAt(dx) || dx * Plan.Sign > Requested + 1 || dx * Plan.Sign < Actual * Plan.Sign - 1)
            return PushResult.Lost;
        Actual = dx;
        if (Complete) return PushResult.Moved;
        if (elapsed <= 0) return PushResult.Waiting;
        if (now - firstRequest >= .45 && now - thirtyRequested >= .05)
        {
            if (MathF.Abs(Actual) < 3 && !Moving)
            {
                Blocked = true;
                return PushResult.Blocked;
            }
            if (MathF.Abs(Actual) >= 5) Moving = true;
        }

        int target = (int)MathF.Round(Plan.Distance * Stroke(elapsed));
        if (target > Requested)
        {
            // A return code alone cannot prove that a cross-thread window moved.
            if (double.IsNaN(firstRequest)) firstRequest = now;
            Requested = target;
            if (target >= 30 && double.IsNaN(thirtyRequested)) thirtyRequested = now;
            Accepted |= tryMove(Plan, Plan.Sign * target);
        }
        return PushResult.Waiting;
    }
}

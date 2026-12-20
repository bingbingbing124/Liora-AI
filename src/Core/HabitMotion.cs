using System;
using System.Numerics;
using DesktopPet.Behavior;
using DesktopPet.Character;
using DesktopPet.World;

namespace DesktopPet.Core;

// Dizzy and DuckSit: after being swung around, she reels, then flops into
// a duck sit (ぺたん座り) before getting up again.
public enum Habit { None, Tilt, LookDown, Nod, Sleep, Stretch, Dizzy, DuckSit }

public sealed partial class PetMotion
{
    public Habit Habit { get; private set; }
    public float HabitTime { get; private set; }
    public float TiltSign { get; private set; }
    public float Curl { get; private set; }
    public bool Resting => Habit is Habit.Nod or Habit.Sleep or Habit.Stretch;
    public bool DeepSleep => Habit == Habit.Sleep && HabitTime >= 1.4f;
    public bool Elevated => desktop != null && anchor.Handle != 0 && Lip < desktop.Nearest(Center).Work.Bottom - half.Y;
    public bool NearEdge => Elevated && TravelSpeed > 0 && (direction > 0 ?
        MathF.Min(Upper.X, path.End - FootInset) - Center.X : Center.X - MathF.Max(Lower.X, path.Start + FootInset)) < StandHeight * .097f;
    public float Glance => Habit == Habit.LookDown ? Envelope(1.45f) : 0;
    public float Tilt => Habit == Habit.Tilt ? TiltSign * Envelope(2.6f) : 0;
    public float Nod
    {
        get
        {
            if (Habit != Habit.Nod) return 0;
            float t = HabitTime % 2;
            return MotionDynamics.Smooth((t - .35f) / 1.3f) - MotionDynamics.Smooth((t - 1.65f) / .25f);
        }
    }
    public float Stretch => Habit == Habit.Stretch ? MathF.Sin(MathF.PI * MotionDynamics.Smooth(HabitTime / 1.45f)) : 0;
    public const float DizzySeconds = 2.4f, DuckSitSeconds = 5;
    public float Dizziness => Habit == Habit.Dizzy ? Envelope(DizzySeconds) : 0;
    float Envelope(float seconds) => MotionDynamics.Smooth(HabitTime / .4f) * MotionDynamics.Smooth((seconds - HabitTime) / .38f);
    float startCurl;
    public bool StartHabit(Intent intent, float side = 1)
    {
        if (!CanResize || Habit != Habit.None) return false;
        Habit = intent switch { Intent.Tilt => Habit.Tilt, Intent.LookDown => Habit.LookDown, Intent.Nap => Habit.Nod, _ => Habit.None };
        if (Habit == Habit.None) return false;
        HabitTime = 0;
        TiltSign = MathF.CopySign(1, side);
        Mode = Habit == Habit.Nod ? Travel.Sit : Travel.Stand;
        return true;
    }
    public void Wake()
    {
        if (Habit is not (Habit.Nod or Habit.Sleep)) { EndHabit(); return; }
        startCurl = Curl;
        Habit = Habit.Stretch;
        HabitTime = 0;
    }
    public void EndHabit()
    {
        if (Habit is Habit.Sleep or Habit.Nod or Habit.Stretch or Habit.DuckSit) Mode = Travel.Stand;
        Habit = Habit.None;
        HabitTime = Curl = 0;
    }
    void AdvanceHabit(float dt)
    {
        if (Habit == Habit.None) return;
        if (!Grounded || Dragging || Climbing || Navigating) { EndHabit(); return; }
        HabitTime += dt;
        switch (Habit)
        {
            case Habit.Tilt when HabitTime >= 2.6f: EndHabit(); break;
            case Habit.LookDown when HabitTime >= 1.45f:
                EndHabit();
                direction = -direction;
                Mode = Travel.Walk;
                break;
            case Habit.Nod when HabitTime >= 6:
                Habit = Habit.Sleep;
                HabitTime = 0;
                break;
            case Habit.Sleep: Curl = MotionDynamics.Smooth(HabitTime / 1.25f); break;
            case Habit.Dizzy when HabitTime >= DizzySeconds:
                Habit = Habit.DuckSit;
                HabitTime = 0;
                Mode = Travel.Sit;
                break;
            case Habit.DuckSit when HabitTime >= DuckSitSeconds: EndHabit(); break;
            case Habit.Stretch:
                Curl = startCurl * (1 - MotionDynamics.Smooth(HabitTime / .58f));
                if (HabitTime >= 1.45f) EndHabit();
                break;
        }
    }

    public Vector2? VisitTarget(nint focus, bool climb)
    {
        if (desktop == null) return null;
        var graph = new PlatformNavGraph(desktop, StandHeight, settings.Gravity);
        float best = float.PositiveInfinity;
        Vector2? target = null;
        foreach (var edge in desktop.Ledges)
        {
            if (edge.Handle == anchor.Handle || edge.Span.Length < FootInset * 2 + 1) continue;
            var w = Array.Find(desktop.Windows, item => item.Handle == edge.Handle);
            if (w.Bar != BarEdge.None) continue;
            float x = (edge.Span.Start + edge.Span.End) * .5f;
            var work = desktop.Nearest(new(x, edge.Y)).Work;
            if (edge.Y < work.Top + StandHeight || edge.Y > work.Bottom || x < work.Left + half.X || x > work.Right - half.X) continue;
            var point = new Vector2(x, edge.Y);
            if (climb && graph.Plan(Center, edge, x, true).Kind != RouteKind.Catch) continue;
            float cost = Vector2.Distance(Center, point) * (w.Handle == focus ? .28f : 1);
            if (cost < best) { best = cost; target = point; }
        }
        return target;
    }
}

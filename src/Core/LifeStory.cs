using System;
using System.Numerics;
using DesktopPet.Behavior;

namespace DesktopPet.Core;

public enum StoryKind { Patrol, Bedtime, Hide, Tail, Push, Welcome }
public enum StoryStep { Travel, Look, Sit, Doze, Approach, Watch, Exit, Curl, Reach, Relax, Push, Greet, Stretch }

// One director run owns every step. No timer callback may outlive the run.
public sealed class LifeStory(PetMotion pet, StoryKind kind, Reunion reunion, float night)
{
    public StoryKind Kind => kind;
    public StoryStep Step { get; private set; }
    public float Age { get; private set; }
    public string Id => kind == StoryKind.Push ? "push_window" : "story_" + kind;
    public bool NeedsWindow => kind == StoryKind.Push || kind == StoryKind.Hide && Step != StoryStep.Look ||
        Step == StoryStep.Travel && target != 0;
    nint target;
    uint pid;
    double since;

    void Enter(StoryStep step, double now)
    {
        Step = step;
        since = now;
        Age = 0;
    }

    internal bool Begin(double now, nint foreground, bool windows, Func<bool>? push)
    {
        if (!pet.CanResize || pet.Habit != Habit.None) return false;
        switch (kind)
        {
            case StoryKind.Push:
                if (!windows || push?.Invoke() != true) return false;
                Enter(StoryStep.Approach, now);
                return true; // WindowPush revalidates the actual window before every write.
            case StoryKind.Hide:
                if (windows && pet.TogglePeek(foreground, appOnly: true))
                {
                    Enter(StoryStep.Approach, now);
                    target = pet.PeekHandle;
                    pid = pet.ProcessOf(target);
                    return true;
                }
                pet.Choose(Travel.Stand);
                Enter(StoryStep.Look, now);
                break;
            case StoryKind.Patrol:
                bool visited = windows && pet.VisitTarget(foreground, false) is { } point && pet.GoTo(point);
                if (!visited && !pet.WalkToRest(false)) return false;
                Enter(StoryStep.Travel, now);
                break;
            case StoryKind.Bedtime:
                if (pet.WalkToRest(true)) Enter(StoryStep.Travel, now);
                else if (pet.SafeSeat) Sit(now);
                else return false;
                break;
            case StoryKind.Tail:
                if (!pet.SafeSeat) return false;
                Sit(now);
                break;
            case StoryKind.Welcome:
                if (pet.Moving) return false;
                Enter(StoryStep.Greet, now);
                break;
            default: return false;
        }
        target = pet.Destination;
        pid = pet.ProcessOf(target);
        return true;
    }

    void Sit(double now)
    {
        pet.Choose(Travel.Sit);
        Enter(StoryStep.Sit, now);
    }

    internal ActionResult? Advance(double now)
    {
        Age = (float)(now - since);
        if (Age < 0) return ActionResult.Interrupted;
        if (kind == StoryKind.Push)
        {
            if (pet.Play == PlayPhase.Push && Step != StoryStep.Push) Enter(StoryStep.Push, now);
            if (pet.Play is PlayPhase.Approach or PlayPhase.Push) return null;
            if (Step != StoryStep.Push) return ActionResult.TargetLost;
            if (!pet.PushAccepted) return ActionResult.Denied;
            return pet.PushConfirmed ? ActionResult.Completed : ActionResult.Failed;
        }
        if (target != 0 && !pet.HasWindow(target, pid)) return ActionResult.TargetLost;
        if (Step is StoryStep.Approach or StoryStep.Watch or StoryStep.Exit)
        {
            if (Step == StoryStep.Exit)
            {
                if (pet.PeekHandle != 0 || !pet.Grounded) return null;
                return ActionResult.Completed;
            }
            if (pet.PeekHandle != target || pet.PeekPhase == PeekStage.Exit) return ActionResult.TargetLost;
            if (Step == StoryStep.Approach && pet.PeekPhase == PeekStage.Watch) Enter(StoryStep.Watch, now);
            if (Step == StoryStep.Watch && Age >= 2.6f)
            {
                pet.Choose(Travel.Stand);
                Enter(StoryStep.Exit, now);
            }
            return null;
        }
        if (Step == StoryStep.Travel && (pet.Navigating || pet.Climbing)) return null;
        if (!pet.Grounded || pet.AnchorHandle != target) return ActionResult.TargetLost;
        if (Step is StoryStep.Sit or StoryStep.Curl or StoryStep.Reach or StoryStep.Relax &&
            (pet.Mode != Travel.Sit || !pet.SafeSeat)) return ActionResult.TargetLost;
        switch (Step)
        {
            case StoryStep.Travel:
                if (!pet.CanResize) break;
                if (kind == StoryKind.Bedtime) Sit(now);
                else { pet.Choose(Travel.Stand); Enter(StoryStep.Look, now); }
                break;
            case StoryStep.Look:
                if (Age >= 2.8f) return ActionResult.Completed;
                break;
            case StoryStep.Sit when Age >= 1.2f:
                if (kind == StoryKind.Tail) Enter(StoryStep.Curl, now);
                else if (pet.StartHabit(Intent.Nap)) Enter(StoryStep.Doze, now);
                else return ActionResult.Interrupted;
                break;
            case StoryStep.Doze:
                if (pet.DeepSleep) return ActionResult.Completed;
                if (pet.Habit is not (Habit.Nod or Habit.Sleep)) return ActionResult.Interrupted;
                break;
            case StoryStep.Curl:
                pet.TailCurl = Smooth(Age / 1.3f);
                if (Age >= 1.5f) Enter(StoryStep.Reach, now);
                break;
            case StoryStep.Reach:
                pet.TailReach = Smooth(Age / .75f);
                if (Age >= 1.55f) Enter(StoryStep.Relax, now);
                break;
            case StoryStep.Relax:
                pet.TailReach = 1 - Smooth(Age / .65f);
                pet.TailCurl = 1 - Smooth((Age - .35f) / 1.15f);
                if (Age >= 1.6f) return ActionResult.Completed;
                break;
            case StoryStep.Greet:
                if (Age >= Attention.WelcomeDuration(reunion))
                {
                    if (reunion != Reunion.Overnight && (night < .65f || reunion != Reunion.LongAway))
                        return ActionResult.Completed;
                    pet.StretchAfterGreeting();
                    Enter(StoryStep.Stretch, now);
                }
                break;
            case StoryStep.Stretch when pet.Habit == Habit.None: return ActionResult.Completed;
        }
        return null;
    }

    static float Smooth(float value)
    {
        float t = Math.Clamp(value, 0, 1);
        return t * t * (3 - 2 * t);
    }

    public Expression Cue(Feeling feeling) => Step switch
    {
        StoryStep.Greet => Attention.Welcome(reunion, Age, feeling, night),
        StoryStep.Look => new(feeling, AttentionKind.Foreground,
            new(.78f * MathF.Sin(Age * MathF.Tau / 2.8f), -.13f)),
        StoryStep.Curl or StoryStep.Reach or StoryStep.Relax =>
            new(feeling, AttentionKind.Foreground, new Vector2(-.76f, .82f) * pet.TailCurl, .4f * pet.TailReach),
        _ => new(feeling)
    };

    internal void Release(ActionResult result)
    {
        pet.TailReach = pet.TailCurl = 0;
        if (result == ActionResult.Completed || pet.Dragging) return;
        if (kind == StoryKind.Push)
        {
            if (result != ActionResult.Failed && pet.Game == Intent.Push) pet.ReleasePlay(true);
        }
        else if (Step is StoryStep.Travel or StoryStep.Approach or StoryStep.Watch) pet.CancelJourney();
        else if (Step == StoryStep.Doze && pet.Habit is Habit.Sleep or Habit.Nod) pet.Wake();
        else if (Step == StoryStep.Stretch && pet.Habit == Habit.Stretch) pet.EndHabit();
    }
}

public sealed partial class PetMotion
{
    public float TailCurl { get; internal set; }
    internal Habits? Preferences { get; set; }
    internal World.DesktopRect CurrentWork => desktop?.Nearest(Center).Work ?? default;
    public float TailReach { get; internal set; }
    internal bool SafeSeat => CanResize && desktop != null && path.Length >= half.X * 2 &&
        path.Contains(Center.X - FootInset) && path.Contains(Center.X + FootInset);
    internal void StretchAfterGreeting()
    {
        startCurl = 0;
        Habit = Habit.Stretch;
        HabitTime = 0;
    }
    internal bool WalkToRest(bool bedtime)
    {
        if (desktop == null) return false;
        var work = desktop.Nearest(Center).Work;
        float lo = MathF.Max(path.Start, work.Left) + half.X;
        float hi = MathF.Min(path.End, work.Right) - half.X;
        if (lo >= hi) return false;
        float mid = (lo + hi) / 2;
        float x = bedtime ? (Center.X < mid ? lo : hi) :
            Math.Clamp(Center.X + (Center.X < mid ? 1 : -1) * StandHeight * .65f, lo, hi);
        if (bedtime && Preferences != null && SafeSeat && work.Contains(Center) &&
            Center.Y - half.Y >= work.Top && Center.Y + half.Y <= work.Bottom + .5f)
        {
            if (AnchorHandle != 0 && !Array.Exists(desktop.Ledges, edge => edge.Handle == AnchorHandle &&
                edge.Span == path && MathF.Abs(edge.Y - Center.Y - half.Y) < .5f)) return false;
            x = Preferences.Choose(work, Center, lo, hi, x);
        }
        return MathF.Abs(x - Center.X) > 2 && Chase(x);
    }
}

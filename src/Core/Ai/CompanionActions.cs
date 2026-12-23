using System;
using System.Collections.Generic;
using System.Numerics;
using DesktopPet.Behavior;
using DesktopPet.Core.Events;

namespace DesktopPet.Core.Ai;

// The queue orders model commands. Motion and animation progress are observed
// by the same director used by tray, local touch and autonomous actions.
public sealed class CompanionActions
{
    public const int MaxSteps = 4;
    const double MaxDuration = 40;
    double expires;
    readonly Queue<(CompanionCommand Command, WindowLabel? Window)> queue = new();
    readonly ActionDirector director;
    readonly bool standalone;
    long owner;
    int step;
    double until, deadline, next, lastTick;
    string holding = "";
    bool exiting, replacing;
    public bool ControlsPeek => holding == "peek_window" && owner == director.Owner;
    public bool Locked(double now) => queue.Count > 0 || owner != 0 && owner == director.Owner &&
        (director.Current != null || now < until);

    public CompanionActions(ActionDirector? shared = null)
    {
        standalone = shared == null;
        director = shared ?? new(new CompanionEventBus(), _ => 0);
    }

    public void Enqueue(CompanionCommand[] actions, Perception seen, double now)
    {
        if (actions.Length == 0) return;
        replacing = owner != 0;
        queue.Clear();
        expires = now + MaxDuration;
        foreach (var action in actions)
            if (actions.Length > MaxSteps || !CompanionCommand.Allowed(action.Name) ||
                action.Name != "fly_to_window" && action.Target.Length != 0)
            {
                director.Reject(action.Name is "push_window" or "tug_cursor" ? action.Name : "unknown",
                    ActionSource.Model, ActionResult.Denied, "动作超限或不允许");
                return;
            }
        foreach (var action in actions)
            queue.Enqueue((action, seen.Resolve(action)));
        deadline = now + 30;
        next = now;
        step = 0;
    }

    public void Cancel(PetMotion pet)
    {
        queue.Clear();
        Release(pet, true);
        exiting = replacing = false;
        expires = 0;
    }

    void Release(PetMotion pet, bool cancel)
    {
        if (owner != 0 && owner == director.Owner)
        {
            if (cancel && director.Current != null) director.Finish(owner, ActionResult.Interrupted, "指令取消");
            if (!pet.Dragging && director.Owner == owner)
            {
                if (holding == "sleep" && pet.Habit is Habit.Nod or Habit.Sleep) pet.Wake();
                if (holding == "peek_window" && pet.PeekHandle != 0) pet.Choose(Travel.Stand);
                if (holding == "pounce_cursor" && pet.Pounce == PouncePhase.Tracking) pet.Choose(Travel.Stand);
                if (holding is "walk" or "light_jog" or "fast_run") pet.Choose(Travel.Stand);
                if (cancel)
                {
                    if (holding is "fly_to_window" or "fly_to_active_window" or "return_taskbar" or "climb_window" or "pounce_cursor" or "lower_right" or "lower_left" or "come_near")
                        pet.CancelJourney();
                    if (holding == "swing_cursor" && pet.Game == Intent.Latch) pet.ReleasePlay(true);
                    if (holding is "tilt_head" or "edge_look_down") pet.EndHabit();
                }
            }
        }
        holding = "";
        owner = 0;
        until = 0;
    }

    public void Tick(double now, PetMotion pet, SafetySample input, bool windows, bool mouse, Vector2 cursor, float head,
        Func<Intent, bool> perform, Action tail, bool quiet = false)
    {
        if (standalone) director.Advance(now, (float)Math.Max(0, now - lastTick), pet);
        lastTick = now;
        if (expires > 0 && (now >= expires || !double.IsFinite(now)))
        {
            if (owner != 0 && director.Owner == owner) director.Finish(owner, ActionResult.TimedOut, "表演到期");
            Cancel(pet);
            return;
        }
        bool lostPermission = !windows && holding is ("fly_to_window" or "fly_to_active_window" or "climb_window" or "peek_window") ||
            !mouse && holding is ("pounce_cursor" or "swing_cursor" or "come_near");
        static bool Intrusive(string name) => name is "swing_cursor" or "pounce_cursor" or "light_jog" or "fast_run"
            or "walk" or "fly_to_window" or "fly_to_active_window" or "climb_window" or "peek_window";
        if (input.Escape || input.Blocked || pet.Dragging || lostPermission || owner != 0 && director.Owner != owner ||
            quiet && (Intrusive(holding) || queue.TryPeek(out var upcoming) && Intrusive(upcoming.Command.Name)))
        { Cancel(pet); return; }
        if (replacing)
        {
            Release(pet, true);
            exiting = replacing = false;
        }
        if (queue.Count != 0 && now >= deadline)
        {
            var expired = queue.Peek().Command.Name;
            Cancel(pet);
            director.Reject(CompanionCommand.Allowed(expired) ? expired : "unknown", ActionSource.Model, ActionResult.TimedOut, "排队超时");
            return;
        }
        if (owner != 0 && director.Current == null)
        {
            if (director.OwnerResult is not { Result: ActionResult.Completed } result || result.Run != owner)
            { Cancel(pet); return; }
            if (holding == "peek_window" && pet.PeekPhase != PeekStage.Watch ||
                holding == "sleep" && !pet.DeepSleep)
            { Cancel(pet); return; }
            if (now >= until) Release(pet, false);
        }
        if (director.Current != null || !queue.TryPeek(out var item) || now < next || pet.Busy || input.Button) return;
        string name = item.Command.Name;
        if (!CompanionCommand.Allowed(name))
        {
            Cancel(pet);
            director.Reject(name is "push_window" or "tug_cursor" ? name : "unknown", ActionSource.Model, ActionResult.Denied, "模型无此权限");
            return;
        }
        if (windows && name is ("fly_to_active_window" or "fly_to_window") &&
            (item.Window is not { } goal || !pet.HasWindow(goal.Handle, goal.Pid)))
        {
            Cancel(pet);
            director.Reject(name, ActionSource.Model, ActionResult.TargetLost, "窗口已失效");
            return;
        }
        if (input.Typing && name is "swing_cursor" or "pounce_cursor") return;
        if (pet.PeekHandle != 0 && name is not ("peek_window" or "exit_peek"))
        {
            if (!exiting) { pet.Choose(Travel.Stand); exiting = true; }
            return;
        }
        exiting = false;
        if (name != "exit_peek" && !(name == "peek_window" && pet.PeekHandle != 0) && !pet.CanResize) return;
        if (pet.Habit is Habit.Nod or Habit.Sleep && name is not ("wake_up" or "sleep"))
        {
            pet.Wake();
            return;
        }
        if (pet.Habit == Habit.Stretch) return;
        bool Dispatch()
        {
            switch (name)
            {
                case "come_near": case "lower_left": case "lower_right":
                    return (name != "come_near" || mouse) && pet.GoToSafePlace(name, cursor);
                case "happy_tail": tail(); return true;
                case "fly_to_window": case "fly_to_active_window":
                    return windows && item.Window is { } w && pet.FlyTo(w.Handle, w.Pid);
                case "pounce_cursor":
                    return mouse && !input.Cancel && pet.ChasePointer(cursor, head, visualOnly: true);
                case "peek_window":
                    return windows && (pet.PeekHandle != 0 || pet.TogglePeek());
                case "exit_peek":
                    if (pet.PeekHandle == 0) return false;
                    pet.Choose(Travel.Stand);
                    return true;
                case "wake_up":
                    pet.Wake();
                    return true;
            }
            var intent = name switch
            {
                "walk" => Intent.Stroll, "light_jog" => Intent.Jog, "fast_run" => Intent.Sprint,
                "sit" => Intent.Rest, "sleep" => Intent.Nap, "return_taskbar" => Intent.Taskbar,
                "climb_window" when windows => Intent.Climb, "swing_cursor" when mouse => Intent.Latch,
                "tilt_head" => Intent.Tilt, "edge_look_down" => Intent.LookDown, _ => Intent.None
            };
            return name == "sleep" && pet.Resting || intent != Intent.None && perform(intent);
        }

        queue.Dequeue();
        if (ActionCatalog.Find(name) is { } pose && pet.Mode != Travel.Stand && director.Available(pose))
            pet.Choose(Travel.Stand);
        if (!director.Start(name, ActionSource.Model, now, pet, Dispatch, ++step))
        { Cancel(pet); return; }
        owner = director.Owner;
        holding = name;
        double hold = name switch
        {
            "sit" or "peek_window" => 22, "sleep" => 30, "walk" or "light_jog" or "fast_run" => 15,
            "pounce_cursor" => 18, "swing_cursor" => 8, "happy_tail" => 3,
            "tilt_head" or "edge_look_down" or "wake_up" => 3, _ => 0
        };
        until = now + hold;
        next = now + (name switch
        {
            "walk" or "light_jog" or "fast_run" => 2, "sleep" or "peek_window" => hold,
            "sit" => 1, _ => .05
        });
        deadline = next + 30;
    }
}

public sealed class ObservationTimer
{
    double elapsed, cooldown;
    public void Reset() => elapsed = 0;
    public bool Due(double dt, int minutes, bool paused, float chattiness = 1)
    {
        if (minutes <= 0) { Reset(); return false; }
        if (paused || chattiness <= 0) return false;
        elapsed += dt * chattiness;
        if (elapsed < minutes * 60) return false;
        Reset();
        return true;
    }
    public bool TryReaction(double now, float chattiness = 1)
    {
        if (chattiness <= 0 || now < cooldown) return false;
        cooldown = now + 120 / Math.Min(1, chattiness);
        return true;
    }
}

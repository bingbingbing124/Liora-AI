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
    ActionDefinition? holding;
    bool exiting, replacing, namedWindows;
    public bool ControlsPeek => holding?.End == Completion.Peek && owner == director.Owner;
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
        namedWindows = !seen.Private && seen.Active != 0;
        foreach (var action in actions)
            if (actions.Length > MaxSteps || !ActionOffer.Accepts(action, seen.Offered ?? CompanionCommand.Names))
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

    public void CloseDesk()
    {
        if (owner == 0 || owner != director.Owner || director.Desk == null) return;
        queue.Clear();
        director.Desk.Close();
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
                if (holding?.End == Completion.Sleep && pet.Habit is Habit.Nod or Habit.Sleep) pet.Wake();
                if (holding?.End == Completion.Peek && pet.PeekHandle != 0) pet.Choose(Travel.Stand);
                if (holding?.End == Completion.Pounce && pet.Pounce == PouncePhase.Tracking) pet.Choose(Travel.Stand);
                if (holding?.End == Completion.Moving) pet.Choose(Travel.Stand);
                if (cancel)
                {
                    if (holding?.End is Completion.Window or Completion.Taskbar or Completion.Pounce or Completion.SafePlace)
                        pet.CancelJourney();
                    if (holding?.Intent == Intent.Latch && pet.Game == Intent.Latch) pet.ReleasePlay(true);
                    if (holding?.Intent is Intent.Tilt or Intent.LookDown) pet.EndHabit();
                }
            }
        }
        holding = null;
        owner = 0;
        until = 0;
    }

    public void Tick(double now, PetMotion pet, SafetySample input, bool windows, bool mouse, Vector2 cursor, float head,
        Func<Intent, bool> perform, Action tail, bool quiet = false, bool mischief = false, bool focused = false, bool speaking = false,
        bool reading = false)
    {
        if (standalone) director.Advance(now, (float)Math.Max(0, now - lastTick), pet);
        lastTick = now;
        if (expires > 0 && (now >= expires || !double.IsFinite(now)))
        {
            if (owner != 0 && director.Owner == owner) director.Finish(owner, ActionResult.TimedOut, "表演到期");
            Cancel(pet);
            return;
        }
        var permissions = new ActionPermissions(windows, mouse, mischief);
        bool Blocked(ActionDefinition? action) => action != null &&
            (!action.Permitted(permissions, namedWindows) || ActionOffer.Suppressed(action, quiet, reading) ||
             focused && CompanionMood.BlockedInFocus(action));
        if (input.Escape || input.Blocked || pet.Dragging || owner != 0 && director.Owner != owner ||
            Blocked(holding) || queue.TryPeek(out var upcoming) && Blocked(ActionCatalog.Lookup(upcoming.Command.Name)))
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
            if (holding?.End == Completion.Peek && pet.PeekPhase != PeekStage.Watch ||
                holding?.End == Completion.Sleep && !pet.DeepSleep)
            { Cancel(pet); return; }
            if (now >= until) Release(pet, false);
        }
        if (director.Current != null || !queue.TryPeek(out var item) || now < next || pet.Busy || input.Button) return;
        string name = item.Command.Name;
        if (ActionCatalog.Lookup(name) is not { } definition || !definition.Allows(ActionSource.Model))
        {
            Cancel(pet);
            director.Reject(name is "push_window" or "tug_cursor" ? name : "unknown", ActionSource.Model, ActionResult.Denied, "模型无此权限");
            return;
        }
        if (definition.Requires.HasFlag(Requirement.Titles) &&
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
            var intent = definition.Intent;
            return name == "sleep" && pet.Resting || intent != Intent.None && perform(intent);
        }

        if (definition is Performance pose)
        {
            // Wait within the queue budget, before the clip's own timeout starts.
            if (speaking && pose.Prop?.Lip != null) return;
            // Preserve seated and dual-pose clips. The animation may settle after the physics mode changes.
            if (pose.Daily == null && pet.Mode != Travel.Stand && director.Available(pose))
                pet.Choose(Travel.Stand);
            if (pose.Fits(pet) && !director.ReadyFor(pose)) return;
        }
        queue.Dequeue();
        if (!definition.Fits(pet) && !(definition.End == Completion.Sleep && pet.Resting ||
            definition.End == Completion.Peek && pet.PeekHandle != 0))
        {
            Cancel(pet);
            director.Reject(name, ActionSource.Model, ActionResult.Denied, "当前姿态不适用");
            return;
        }
        if (!director.Start(name, ActionSource.Model, now, pet, Dispatch, ++step))
        { Cancel(pet); return; }
        owner = director.Owner;
        holding = definition;
        until = now + definition.Hold;
        next = now + definition.StepDelay;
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

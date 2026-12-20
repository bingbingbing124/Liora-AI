using System;
using System.Collections.Generic;
using System.Numerics;
using DesktopPet.Behavior;

namespace DesktopPet.Core.Ai;

// Advances on the same clock as the local brain. All desktop writes continue
// through the existing automatic-action path and its safety checks.
public sealed class CompanionActions
{
    readonly Queue<(CompanionCommand Command, WindowLabel? Window)> queue = new();
    double until, deadline, next;
    string holding = "";
    bool exiting;
    public bool ControlsPeek => holding == "peek_window";
    public bool Locked(double now) => queue.Count > 0 || now < until;

    public void Enqueue(CompanionCommand[] actions, Perception seen, double now)
    {
        if (actions.Length == 0) return;
        queue.Clear();
        foreach (var action in actions) queue.Enqueue((action, seen.Resolve(action)));
        deadline = now + 30;
        next = now;
    }

    public void Cancel(PetMotion pet)
    {
        queue.Clear();
        Release(pet);
        exiting = false;
    }
    void Release(PetMotion pet)
    {
        if (holding == "sleep" && pet.Habit is Habit.Nod or Habit.Sleep) pet.Wake();
        if (holding == "peek_window" && pet.PeekHandle != 0) pet.Choose(Travel.Stand);
        if (holding == "pounce_cursor" && pet.Pounce == PouncePhase.Tracking) pet.Choose(Travel.Stand);
        holding = "";
        until = 0;
    }

    public void Tick(double now, PetMotion pet, SafetySample input, bool windows, bool mouse, Vector2 cursor, float head,
        Func<Intent, bool> perform, Action tail)
    {
        if (input.Escape) { Cancel(pet); return; }
        if (now >= until && holding != "") Release(pet);
        if (now >= deadline) queue.Clear();
        if (!queue.TryPeek(out var item) || now < next || pet.Dragging || pet.Busy || input.Button) return;
        string name = item.Command.Name;
        if (input.Typing && name is "push_window" or "swing_cursor" or "tug_cursor" or "pounce_cursor")
        {
            if (now > deadline - 27) queue.Dequeue();
            return;
        }
        if (name == "happy_tail")
        {
            queue.Dequeue();
            tail();
            until = Math.Max(until, now + 3);
            next = now + 1.8;
            return;
        }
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

        queue.Dequeue();
        bool started;
        switch (name)
        {
            case "fly_to_window":
            case "fly_to_active_window":
                started = windows && item.Window is { } w && pet.FlyTo(w.Handle, w.Pid);
                break;
            case "pounce_cursor":
                started = mouse && !input.Cancel && pet.ChasePointer(cursor, head);
                break;
            case "peek_window":
                started = windows && (pet.PeekHandle != 0 || pet.TogglePeek());
                break;
            case "exit_peek":
                started = pet.PeekHandle != 0;
                if (started) pet.Choose(Travel.Stand);
                break;
            case "wake_up":
                pet.Wake();
                started = true;
                break;
            default:
                var intent = name switch
                {
                    "walk" => Intent.Stroll, "light_jog" => Intent.Jog, "fast_run" => Intent.Sprint,
                    "sit" => Intent.Rest, "sleep" => Intent.Nap, "return_taskbar" => Intent.Taskbar,
                    "climb_window" when windows => Intent.Climb, "push_window" when windows => Intent.Push,
                    "swing_cursor" when mouse => Intent.Latch, "tug_cursor" when mouse => Intent.Tug,
                    "tilt_head" => Intent.Tilt, "edge_look_down" => Intent.LookDown, _ => Intent.None
                };
                if (intent is Intent.Tilt or Intent.LookDown or Intent.Nap && pet.Habit is Habit.LookDown or Habit.Tilt)
                    pet.EndHabit();
                started = name == "sleep" && pet.Resting || intent != Intent.None && perform(intent);
                break;
        }
        if (!started) return;
        holding = name;
        double hold = name switch
        {
            "sit" or "peek_window" => 22, "sleep" => 30, "walk" or "light_jog" or "fast_run" => 15,
            "pounce_cursor" => 18, "swing_cursor" or "tug_cursor" or "push_window" => 8,
            "tilt_head" or "edge_look_down" or "wake_up" => 3, _ => 5
        };
        until = now + hold;
        next = now + (name switch
        {
            "walk" or "light_jog" or "fast_run" => 2, "sleep" or "peek_window" => hold,
            "sit" => 1, "tilt_head" => 2.6, "edge_look_down" => 1.45, _ => .05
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

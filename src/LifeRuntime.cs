using System;
using DesktopPet.Behavior;
using DesktopPet.Core;
using DesktopPet.Core.Events;
using Godot;
using Point = System.Numerics.Vector2;

namespace DesktopPet;

public partial class Main
{
    readonly FocusBuffer focusBuffer = new();
    readonly DesktopRecovery recovery = new();
    bool Quiet => tray?.Quiet == true || input.Blocked || focusBuffer.Reading;
    double nextTail;

    void SilenceAutonomy()
    {
        if (director.Current is { Source: ActionSource.Autonomous } run &&
            (run.Id != "companion_office" || tray?.Quiet == true || input.Blocked))
            director.Interrupt("安静陪伴");
        if (automaticPlay) CancelPlay();
        // A walk can continue after its action has reported the first step.
        if (director.OwnerResult?.Source == ActionSource.Autonomous &&
            director.Current == null && !touch.Pressed && body.CanResize && body.Habit == Habit.None &&
            body.Mode is Travel.Walk or Travel.LightJog or Travel.FastRun)
            body.Choose(Travel.Sit);
    }

    bool TryStory(Intent action, double now, Point cursor)
    {
        StoryKind? kind = action switch
        {
            Intent.Explore or Intent.Stroll => StoryKind.Patrol,
            Intent.Peek => StoryKind.Hide,
            Intent.Nap => StoryKind.Bedtime,
            Intent.Rest when now >= nextTail && !emotion.Current.Reserved => StoryKind.Tail,
            Intent.Push => StoryKind.Push,
            _ => null
        };
        if (kind == null) return false;
        bool started = director.StartStory(kind.Value, now, body, focused,
            tray!.WindowsEnabled && action != Intent.Stroll, () => Perform(Intent.Push, cursor, true));
        if (started)
        {
            if (kind == StoryKind.Tail) nextTail = now + 90;
            if (kind != StoryKind.Push) events.Publish(new ActionChosen(action, true));
        }
        // A skipped tail game can still rest. Never downgrade safety on travel or push.
        return started || kind != StoryKind.Tail;
    }

    void CheckDesktop(double now)
    {
        var decision = recovery.Check(now, body.Center, dpi, snapshot!.Monitors,
            body.Dragging || touch.Pressed, !body.Grounded && !body.Busy && !body.Navigating && !body.Climbing,
            body.Navigating || body.Climbing);
        if (decision is RecoveryDecision.Keep or RecoveryDecision.Recheck) return;
        if (decision == RecoveryDecision.Emergency)
        {
            touch = new();
            if (body.Dragging) body.CancelGrab();
        }
        Recall();
        if (traceActions) GD.Print($"RECOVERY {decision}");
    }
}

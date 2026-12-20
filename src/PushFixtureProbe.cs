using System;
using DesktopPet.Behavior;
using DesktopPet.Core;
using DesktopPet.Platform.Windows;
using DesktopPet.World;
using Godot;

namespace DesktopPet;

public partial class Main
{
    nint pushFixture;
    double fixtureStarted;
    void DrivePushFixture(double now)
    {
        if (!OperatingSystem.IsWindows() || platform is not Win32DwmBridge native ||
            !native.IsPushFixture(pushFixture)) throw new InvalidOperationException("Missing opt-in push fixture");
        if (fixtureStarted == 0) fixtureStarted = now;
        var inputState = platform.SampleInput(now, out _);
        if (now - fixtureStarted > 9) throw new TimeoutException("Push fixture timeout");
        if (now - fixtureStarted < 1.45) return;
        if (inputState.Cancel)
        {
            if (push == null) return;
            throw new InvalidOperationException("Input interrupted fixture");
        }
        var w = platform.ReadPushTarget(pushFixture) ?? default;
        if (push == null)
        {
            var p = PushPlan.Find(DesktopTopologyBuilder.Build(snapshot!), body.Center * dpi,
                (w.Bounds.Min + w.Bounds.Max) / 2, body.HalfHeight * 2 * dpi, 111);
            if (p is not { } plan || plan.Window.Handle != pushFixture || plan.Distance != 111 ||
                !body.StartPlay(Intent.Push, plan.Contact(0) / dpi, 0, plan.Sign))
                throw new InvalidOperationException($"No safe path to fixture: {w}");
            push = new(plan);
        }
        var result = push.Advance(w, body.Play == PlayPhase.Push ? body.PlayTime : 0, now, platform.TryPush);
        body.TrackPlay(push.Plan.Contact(push.Actual) / dpi, result == PushResult.Moved);
        if (result == PushResult.Moved)
        {
            GD.Print($"Fixture DWM displacement={push.Actual}px, y={w.Bounds.Top}, size={w.Bounds.X.Length}x{w.Bounds.Y.Length}");
            GetTree().Quit();
        }
        else if (result is PushResult.Blocked or PushResult.Lost || body.Play == PlayPhase.Pant)
            throw new InvalidOperationException($"Push failed: {result} at {push.Actual}");
    }
}

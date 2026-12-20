using System;
using System.Linq;
using DesktopPet.Core;
using DesktopPet.World;
using Godot;
using Point = System.Numerics.Vector2;

namespace DesktopPet;

// Opt-in integration probe: scripted character input only. An external test
// fixture moves its own HWND, or headless mode substitutes a known snapshot.
public partial class Main
{
    nint probeHandle;
    Point initialContact;
    bool climbed, pulledUp, followed;
    string? walkClip, seatedClip;
    int supportedFrames;
    DesktopSnapshot SimulatedDesktop(int stage)
    {
        DesktopRect screen = new(0, 0, 1920, 1080);
        DesktopWindow probe = new(probeHandle, new(550 + stage * 10, 450 + stage * 8, 965 + stage * 10, 750 + stage * 8), 8);
        return new(screen, [new(screen, screen with { Bottom = 1040 }, true)], stage < 2 ? [probe] : [], false);
    }
    void DriveProbe()
    {
        if (frame == 0)
        {
            var edge = snapshot!.Windows.Single(w => w.Handle == probeHandle).Bounds;
            var p = edge.Min / dpi + new Point(-48, MathF.Min(edge.Y.Length / dpi - 12, 82 + body.HalfHeight * .56f));
            body.Grab(body.Center, 0); body.Drag(p, .2); body.Release(p, .4);
        }
        if (headless && supportedFrames == 255) RebuildDesktop(SimulatedDesktop(1));
        if (headless && supportedFrames == 265) RebuildDesktop(SimulatedDesktop(2));
    }
    void CheckProbe()
    {
        if (++frame > 480 || GetWindow().Size != expectedSize || hull.Polygon.Length < 3 || hull.Polygon.Any(p => !p.IsFinite()))
            throw new InvalidOperationException($"Desktop probe failed: climb={climbed}, pull={pulledUp}, supported={supportedFrames}, follow={followed}");
        climbed |= body.Climbing;
        pulledUp |= body.PullingUp;
        if (body.AnchorHandle == probeHandle && body.Grounded)
        {
            switch (++supportedFrames)
            {
                case 1: body.Mode = Travel.Walk; break;
                case 30: walkClip = animation.Playing; body.Mode = Travel.Run; break;
                case 220: body.Mode = Travel.Sit; break;
                case 250:
                    seatedClip = animation.Playing;
                    initialContact = body.Center;
                    GD.Print($"Probe ready: climb={climbed}, pull={pulledUp}, walk={walkClip}, seated={seatedClip}, contact={initialContact}");
                    break;
            }
            if (supportedFrames > 250 && !followed && body.Center.X > initialContact.X + 2 && body.Center.Y > initialContact.Y + 2)
            {
                followed = true;
                GD.Print($"Probe followed: delta={body.Center - initialContact}, lean={body.Lean}");
            }
        }
        if (followed && body.AnchorHandle == 0 && body.Surprised && !body.Grounded)
        {
            GD.Print($"Probe dropped: velocity={body.Velocity}");
            GetTree().Quit(climbed && pulledUp && walkClip == animation.WalkClip && seatedClip == animation.SeatClip ? 0 : 1);
        }
    }
}

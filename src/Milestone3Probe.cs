using System;
using System.Linq;
using DesktopPet.Core;
using DesktopPet.World;
using Godot;
using Point = System.Numerics.Vector2;

namespace DesktopPet;

// Opt-in deterministic desktop, with no system input injection or changes
// to pet_state.json. The same scenario can run on GL or headless.
public partial class Main
{
    bool m3Probe, sawLift, sawPeek, sawDuck, sawHang, sawLocal, sawGlide;
    Point press;
    float minClearance = float.PositiveInfinity;
    DesktopSnapshot M3Desktop()
    {
        DesktopRect Rect(float x, float y, float right, float bottom) => new DesktopRect(x, y, right, bottom).Scale(dpi);
        var screen = Rect(0, 0, 1920, 1080);
        return new(screen, [new(screen, Rect(0, 0, 1920, 1040), true, dpi)],
            [new(2, Rect(0, 1040, 1920, 1080), 0, BarEdge.Bottom),
             new(8, Rect(600, 340, 1120, 810), 8 * dpi)], false);
    }
    void DriveM3()
    {
        double t = frame / 60d;
        if (frame == 6) body.Choose(Travel.FastRun);
        if (frame == 112 && !body.GoTo(new(900, 420))) throw new InvalidOperationException("No flight");
        if (frame == 366 && !body.TogglePeek()) throw new InvalidOperationException($"Cannot peek: {body.Center} {body.RouteType}");
        if (frame == 451)
        {
            var palms = animation.Palms;
            var left = camera.UnprojectPosition(palms.Left);
            var right = camera.UnprojectPosition(palms.Right);
            float depth = (palms.Left.Z - phantom.FrontDepth) / baseScale;
            bool hitL = hull.Contains(new(left.X, left.Y)), hitR = hull.Contains(new(right.X, right.Y));
            bool gap = hull.Contains(new((left.X + right.X) * .5f, left.Y + 10));
            GD.Print($"M3 grip: Z={depth:F4}m left={left} right={right} lip={phantom.Planes[^1].Bounds.Top} hits={hitL}/{hitR} gap={gap}");
            sawPeek = hitL && hitR && !gap && MathF.Abs(depth - .04f) < .005f;
        }
        if (frame == 460) body.Duck();
        if (frame == 496)
        {
            var fixture = M3Desktop();
            RebuildDesktop(fixture with { Windows = [fixture.Windows[0]] });
            body.Recall();
            if (!body.TogglePeek() || body.PeekHandle != 2) throw new InvalidOperationException("No taskbar fallback");
        }
        if (frame == 568) { body.Recall(); scale.Request(.5f, 0); }
        if (frame == 575) scale.Request(2, 0);
        if (frame == 599) { scale.Request(1, 0); body.Recall(); }
        if (frame is 623 or 734)
        {
            bool leg = frame == 734;
            body.Recall();
            var p = animation.Palms.Left;
            press = desktopCenter + (leg ? new Point(23,110) : new Point(p.X,-p.Y));
            var hit = animation.Pick(press);
            GD.Print($"M3 grip test: {hit.Part} {hit.Reach} at {press - desktopCenter}");
            if (hit.Part != (leg ? GrabPart.LeftFoot : GrabPart.LeftHand)) throw new InvalidOperationException("Missed limb");
            body.Grab(press, t, hit);
        }
        if (frame is >= 623 and < 710 or >= 734 and < 860)
        {
            int i = frame >= 734 ? frame - 734 : frame - 623;
            float pull = Math.Clamp((i - 23) / 31f, 0, 1);
            body.Drag(press - new Point(190 * pull, 25 + 372 * pull), t);
            if (i == 12)
            {
                if (!body.Grounded) throw new InvalidOperationException("Small pull moved support");
                sawLocal = true;
            }
        }
        if (frame == 710) body.Recall();
        if (frame == 860) body.Release(press - new Point(190,397), t);
        if (frame == 960) body.Choose(Travel.FastRun);
        if (frame is >= 1005 and < 1110 && !body.Dragging)
        {
            press = animation.TailPoint;
            var hit = animation.Pick(press);
            if (hit.Part == GrabPart.Tail)
            {
                GD.Print($"M3 tail test: link={hit.Link}, reach={hit.Reach}");
                body.Grab(press, t, hit);
            }
        }
        if (body.Dragging && frame >= 1005)
        {
            float pull = Math.Clamp((frame - 1005) / 44f, 0, 1);
            body.Drag(press - new Point(95 * pull, 390 * pull), t);
        }
        if (frame == 1109)
        {
            if (body.Grip.Part != GrabPart.Tail) throw new InvalidOperationException("Missed tail");
            body.Recall();
        }
        if (frame == 1120)
        {
            var desktop = M3Desktop();
            RebuildDesktop(desktop with { Windows = [desktop.Windows[0],
                new(55, new DesktopRect(600, 640, 900, 880).Scale(dpi)),
                new(56, new DesktopRect(900, 648, 1190, 878).Scale(dpi))] });
            body.Grab(body.Center, t - .6);
            body.Drag(new(889, 440), t - .3);
            body.Release(new(889, 440), t);
        }
        if (frame == 1210)
        {
            if (body.AnchorHandle != 55) throw new InvalidOperationException("Missed step");
            RebuildDesktop(M3Desktop());
        }
    }
    void CheckM3()
    {
        minClearance = MathF.Min(minClearance, hull.BorderClearance);
        sawLift |= body.Flapping && body.LiftAcceleration > 1200;
        sawDuck |= body.Peeking && body.Shyness > .85f;
        sawHang |= body.Inversion > .9f;
        sawGlide |= body.Gliding && body.Velocity.Y < 180;
        if (GetWindow().Size != expectedSize || hull.Polygon.Any(p => !p.IsFinite())) throw new InvalidOperationException("M3 invalid viewport");
        if (frame is 570 or 576 or 600)
        {
            GD.Print($"M3 scale: {scale.Applied} viewport={expectedSize} lip={body.Lip}");
            if (MathF.Abs(body.Lip - 1040) > .1f) throw new InvalidOperationException("Foot slipped");
        }
        if (frame is 644 or 705 or 753 or 835 or 1098)
        {
            GD.Print($"M3 frame {frame} {body.Grip.Part}: target error={animation.GripError:F3}px");
            if (frame == 1098) GD.Print($"Tail point={animation.TailPoint - desktopCenter}, target={body.GripTarget - desktopCenter}");
            if (animation.GripError > 2) throw new InvalidOperationException("Unstable drag constraint");
        }
        if (++frame != 1450) return;
        GD.Print($"M3 lift={sawLift} peek={sawPeek} duck={sawDuck} smallPull={sawLocal} inversion={sawHang} glide={sawGlide} landed={body.Grounded} minBorder={minClearance:F2}");
        GetTree().Quit(sawLift && sawPeek && sawDuck && sawLocal && sawHang && sawGlide && body.Grounded && minClearance > 0 ? 0 : 1);
    }
}

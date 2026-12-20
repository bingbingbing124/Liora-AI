using System;
using DesktopPet.Core;
using Godot;
using Point = System.Numerics.Vector2;

namespace DesktopPet;

// Deterministic approaches on both sides of a known DWM rectangle.
// The probe supplies its own targets and never generates desktop input.
public partial class Main
{
    bool frameProbe;
    int touches;
    PouncePhase lastPounce;
    void DriveEdges()
    {
        double now = frame / 60d;
        if (frame >= 2082)
        {
            if (frame == 2082) { body.Recall(); scale.Request(1, 0); }
            if (frame == 2100)
            {
                press = body.Center + new Point(23, 110);
                var hit = animation.Pick(press);
                if (!hit.Leg) throw new InvalidOperationException("Missing ankle for shake test");
                body.Grab(press, now, hit);
            }
            if (frame >= 2101)
            {
                int i = frame - 2100;
                float lift = MathF.Min(1, i / 30f);
                float shake = i is >= 45 and < 165 ? MathF.Sin(i * MathF.Tau / 6) * 183 : 0;
                float dip = i is >= 81 and < 165 ? 310 * (1 - MathF.Cos((i - 81) * MathF.Tau / 42)) * .5f : 0;
                body.Drag(press - new Point(400 * lift + shake, 346 * lift - dip), now);
            }
            return;
        }
        void Place(Point p)
        {
            body.Recall();
            body.Grab(body.Center, now - .6);
            body.Drag(p, now - .3);
            body.Release(p, now);
        }
        if (frame >= 1550)
        {
            int stage = (frame - 1550) / 76;
            int step = (frame - 1550) % 76;
            if (frame == 1550)
            {
                var screen = new World.DesktopRect(0, 0, 1920, 1800).Scale(dpi);
                RebuildDesktop(new(screen, [new(screen, screen, true, dpi)],
                    [new(8, new World.DesktopRect(600, 640, 1120, 1470).Scale(dpi), 8 * dpi)], false));
            }
            if (step == 0) { body.Recall(); scale.Request(.5f + .25f * stage, 0); }
            if (step == 3) Place(new(600 - .41f * body.HalfHeight, 1120));
            return;
        }
        switch (frame)
        {
            case 5: Place(new(548, 653)); break;
            case 95: Place(new(1172, 653)); break;
            case 185: Place(new(410, 905)); break;
            case 425: Place(new(1320, 905)); break;
            case 665: Place(new(900, 164)); break;
            case 190:
            case 430:
            case 730:
            case 360:
            case 600:
            case 830:
                if (!body.TogglePeek()) throw new InvalidOperationException($"Toggle failed at {frame}");
                break;
            case 916:
            case 1080:
                body.Recall();
                if (!body.ChasePointer(body.Center - new Point(288, frame == 916 ? 234 : 526), body.Center.Y - 91))
                    throw new InvalidOperationException("No cursor approach");
                break;
            case 1400:
            case 1475:
                if (!body.Grounded) throw new InvalidOperationException("Pointer flight did not land");
                body.Recall();
                if (!body.ChasePointer(body.Center - new Point(frame == 1400 ? 111 : -48, frame == 1400 ? 91 : 0), body.Center.Y - 91))
                    throw new InvalidOperationException("No ground grab");
                break;
        }
    }
    void CheckEdges()
    {
        if (frame is 55 or 145 or 342 or 582 or 815)
        {
            var l = animation.Palms.Left;
            var r = animation.Palms.Right;
            var c = body.Peeking ? body.PeekContact : body.CatchPoint;
            GD.Print($"EDGE {frame} mask={body.MaskHandle} stage={body.PeekPhase} side={body.PeekSide} center={desktopCenter} edge={c} " +
                $"L={desktopCenter + new Point(l.X, -l.Y) - c} R={desktopCenter + new Point(r.X, -r.Y) - c} " +
                $"zL={(l.Z - phantom.FrontDepth) / baseScale:F4} zR={(r.Z - phantom.FrontDepth) / baseScale:F4}");
            if (body.MaskHandle != 8 || phantom.Planes.Length == 0) throw new InvalidOperationException("Missing frame");
        }
        if (body.Pounce == PouncePhase.Touch && lastPounce != body.Pounce)
        {
            touches++;
            GD.Print($"TOUCH {frame}: flight={body.WingPounce} center={body.Center} goal={body.PointerTarget}");
        }
        lastPounce = body.Pounce;
        var rect = snapshot!.Windows[^1].Bounds;
        var b = mapper.Local(rect, windowOrigin).Scale(1 / dpi);
        SetMeta("test_frame", frame);
        SetMeta("test_dpi", dpi);
        SetMeta("test_window", new Rect2(b.Left, b.Top, b.X.Length, b.Y.Length));
        SetMeta("test_cursor", new Vector2(body.PointerTarget.X - windowOrigin.X / dpi, body.PointerTarget.Y - windowOrigin.Y / dpi));
        SetMeta("test_touch", body.Pounce == PouncePhase.Touch);
        SetMeta("test_grab", body.GrabbingPointer && body.ReachBlend > .999f && body.Tap < .01f);
        SetMeta("test_reach", body.GrabbingPointer ? body.ReachBlend : 0);
        SetMeta("test_arm_span", (body.Facing > 0 ? animation.ArmLengths.X : animation.ArmLengths.Y) * baseScale);
        SetMeta("test_depth", phantom.FrontDepth);
        if (GetWindow().Size != expectedSize) throw new InvalidOperationException("Viewport resized");
        if (frame is >= 1550 and < 2082 && (frame - 1550) % 76 == 42 && !body.Climbing)
            throw new InvalidOperationException($"Failed scaled climb {scale.Applied}");
        if (frame == 1549 && !body.Grounded) throw new InvalidOperationException("Failed pounce landing");
        if (++frame == 2350)
        {
            GD.Print($"EDGE done: touches={touches}, both landed, scaled climb complete");
            GetTree().Quit(touches == 2 ? 0 : 1);
        }
    }
}

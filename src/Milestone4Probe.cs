using System;
using System.Linq;
using DesktopPet.Behavior;
using DesktopPet.Core;
using Godot;
using Point = System.Numerics.Vector2;

namespace DesktopPet;

// Synthetic pointer / frame only. Never authorize OS writes or touch user saves.
public partial class Main
{
    bool m4Probe, scaleProbe;
    float maxError, maxHang, maxTug, maxPush;
    bool sawPant, sawSleep, sawRecoil, sawStretch, sawAngle;
    int heldFrames, linked;
    Point intercept;
    void DriveM4()
    {
        void Start(Intent intent, Point point, int sign = 0)
        {
            body.Recall();
            if (!body.StartPlay(intent, point, .45f, sign)) throw new InvalidOperationException("M4 start " + intent);
        }
        if (scaleProbe)
        {
            if (frame == 0) { body.Recall(); scale.Request(1.5f, 0); }
            if (frame == 2) Start(Intent.Latch, new(1190, 250));
            if (frame == 450) Start(Intent.Push, new(1120, 600), -1);
            if (frame == 800) Start(Intent.Tug, new(1180, 584));
            if (frame == 1250) { body.Recall(); body.StartHabit(Intent.Nap); }
            if (frame == 1850) body.Wake();
            if (frame == 1940) { body.Recall(); scale.Request(1, 0); }
            if (frame is >= 370 and < 1940) return;
        }
        if (!scaleProbe || frame > 1940) switch (frame)
        {
            case 1: Start(Intent.Latch, new(1190, 250)); break;
            case 370: Start(Intent.Tug, new(1180, 584)); break;
            case 708: Start(Intent.Push, new(1120, 600), -1); break;
            case 1000: body.Recall(); body.StartHabit(Intent.LookDown); break;
            case 1110: body.Recall(); body.StartHabit(Intent.Tilt); break;
            case 1290: body.Recall(); body.StartHabit(Intent.Nap); break;
            case 1850: body.Wake(); break;
            case 1980: Start(Intent.Push, new(600, 600), 1); break;
            case 2290:
            case 2470:
            case 2640:
                body.Recall();
                body.Step(1f / 60);
                intercept = body.Center - new Point(288, frame == 2290 ? 234 : frame == 2470 ? 526 : 91);
                if (!body.ChasePointer(intercept, body.Center.Y - 91)) throw new InvalidOperationException("No intercept");
                break;
            case 2820:
                body.Recall();
                body.Grab(body.Center, 0);
                body.Drag(new(865, 162), .5);
                body.Release(new(865, 162), .75);
                break;
            case 2930:
                if (body.AnchorHandle != 8 || !body.Grounded) throw new InvalidOperationException("Missing seat ledge");
                body.Choose(Travel.Sit);
                break;
        }
        if (frame >= 2290)
        {
            if (body.Reaching && body.TryCatchPointer(intercept, animation.Fingertips.Left, animation.Fingertips.Right, .5f))
            {
                if (body.Play != (frame < 2640 ? PlayPhase.Hang : PlayPhase.Pull))
                    throw new InvalidOperationException("Unexpected pounce handoff");
                linked++;
                GD.Print($"M4 fingertip handoff {frame} {body.Play}");
            }
            if (body.CursorHeld) body.TrackPlay(intercept);
            return;
        }
        if (body.Play == PlayPhase.Pull)
        {
            float distance = MathF.Min(36, 210 * body.PlayTime);
            body.TrackPlay(new(1180 + distance, 584 + .19f * distance));
        }
        if (body.Play == PlayPhase.Hang)
        {
            float t = body.PlayTime;
            var p = new Point(1190 + 110 * MathF.Sin(t * 4), 250 + 40 * MathF.Sin(t * 3));
            if (scaleProbe) p = new(MathF.Round(p.X), MathF.Round(p.Y));
            body.TrackPlay(p);
        }
        if (frame > 1980 && body.Play == PlayPhase.Push)
            body.TrackPlay(new(600 + 116 * World.WindowPush.Stroke(body.PlayTime), 600), true);
    }
    void MeasureM4()
    {
        if (body.Engaged)
        {
            float Error(Vector3 palm, int sign)
            {
                var target = body.ContactPoint;
                if (body.Play == PlayPhase.Push) target.Y += sign * body.HalfHeight * .09f;
                return Point.Distance(desktopCenter + new Point(palm.X, -palm.Y), target);
            }
            float e = MathF.Max(Error(animation.Palms.Left, 1), Error(animation.Palms.Right, -1));
            if (body.Play == PlayPhase.Hang) maxHang = MathF.Max(maxHang, e);
            if (body.Play == PlayPhase.Pull) maxTug = MathF.Max(maxTug, e);
            if (body.Play == PlayPhase.Push) maxPush = MathF.Max(maxPush, e);
            if (e > maxError + .4f) GD.Print($"M4 error at {frame} {body.Play} = {e:F2}");
            maxError = MathF.Max(maxError, e);
            heldFrames++;
        }
    }
    void CheckM4()
    {
        if (GetWindow().Size != expectedSize || hull.Polygon.Any(p => !p.IsFinite()))
            throw new InvalidOperationException("Invalid M4 viewport");
        SetMeta("test_frame", frame);
        SetMeta("test_floor", body.Lip - desktopCenter.Y);
        SetMeta("test_curl", body.Curl);
        SetMeta("test_push_sign", body.Facing);
        SetMeta("test_phase", body.Play.ToString());
        SetMeta("test_residual", body.Play == PlayPhase.Hang
            ? new Vector2(body.Center.X - desktopCenter.X, desktopCenter.Y - body.Center.Y) : Vector2.Zero);
        SetMeta("test_contact", new Vector2(body.ContactPoint.X - desktopCenter.X, body.ContactPoint.Y - desktopCenter.Y));
        SetMeta("test_engaged", body.Engaged);
        SetMeta("test_push", body.Play == PlayPhase.Push);
        sawAngle |= body.Play == PlayPhase.Hang && MathF.Abs(body.Angle) > .18f;
        sawPant |= body.Play == PlayPhase.Pant;
        sawSleep |= body.DeepSleep && body.Curl == 1;
        sawRecoil |= body.Play == PlayPhase.Recoil;
        sawStretch |= body.Stretch > .85f;
        if (++frame != 3020) return;
        GD.Print($"M4 held={heldFrames} max error hang={maxHang:F3}, tug={maxTug:F3}, push={maxPush:F3} swing={sawAngle} pant={sawPant} sleep={sawSleep} recoil={sawRecoil} stretch={sawStretch} landed={body.Grounded}");
        GetTree().Quit(linked == 3 && sawAngle && sawPant && sawSleep && sawRecoil && sawStretch && body.Grounded && heldFrames >= 520 && maxError < 2 ? 0 : 1);
    }
}

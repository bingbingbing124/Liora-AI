using System;
using System.Linq;
using DesktopPet.Behavior;
using DesktopPet.Core;
using Godot;
using Point = System.Numerics.Vector2;

namespace DesktopPet;

// Synthetic desktop and monotonic clock. Never move the system pointer.
public partial class Main
{
    bool gazeProbe;
    int nearFrames, teaFrames, readFrames, hideFrames, resumedFrames;
    float lipError;
    void DriveGaze(double now, ref Point cursor, ref Vector2 fromHead)
    {
        void Start(string id)
        {
            if (!director.Start(id, ActionSource.Gallery, now, body))
                throw new InvalidOperationException($"{id}: {director.Last}");
        }
        input = default;
        switch (frame)
        {
            case 0:
                welcomeStart = double.NegativeInfinity;
                attention = new(new Random(3));
                body.RestorePosition(new("", dpi, 865f / 1920, 340f / 1040));
                break;
            case 890:
                if (!director.Start("happy_tail", ActionSource.Model, now, body, () => { animation.HappyTail(); return true; }))
                    throw new InvalidOperationException("Tail unavailable");
                break;
            case 1050: Start("wing_flick"); break;
            case 1210: body.Choose(Travel.Sit); break;
            case 1260: Start("seat_swing"); break;
            case 1810:
            case 1870:
                tray!.FindChildren("*", "PopupMenu", true, false).OfType<PopupMenu>()
                    .Single(m => m.GetItemIndex(30) >= 0 && m.GetItemIndex(2) >= 0)
                    .EmitSignal(PopupMenu.SignalName.IdPressed, 2);
                break;
            case 1920: SetHidden(true); SetHidden(false); break;
            case 1960: input = input with { Escape = true }; break;
            case 2010: body.Grab(body.Center, now); break;
            case 2040: body.CancelGrab(); body.Recall(); break;
            case 2100: body.StartHabit(Intent.Nap); break;
            case 2670: body.EndHabit(); body.Recall(); break;
            case 2760: Start("drink_milk_tea"); break;
            case 3120: body.Choose(Travel.Sit); break;
            case 3180: Start("read_book"); break;
            case 3600: Start("seat_ease"); break;
            case 3840: RequestDesk(DeskTheme.Office, now, deskRandom, true); break;
        }
        float t = frame / 60f;
        fromHead = frame switch
        {
            < 390 => new(960, -210),
            < 780 => new Vector2(930 * MathF.Cos((t - 6.5f) * 1.45f), -460 * MathF.Sin((t - 6.5f) * 1.45f)),
            < 960 => new Vector2(110 * MathF.Cos(t * 2), 48 + 118 * MathF.Sin(t * 2)),
            < 1080 => new Vector2(116 * MathF.Sin(t * 8), 20),
            < 1100 => new(116, 20),
            < 1210 => new(145 + 12 * MathF.Sin(t * 9), 36),
            < 1560 => new(110 * MathF.Sin(t * 3), 80 + 122 * MathF.Cos(t * 3)),
            < 1620 => new(880, 30),
            >= 1680 and < 1800 => new(0, -36),
            >= 3840 when director.Desk is { Beat: DeskBeat.Phone, Time: < 4.3f } => new(880, 50),
            _ => new(87 * MathF.Sin(t * 4), -45)
        };
        cursor = new Point(865 + fromHead.X, 180 + fromHead.Y);
        SetMeta("gaze_target", camera.UnprojectPosition(animation.Head) + fromHead * dpi);
    }

    void CheckGaze()
    {
        var kind = animation.Expression!.Value.Attention;
        var d = director.Desk;
        var a = animation.HeadAim;
        float x = animation.FaceValue("GazeXL"), y = animation.FaceValue("GazeYL");
        string action = d?.Beat.ToString() ?? director.Current?.Id ?? animation.State.ToString();
        if (d?.Caught == true) { action = "HidePhone"; hideFrames++; }
        if (frame is >= 780 and < 1560 && kind == AttentionKind.Passing) nearFrames++;
        if (hideFrames > 0 && d?.Beat == DeskBeat.Type && kind == AttentionKind.Passing) resumedFrames++;
        if (director.Sample is { Clip.Id: "drink_milk_tea" } && animation.Props.Visible && animation.Props.Errors.Z >= 0)
        {
            teaFrames++;
            lipError = Math.Max(lipError, animation.Props.Errors.Z);
        }
        if (director.Sample is { Clip.Id: "read_book" } && y < -.25f) readFrames++;
        bool valid = frame switch
        {
            420 => kind == AttentionKind.Curious && a.X > .4f && x > .2f,
            456 => kind == AttentionKind.Curious && a.Y < -.5f && y > .25f,
            525 => kind == AttentionKind.Curious && a.X < -.5f && x < -.2f,
            585 => kind == AttentionKind.Curious && a.Y > .5f && y < -.25f,
            1626 => kind == AttentionKind.Passing && a.X > .4f && x > .35f,
            1740 => kind == AttentionKind.Hover,
            >= 1810 and <= 1870 or 1920 or 1960 or >= 2010 and < 2040 => kind == AttentionKind.None,
            2640 => body.DeepSleep && kind == AttentionKind.None,
            3660 => kind == AttentionKind.Passing && a.Length() < .05f && Math.Abs(x) > .3f,
            _ when director.Sample?.Clip.Prop != null || d?.Beat == DeskBeat.Nap => kind == AttentionKind.None,
            _ => true
        };
        if (!valid) throw new InvalidOperationException($"Unexpected gaze at {frame}: {action} {kind} {a} {x} {y}");
        if (frame % 3 == 0 || frame is 781 or 782 or 1810 or 1870 or 1960)
            GD.Print(FormattableString.Invariant($"GAZE {frame} {action} {kind} {a.X:F4} {a.Y:F4} {x:F4} {y:F4} {animation.FaceValue("BlinkL"):F3}"));
        SetMeta("gaze_frame", frame);
        SetMeta("gaze_action", action);
        if (frame++ <= 3840 || d != null) return;
        GD.Print($"GAZE summary near={nearFrames}/780 tea={teaFrames} gap={lipError:F3} read={readFrames} hide={hideFrames} resumed={resumedFrames}");
        if (nearFrames != 780 || teaFrames == 0 || lipError > 3 || readFrames < 160 || hideFrames == 0 || resumedFrames < 60 ||
            director.Last?.Result != ActionResult.Completed) throw new InvalidOperationException("Gaze regression");
        ready = false;
        SetMeta("gallery_done", true);
    }
}

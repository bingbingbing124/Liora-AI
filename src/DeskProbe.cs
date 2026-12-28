using System;
using System.Diagnostics;
using DesktopPet.Core;
using Godot;

namespace DesktopPet;

// Editor-only synthetic desktop. No real pointer samples or state loading.
public partial class Main
{
    string? deskTest;
    int deskTake, deskSerial;
    readonly Random deskRandom = new(306);
    long lastTick, slowest;
    float handMax, footMax, holdMax, lipMax;
    int peakItems;
    void DriveDesk(double now, ref Vector2 fromHead)
    {
        if (frame == 0)
        {
            body.RestorePosition(new("", dpi, 865f / 1920, 340f / 1040));
            GD.Print($"DESK {deskTest} start");
        }
        if (deskTest == "cycles") CycleDesk(now);
        else if (deskTest == "baseline")
        {
            if (frame == 1800) body.Choose(Travel.Sit);
        }
        else if (frame == 60 || deskTest == "gallery" && director.Desk == null && deskTake is 1 or 2)
        {
            RequestDesk((DeskTheme)deskTake++, now, deskRandom, deskTest == "gallery");
            deskSerial = 0;
            if (director.Desk == null) throw new InvalidOperationException(tray?.Tooltip);
        }
        if (deskTest == "soak" && frame == 36060)
        {
            if (director.Desk == null) throw new InvalidOperationException("Desk ended early");
            director.Desk.Close();
        }
        fromHead = director.Desk is { Beat: DeskBeat.Phone, Time: > 4.3f } ? Vector2.Zero : new Vector2(800, 800);
        animation.Expression = new Behavior.Expression(default);
    }

    void CycleDesk(double now)
    {
        if (frame < 4800)
        {
            int n = frame % 240;
            int cycle = frame / 240;
            if (n == 0)
            {
                RebuildDesktop(M3Desktop());
                body.Recall();
                scale.Request(new[] { .5f, 1, 1.5f, 2 }[cycle / 5], 0);
            }
            if (n == 25)
            {
                if (cycle < 10) body.RestorePosition(new("", dpi, 865f / 1920, 340f / 1040));
                else body.RestorePosition(new("", dpi, .5f, 1));
            }
            if (n == 60) RequestDesk(DeskTheme.Office, now, deskRandom);
            if (n == 184 && cycle < 10)
            {
                var fixture = M3Desktop();
                fixture.Windows[1] = fixture.Windows[1] with { Bounds = new World.DesktopRect(605, 346, 1125, 816).Scale(dpi) };
                RebuildDesktop(fixture);
            }
            if (n == 204)
            {
                if (director.Desk == null || animation.Furniture?.Root.Visible != true) throw new InvalidOperationException("No furniture");
                if (animation.DeskFootError > 3 || cycle < 10 && (body.AnchorHandle != 8 || Math.Abs(body.Lip - 346) > .1f))
                    throw new InvalidOperationException("Support mismatch");
                GD.Print($"SUPPORT {cycle} {scale.Applied:F2}x anchor={body.AnchorHandle} foot={animation.DeskFootError:F3} border={hull.BorderClearance:F2}");
                switch (cycle % 5)
                {
                    case 0: body.Grab(body.Center, now); break;
                    case 1: Preview(null); break;
                    case 2: SetHidden(true); SetHidden(false); break;
                    case 3: Recall(); break;
                    case 4 when cycle < 10:
                        var fixture = M3Desktop();
                        if (cycle == 4)
                            fixture.Windows[1] = fixture.Windows[1] with { Bounds = new World.DesktopRect(810, 346, 920, 816).Scale(dpi) };
                        else fixture = fixture with { Windows = [fixture.Windows[0]] };
                        RebuildDesktop(fixture);
                        break;
                    default: director.Interrupt("Esc"); break;
                }
            }
            if (n == 206)
            {
                if (director.Current != null || animation.Furniture?.Root.Visible == true || animation.Props.Visible)
                    throw new InvalidOperationException("Stale desk");
                if (body.Dragging) body.CancelGrab();
                GD.Print($"CLEAN {frame}");
            }
        }
    }

    void CheckDesk()
    {
        var d = director.Desk;
        if (GetWindow().Size != expectedSize) throw new InvalidOperationException("Host resized");
        long stamp = Stopwatch.GetTimestamp();
        if (lastTick > 0) slowest = Math.Max(slowest, stamp - lastTick);
        lastTick = stamp;
        if (frame % 600 == 0 || d != null && deskSerial != d.Serial || d == null && deskSerial != 0)
        {
            using var process = Process.GetCurrentProcess();
            GD.Print(FormattableString.Invariant($"DESK {frame} {d?.Beat.ToString() ?? body.Mode.ToString()} wall={stamp / (double)Stopwatch.Frequency:F3} slow={1000d * slowest / Stopwatch.Frequency:F2} private={process.PrivateMemorySize64 / 1048576d:F2} managed={GC.GetTotalMemory(false) / 1048576d:F2} items={peakItems} hands={handMax:F3} feet={footMax:F3} hold={holdMax:F3} lip={lipMax:F3}"));
            slowest = peakItems = 0;
            handMax = footMax = holdMax = lipMax = 0;
            deskSerial = d?.Serial ?? 0;
        }
        if (d != null)
        {
            var furniture = animation.Furniture!;
            peakItems = Math.Max(peakItems, furniture.Count + (animation.Props.Visible ? 1 : 0) +
                (d.Theme == DeskTheme.Office && d.Beat != DeskBeat.Tea && d.Work > 0 ? 1 : 0));
            if (d.Work >= 1)
            {
                if (deskTest == "gallery" && frame % 30 == 0)
                    GD.Print($"CONTACT {frame} {d.Beat} head={animation.Head} hold={animation.Props.Errors} clearance={hull.BorderClearance:F1}");
                if (d.Beat is not (DeskBeat.Phone or DeskBeat.Tea))
                    handMax = Math.Max(handMax, animation.DeskHandError);
                footMax = Math.Max(footMax, animation.DeskFootError);
                if (director.Sample is { Clip.Prop: not null } && d.Phase is > .15f and < .85f && !d.Caught)
                {
                    var e = animation.Props.Errors;
                    holdMax = Math.Max(holdMax, Math.Max(e.X, e.Y));
                    lipMax = Math.Max(lipMax, e.Z);
                }
            }
        }
        if (deskTest == "gallery")
        {
            SetMeta("desk_frame", frame);
            SetMeta("desk_name", d == null ? "Idle" : d.Theme + "-" + d.Beat + (d.Caught ? "-Hide" : ""));
        }
        if (deskTest is "soak" or "gallery" && frame > 60 && d == null && director.Last?.Result != ActionResult.Completed)
            throw new InvalidOperationException($"Desk aborted: {director.Last}");
        bool done = deskTest switch
        {
            "soak" => frame >= 37800, "baseline" => frame >= 3600, "cycles" => frame >= 5400,
            _ => deskTake == 3 && d == null && frame > 60
        };
        frame++;
        if (!done) return;
        if (director.Current != null || animation.Furniture?.Root.Visible == true || animation.Props.Visible)
            throw new InvalidOperationException("Desk did not finish");
        GD.Print($"DESK PASS frames={frame}");
        ready = false;
        if (deskTest == "gallery") SetMeta("gallery_done", true);
        else GetTree().Quit();
    }
}

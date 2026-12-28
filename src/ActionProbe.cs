using System;
using DesktopPet.Core;
using DesktopPet.Character;
using Godot;
using Point = System.Numerics.Vector2;
using Performance = DesktopPet.Core.Performance;

namespace DesktopPet;

// Opt-in, synthetic M3 desktop. Also runs from a standalone EXE without scripts.
public partial class Main
{
    bool actionProbe;
    long waveRun;
    int wraps;
    float previousPosition;
    void DriveActions()
    {
        SetMeta("action_frame", frame);
        void Play(Performance item)
        {
            if (!director.Start(item.Id, ActionSource.Gallery, Time.GetTicksUsec() / 1e6, body))
                throw new InvalidOperationException($"Cannot play {item.Id}: {director.Last?.Reason}");
        }
        switch (frame)
        {
            case 0:
                if (!OS.HasFeature("editor") && Godot.FileAccess.FileExists("res://tests/gesture_fixture/Courtesy.bvh"))
                    throw new InvalidOperationException("Source motion in package");
                body.Recall();
                foreach (var item in ActionCatalog.Clips)
                    GD.Print($"ACTION CLIP {item.Id} v{item.Version} length={animation.ClipLength(item):F3}");
                break;
            case 5: Play(ActionCatalog.Wave); waveRun = director.Owner; break;
            case 175: Play(ActionCatalog.Wave); break;
            case 211:
                startLift = body.Center - new Point(0, 60);
                body.Grab(startLift, frame / 60d);
                break;
            case 240: body.Release(startLift - new Point(0, 130), frame / 60d); break;
            case 340: Play(ActionCatalog.Breathe); break;
            case 1070: Play(ActionCatalog.Bow); break;
            case 1180: React(Gesture.Poke); break;
            case 1350: body.Choose(Travel.LightJog); break;
            case 1440: body.Choose(Travel.Sit); break;
        }
        if (frame is >= 212 and < 240)
            body.Drag(startLift - new Point(0, Math.Min(130, (frame - 211) * 9)), frame / 60d);
    }

    void CheckActions()
    {
        bool Finished(string id) => director.Current == null && director.Sample == null &&
            director.Last is { Result: ActionResult.Completed } result && result.Id == id;
        if (director.Sample is { Clip.Id: "breathe" } breathing)
        {
            if (breathing.Position < previousPosition) wraps++;
            previousPosition = breathing.Position;
        }
        bool valid = frame switch
        {
            90 => director.Sample is { Clip.Id: "wave", Weight: 1 },
            170 => Finished("wave"),
            175 => director.Owner > waveRun && director.Sample is { Position: < .02f },
            211 => director.Last?.Result == ActionResult.Interrupted && director.Sample == null &&
                animation.Physics == OverrideState.Pendulum,
            339 => body.Grounded && director.Sample == null,
            1065 => wraps == 2 && Finished("breathe"),
            1115 => director.Sample is { Clip.Id: "bow", Weight: 1 },
            1175 => Finished("bow"),
            1200 => director.Current is { Source: ActionSource.Touch, Id: "wave" },
            1345 => Finished("wave"),
            1410 => animation.State == BaseState.LightJog,
            1495 => animation.State == BaseState.SitRest,
            _ => true
        };
        if (!valid) throw new InvalidOperationException($"Action frame {frame}: {director.Last} wraps={wraps}");
        if (++frame == 1500)
        {
            GD.Print($"ACTIONS passed wave replay grab breathe=3 bow poke jog sit packed={!OS.HasFeature("editor")}");
            GetTree().Quit();
        }
    }
}

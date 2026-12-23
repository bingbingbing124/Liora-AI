using System;
using DesktopPet.Behavior;
using DesktopPet.Character;
using DesktopPet.Core;
using Godot;
using Point = System.Numerics.Vector2;

namespace DesktopPet;

// Fixed clock and synthetic pointer. No live profile or platform writes.
public partial class Main
{
    bool emotionProbe;
    float peakBlink, peakJaw;
    void DriveEmotion()
    {
        SetMeta("emotion_frame", frame);
        double now = frame / 60d;
        var day = new DateTimeOffset(2026, 12, 23, 13, 0, 0, TimeSpan.FromHours(8));
        emotion.Advance(1d / 60, day, body.Mode == Travel.Sit, true);
        switch (frame)
        {
            case 0: body.Recall(); break;
            case 20: React(Gesture.Petting); break;
            case 185:
            case 330:
                startLift = body.Center - new Point(0, 50);
                body.Grab(startLift, now);
                break;
            case 220:
            case 370:
                body.Release(startLift - new Point(0, 100), now);
                break;
            case 345: React(Gesture.Shake); break;
            case 550: body.Choose(Travel.Sit); break;
            case 635: emotion.Advance(180, day, true, true); break;
            case 720:
                body.Recall();
                React(Gesture.Poke);
                break;
            case 905:
                emotion.Restore(new(-.6f, .7f, .76f, -.64f));
                if (!director.Start(ActionCatalog.Bow.Id, ActionSource.Gallery, now, body))
                    throw new InvalidOperationException("Bow unavailable");
                break;
            case 1030: body.Recall(); body.StartHabit(Intent.Nap); break;
            case 1590: body.Grab(body.Center, now); break;
            case 1645: body.Recall(); emotion.Reset(); break;
        }
        if (frame is > 185 and < 220 or > 330 and < 370)
            body.Drag(startLift - new Point(0, 100), now);
        var offset = new Point(0, -34);
        var signal = attention.Sample(now, offset, offset, 135, null, emotion.Current, frame is >= 460 and < 550);
        if (frame >= 1645)
        {
            var reunion = frame < 1825 ? Reunion.Overnight : Reunion.LongAway;
            signal = Attention.Welcome(reunion, (frame - (frame < 1825 ? 1645 : 1825)) / 60d, default, 0);
        }
        animation.Expression = signal with { Speaking = frame is >= 150 and < 175 };
    }

    void CheckEmotion()
    {
        float smile = animation.FaceValue("smile"), shy = animation.FaceValue("shy");
        peakBlink = Math.Max(peakBlink, animation.FaceValue("BlinkL"));
        if (frame >= 1590) peakJaw = Math.Max(peakJaw, animation.FaceValue("jaw"));
        bool valid = frame switch
        {
            145 => smile > animation.NativeSmile + .05f && emotion.Current.Mood > .3f && peakBlink > .8f,
            170 => Math.Abs(smile - animation.NativeSmile) < .001f,
            208 or 355 => animation.ExpressionWeight == 0 && animation.Physics == OverrideState.Pendulum,
            315 => emotion.Current.Guard == 0 && emotion.Current.Mood > 0,
            515 => shy > .3f && smile < animation.NativeSmile * .4f && emotion.Current.Reserved &&
                animation.Expression?.Attention == AttentionKind.Hover,
            705 => !emotion.Current.Reserved && shy < .06f,
            770 or 942 => animation.ExpressionWeight == 0 && director.Sample != null,
            1570 => body.DeepSleep && animation.ExpressionWeight == 0,
            1630 => peakJaw > .3f && animation.ExpressionWeight == 0,
            1720 => animation.Expression?.Sleepy > .7f,
            1915 => smile > .75f,
            _ => true
        };
        if (frame is 10 or 145 or 170 or 208 or 315 or 355 or 515 or 600 or 705 or 770 or 942 or 1570 or 1630 or 1720 or 1915 || !valid)
            GD.Print($"EMOTION frame={frame} state={animation.State} {emotion.Current} smile={smile:F2} shy={shy:F2} " +
                $"blinkMax={peakBlink:F2} jawMax={peakJaw:F2} overlay={animation.ExpressionWeight:F2} look={animation.Expression?.Attention}");
        if (!valid) throw new InvalidOperationException($"Emotion frame {frame}");
        if (++frame == 1930)
        {
            GD.Print("EMOTION passed pat speech grab shake rest poke bow sleep wake overnight long-away");
            GetTree().Quit();
        }
    }
}

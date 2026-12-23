using DesktopPet.Core;
using DesktopPet.Core.Events;
using DesktopPet.Platform;
using Godot;
using Performance = DesktopPet.Core.Performance;
using Point = System.Numerics.Vector2;

namespace DesktopPet;

public partial class Main
{
    readonly InteractionObserver interactions = new();
    ActionDirector director = null!;
    bool recallPending, traceActions;
    bool retryProbe;
    Travel resumeAfterPoke;

    void ObserveExecution(CompanionEvent message)
    {
        if (message is Touched || message is ActionEnded ended && ended.Run == director.Owner)
        {
            var before = emotion.Current;
            emotion.Observe(message, body.PushAccepted);
            if (before != emotion.Current) ai?.NoteFeeling(before, emotion.Current);
        }
        if (runtimeProbe && message is ActionEnded { Source: ActionSource.Model } model)
            SetMeta("model_result", model.Id + "/" + model.Result);
        if (traceActions && message is ActionStarted or ActionEnded or InteractionFinished)
            GD.Print($"ACTION {Time.GetTicksMsec()} {message}");
        if (message is not ActionEnded end || end.Run != director.Owner) return;
        animation.PerformancePose = null;
        if (end is { Id: "push_window", Source: ActionSource.Autonomous, Result: ActionResult.Completed } && body.PushAccepted)
            animation.HappyTail();
        if (end.Source == ActionSource.Touch && end.Result == ActionResult.Completed &&
            resumeAfterPoke != Travel.Stand && body.CanResize && body.Mode == Travel.Stand)
            body.Choose(resumeAfterPoke);
        if (end.Result != ActionResult.Completed)
        {
            if (end.Id is "fly_to_window" or "fly_to_active_window" or "visit_window" or "climb_window" or
                "return_taskbar" or "peek_window" or "pounce_cursor" or "lower_right" or "lower_left" or "come_near") body.CancelJourney();
            if (end.Id is "swing_cursor" or "tug_cursor" or "push_window")
            {
                // A blocked push still needs the original panting recovery.
                if (body.Play == PlayPhase.Pant && end.Result == ActionResult.Failed) push = null;
                else CancelPlay();
            }
            if (end.Id == "happy_tail") animation.StopHappyTail();
            if (end.Id is "sleep" or "tilt_head" or "edge_look_down") body.EndHabit();
        }
        if (tray != null && end.Source == ActionSource.Tray && ActionCatalog.Find(end.Id) is { } pose)
            tray.Tooltip = $"Liora · {pose.Label} · {end.Reason}";
    }

    void Preview(Performance? item)
    {
        if (item == null)
        {
            if (director.Sample != null) director.Interrupt("停止预览");
            return;
        }
        if (hidden || touch.Pressed || body.Dragging || !body.CanResize || body.Habit != Habit.None)
        {
            director.Reject(item.Id, ActionSource.Tray, ActionResult.Denied, "请先站稳并松手");
            tray!.Tooltip = "Liora · 请先站稳并松手";
            return;
        }
        if (animation.ClipLength(item) <= 0)
        {
            director.Reject(item.Id, ActionSource.Tray, ActionResult.Failed, "片段不可用");
            tray!.Tooltip = $"Liora · {item.Label} 缺少可用片段";
            return;
        }
        ManualChoice();
        body.Choose(Travel.Stand);
        if (director.Start(item.Id, ActionSource.Tray, Time.GetTicksUsec() / 1e6, body))
            tray!.Tooltip = $"Liora · 正在预览{item.Label}";
    }

    void ChooseTravel(Travel mode)
    {
        if (body.Dragging || touch.Pressed) return;
        ManualChoice();
        string id = mode switch
        {
            Travel.Walk => "walk", Travel.LightJog => "light_jog", Travel.FastRun => "fast_run",
            Travel.Sit => "sit", _ => "stand"
        };
        director.Start(id, ActionSource.Tray, Time.GetTicksUsec() / 1e6, body, () => { body.Choose(mode); return true; });
    }

    string TrayId(DesktopAction action) => action switch
    {
        DesktopAction.Window => "visit_window", DesktopAction.Taskbar => "return_taskbar",
        DesktopAction.Chase => "pounce_cursor", DesktopAction.Peek => body.PeekHandle == 0 ? "peek_window" : "exit_peek",
        DesktopAction.Latch => "swing_cursor", DesktopAction.Tug => "tug_cursor", DesktopAction.Push => "push_window",
        DesktopAction.Nap => "sleep", DesktopAction.Tilt => "tilt_head", _ => "edge_look_down"
    };
    bool StartTrayAction(DesktopAction action, Point cursor, double now) =>
        director.Start(TrayId(action), ActionSource.Tray, now, body, () => DispatchTray(action, cursor));
}

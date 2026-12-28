using System;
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
        if (dailyProbe && message is ActionStarted or ActionEnded)
        {
            if (message is ActionStarted { Source: ActionSource.Autonomous } a && ActionCatalog.Find(a.Id)?.Daily != null)
                SetMeta("idle_clip", a.Id);
            if (message is ActionEnded e) SetMeta("idle_result", $"{e.Id}/{e.Result}");
        }
        if (runtimeProbe && message is ActionEnded { Source: ActionSource.Model } model)
            SetMeta("model_result", model.Id + "/" + model.Result);
        if (traceActions && message is ActionStarted or ActionEnded or InteractionFinished)
            GD.Print($"ACTION {Time.GetTicksMsec()} {message}");
        if (message is ActionStarted start)
        {
            if (director.Desk != null) tray?.ShowDesk(true);
            if (ActionCatalog.Find(start.Id) is { Daily: not null } clip)
                dailyActivity.Started(clip, Time.GetTicksUsec() / 1e6);
        }
        if (message is not ActionEnded end || end.Run != director.Owner) return;
        animation.PerformancePose = null;
        if (ActionCatalog.Lookup(end.Id)?.End == Completion.Desk)
        {
            animation.SetDesk(null);
            hull.Desk = null;
            camera.Rotation = Vector3.Zero;
            camera.Position = Vector3.Back * 800;
            hullDelta = 1.0 / 30;
            tray?.ShowDesk(false);
            if (tray != null) tray.Tooltip = "Liora · " + end.Reason;
            if (body.Mode == Travel.Sit && body.Grounded && !body.Dragging && body.Habit == Habit.None)
                body.Choose(Travel.Stand);
        }
        if (end is { Id: "push_window", Source: ActionSource.Autonomous, Result: ActionResult.Completed } && body.PushAccepted)
            animation.HappyTail();
        if (end.Source == ActionSource.Touch && end.Result == ActionResult.Completed &&
            resumeAfterPoke != Travel.Stand && body.CanResize && body.Mode == Travel.Stand)
            body.Choose(resumeAfterPoke);
        if (end.Result != ActionResult.Completed)
        {
            var completion = ActionCatalog.Lookup(end.Id)?.End;
            if (completion is Completion.Window or Completion.Taskbar or Completion.SafePlace or Completion.Peek or Completion.Pounce)
                body.CancelJourney();
            if (completion == Completion.Play)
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

    void DeskRequest(DeskTheme? theme) => RequestDesk(theme, Time.GetTicksUsec() / 1e6, Random.Shared);

    void RequestDesk(DeskTheme? theme, double now, Random random, bool showcase = false)
    {
        if (theme == null)
        {
            if (director.Current?.Source == ActionSource.Model) ai?.Actions.CloseDesk();
            else director.Desk?.Close();
            return;
        }
        if (tray == null || hidden || touch.Pressed) return;
        string? reason = body.DeskSpace();
        if (reason != null || !body.CanResize || !animation.CanUseDesk || scale.Due(now))
        {
            tray.Tooltip = "Liora · " + (reason ?? (!animation.CanUseDesk ? "缺少手部或坐姿映射" : "请先停稳并松手"));
            return;
        }
        ManualChoice();
        bool started = director.StartDesk(theme.Value, now, body, random, showcase);
        tray.ShowDesk(started);
        tray.Tooltip = "Liora · " + (started ? ActionCatalog.Lookup(director.Current!.Id)!.Label : director.Last?.Reason);
    }

    void Preview(Performance? item)
    {
        if (item == null)
        {
            if (director.Sample != null || director.Desk != null) director.Interrupt("停止预览");
            return;
        }
        if (hidden || touch.Pressed || !animation.ReadyFor(item) || !item.Fits(body, prepareStand: true))
        {
            string reason = item.Pose == StartPose.Seated || item.Pose == StartPose.StandOrSit && body.Mode == Travel.Sit ? "请先坐稳并松手" : "请先站稳并松手";
            director.Reject(item.Id, ActionSource.Tray, ActionResult.Denied, reason);
            tray!.Tooltip = $"Liora · {reason}";
            return;
        }
        if (!director.Available(item))
        {
            director.Reject(item.Id, ActionSource.Tray, ActionResult.Failed, "片段不可用");
            tray!.Tooltip = $"Liora · {item.Label} 缺少可用片段";
            return;
        }
        bool seatedAtDesk = director.Desk != null && body.Mode == Travel.Sit;
        ManualChoice();
        if (seatedAtDesk && item.Pose is StartPose.Seated or StartPose.StandOrSit) body.Choose(Travel.Sit);
        if (item.Pose == StartPose.Stand || item.Pose == StartPose.StandOrSit && body.Mode != Travel.Sit) body.Choose(Travel.Stand);
        if (director.Start(item.Id, ActionSource.Tray, Time.GetTicksUsec() / 1e6, body))
            tray!.Tooltip = $"Liora · 正在预览{item.Label}";
    }

    void ChooseTravel(Travel mode)
    {
        if (body.Dragging || touch.Pressed) return;
        ManualChoice();
        string id = ActionCatalog.TravelItem(mode).Id;
        director.Start(id, ActionSource.Tray, Time.GetTicksUsec() / 1e6, body, () => { body.Choose(mode); return true; });
    }

    string TrayId(DesktopAction action) => ActionCatalog.TrayItem(action, body.PeekHandle != 0).Id;
    bool StartTrayAction(DesktopAction action, Point cursor, double now) =>
        director.Start(TrayId(action), ActionSource.Tray, now, body, () => DispatchTray(action, cursor));
}

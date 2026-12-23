using System;
using System.Collections.Generic;
using DesktopPet.Behavior;
using DesktopPet.Core.Events;

namespace DesktopPet.Core;

public enum ActionSource { Tray, Touch, Autonomous, Model, Gallery }
public enum ActionResult { Completed, Denied, Interrupted, TargetLost, TimedOut, Failed }
public enum PoseRegion { UpperBody, Torso, Neck }
public sealed record Performance(string Id, string Label, string Clip, PoseRegion Region, int Cycles, bool ModelAllowed, int Version = 1);

public static class ActionCatalog
{
    public static readonly Performance Wave = new("wave", "挥手", "Wave", PoseRegion.UpperBody, 1, true);
    public static readonly Performance Breathe = new("breathe", "深呼吸 · 三轮", "Breathe", PoseRegion.Torso, 3, true);
    public static readonly Performance Bow = new("bow", "点头致意", "Bow", PoseRegion.Neck, 1, true);
    public static readonly IReadOnlyList<Performance> All = Array.AsReadOnly(new[] { Wave, Breathe, Bow });
    public static Performance? Find(string id)
    {
        foreach (var item in All) if (item.Id == id) return item;
        return null;
    }
    public static Performance? Reaction(Gesture gesture) => gesture == Gesture.Poke ? Wave : null;
    public static string Name(Intent intent) => intent switch
    {
        Intent.Stand => "stand", Intent.Stroll => "walk", Intent.Jog => "light_jog", Intent.Sprint => "fast_run",
        Intent.Rest => "sit", Intent.Taskbar => "return_taskbar", Intent.Nap => "sleep", Intent.Peek => "peek_window",
        Intent.LookDown => "edge_look_down", Intent.Tilt => "tilt_head", Intent.Climb => "climb_window",
        Intent.Explore => "visit_window", Intent.Pounce => "pounce_cursor", Intent.Push => "push_window",
        Intent.Latch => "swing_cursor", Intent.Tug => "tug_cursor", _ => throw new ArgumentOutOfRangeException(nameof(intent))
    };
}

public sealed record ActionStarted(long Run, string Id, ActionSource Source, double Deadline, int Step) : CompanionEvent;
public sealed record ActionEnded(long Run, string Id, ActionSource Source, ActionResult Result, string Reason) : CompanionEvent;
public readonly record struct PoseSample(Performance Clip, long Run, float Position, float Weight);

// A single owner, no pending queue. Only the current run may release its resources.
// The AI queue owns ordering. The motion engine owns support, contacts and landing.
public sealed class ActionDirector
{
    readonly ICompanionEventBus events;
    readonly Func<Performance, float> length;
    long serial;
    double elapsed;
    float period;
    nint target;
    uint pid;
    bool engaged, reached;
    public ActionStarted? Current { get; private set; }
    public ActionEnded? Last { get; private set; }
    public ActionEnded? OwnerResult { get; private set; }
    public long Owner { get; private set; }
    public PoseSample? Sample { get; private set; }
    public LifeStory? Story { get; private set; }

    public bool StartStory(StoryKind kind, double now, PetMotion pet, nint foreground = 0, bool windows = true,
        Func<bool>? push = null, Reunion reunion = Reunion.Hello, float night = 0)
    {
        var story = new LifeStory(pet, kind, reunion, night);
        return Start(story.Id, ActionSource.Autonomous, now, pet, () =>
        {
            if (!story.Begin(now, foreground, windows, push)) return false;
            Story = story;
            return true;
        });
    }
    public ActionDirector(ICompanionEventBus events, Func<Performance, float> length)
    {
        this.events = events;
        this.length = length;
    }

    public bool Available(Performance clip) => ValidLength(clip, length(clip));
    static bool ValidLength(Performance clip, float seconds) =>
        float.IsFinite(seconds) && seconds > 0 && clip.Cycles > 0 && seconds * clip.Cycles <= 20;

    public bool Reject(string id, ActionSource source, ActionResult result, string reason)
    {
        var rejected = new ActionEnded(++serial, id, source, result, reason);
        Last = rejected;
        events.Publish(rejected);
        return false;
    }

    public bool Start(string id, ActionSource source, double now, PetMotion pet, Func<bool>? dispatch = null, int step = 1)
    {
        if (!double.IsFinite(now) || pet.Dragging || Current != null)
            return Reject(id, source, ActionResult.Denied, "角色正忙");
        var clip = ActionCatalog.Find(id);
        if (source == ActionSource.Model && (!Ai.CompanionCommand.Allowed(id) || clip is { ModelAllowed: false }))
            return Reject(id, source, ActionResult.Denied, "模型无此权限");
        if (clip != null)
        {
            if (!pet.CanResize || pet.Habit != Habit.None || pet.Mode != Travel.Stand)
                return Reject(id, source, ActionResult.Denied, "需要空手站稳");
            period = length(clip);
            if (!ValidLength(clip, period))
                return Reject(id, source, ActionResult.Failed, "片段不可用");
        }
        else if (dispatch == null || !dispatch())
            return Reject(id, source, ActionResult.Denied, "动作条件不满足");

        elapsed = 0;
        engaged = reached = false;
        target = id switch
        {
            "peek_window" => pet.PeekHandle,
            "lower_right" or "lower_left" or "come_near" => 0,
            "fly_to_window" or "fly_to_active_window" or "visit_window" or "climb_window" => pet.Destination,
            _ => pet.AnchorHandle
        };
        pid = pet.ProcessOf(target);
        Owner = ++serial;
        OwnerResult = null;
        Current = new(Owner, id, source, now + (clip == null ? 30 : period * clip.Cycles + 2), step);
        Sample = clip == null ? null : new(clip, Owner, 0, 0);
        events.Publish(Current);
        return true;
    }

    public bool Finish(long run, ActionResult result, string reason)
    {
        if (Current is not { } active || run != active.Run) return false;
        Current = null;
        Sample = null;
        Story?.Release(result);
        Story = null;
        OwnerResult = Last = new(run, active.Id, active.Source, result, reason);
        events.Publish(Last);
        return true;
    }

    public void Interrupt(string reason)
    {
        if (Current != null) Finish(Current.Run, ActionResult.Interrupted, reason);
    }

    public void Advance(double now, float dt, PetMotion pet)
    {
        if (Current is not { } active) return;
        void End(ActionResult result, string why) => Finish(active.Run, result, why);
        void Done() => End(ActionResult.Completed, "完成");
        void Lost() => End(ActionResult.TargetLost, "目标或支撑已失效");
        if (pet.Dragging) { Interrupt("用户抓取"); return; }
        if (!double.IsFinite(now) || !float.IsFinite(dt) || dt < 0) { End(ActionResult.Failed, "时钟异常"); return; }
        if (now >= active.Deadline) { End(ActionResult.TimedOut, "执行超时"); return; }
        elapsed += dt;
        if (Story != null)
        {
            if (Story.Advance(now) is { } outcome)
                End(outcome, outcome switch
                {
                    ActionResult.Completed => "完成", ActionResult.TargetLost => "目标或支撑已失效",
                    ActionResult.Failed => "推窗未确认位移", ActionResult.Denied => "平台未受理",
                    _ => "状态已变化"
                });
            return;
        }
        if (target != 0 && !pet.HasWindow(target, pid)) { Lost(); return; }
        if (Sample is { } sample)
        {
            if (!pet.Grounded || pet.AnchorHandle != target) { Lost(); return; }
            if (pet.Mode != Travel.Stand || pet.Habit != Habit.None || pet.Busy || pet.Navigating || pet.Climbing)
            { Interrupt("姿态已切换"); return; }
            double remaining = (double)period * sample.Clip.Cycles - elapsed;
            if (remaining <= 0) { Done(); return; }
            float weight = (float)Math.Clamp(Math.Min(elapsed, remaining) / .19, 0, 1);
            Sample = sample with { Position = (float)(elapsed % period), Weight = weight * weight * (3 - 2 * weight) };
            return;
        }
        switch (active.Id)
        {
            case "lower_right": case "lower_left": case "come_near":
                if (pet.Navigating) break;
                if (!pet.Grounded || pet.Elevated || (pet.Center - pet.SafeGoal).Length() > .08f * pet.HalfHeight) Lost();
                else if (pet.CanResize) Done();
                break;
            case "fly_to_window": case "fly_to_active_window": case "visit_window": case "climb_window": case "return_taskbar":
                if (pet.Climbing || pet.Navigating) break;
                if (!pet.Grounded || (active.Id == "return_taskbar" ? pet.Elevated : pet.AnchorHandle != target)) Lost();
                else if (pet.CanResize) Done();
                break;
            case "peek_window":
                if (pet.PeekHandle == 0 || pet.PeekPhase == PeekStage.Exit) Lost();
                else if (pet.PeekPhase == PeekStage.Watch) Done();
                break;
            case "exit_peek":
                if (pet.PeekHandle == 0 && pet.Grounded) Done();
                break;
            case "sleep":
                if (pet.DeepSleep) Done();
                else if (!pet.Grounded || !pet.Resting) Lost();
                break;
            case "tilt_head": case "edge_look_down": case "wake_up":
                if (!pet.Grounded) Lost();
                else if (pet.Habit == Habit.None) Done();
                break;
            case "push_window": case "swing_cursor": case "tug_cursor":
                engaged |= pet.Engaged;
                if (pet.Play == PlayPhase.Pant) End(ActionResult.Failed, "推窗未确认位移");
                else if (!pet.Busy || pet.Play == PlayPhase.Recoil)
                {
                    if (!engaged) Lost();
                    else if (active.Id == "push_window" && !pet.PushConfirmed) End(ActionResult.Failed, "未发生位移");
                    else Done();
                }
                break;
            case "pounce_cursor":
                reached |= pet.Pounce is PouncePhase.Touch or PouncePhase.Grab;
                if (pet.Pounce == PouncePhase.None) { if (reached) Done(); else Lost(); }
                break;
            case "happy_tail":
                if (elapsed >= 2.2) Done();
                break;
            case "walk": case "light_jog": case "fast_run":
                if (!pet.Grounded) Lost();
                else if (pet.TravelSpeed > 0) Done();
                break;
            case "sit": case "stand":
                if (!pet.Grounded) Lost();
                else if (pet.Mode == (active.Id == "sit" ? Travel.Sit : Travel.Stand) && elapsed >= .24) Done();
                break;
            default: End(ActionResult.Failed, "未知动作"); break;
        }
    }
}

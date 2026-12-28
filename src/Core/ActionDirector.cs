using System;
using DesktopPet.Behavior;
using DesktopPet.Core.Events;

namespace DesktopPet.Core;

public enum ActionSource { Tray, Touch, Autonomous, Model, Gallery }
public enum ActionResult { Completed, Denied, Interrupted, TargetLost, TimedOut, Failed }
public enum PoseRegion { UpperBody, Torso, Neck, Detail }
public sealed record ActionStarted(long Run, string Id, ActionSource Source, double Deadline, int Step) : CompanionEvent;
public sealed record ActionEnded(long Run, string Id, ActionSource Source, ActionResult Result, string Reason) : CompanionEvent;
public readonly record struct PoseSample(Performance Clip, long Run, float Position, float Weight);

// A single owner, no pending queue. Only the current run may release its resources.
// The AI queue owns ordering. The motion engine owns support, contacts and landing.
public sealed class ActionDirector
{
    readonly ICompanionEventBus events;
    readonly Func<Performance, float> length;
    readonly Func<Performance, bool>? ready;
    readonly Func<bool>? deskReady;
    long serial;
    double elapsed;
    float period;
    Travel clipMode;
    nint target;
    uint pid;
    bool engaged, reached;
    Completion completion;
    public ActionStarted? Current { get; private set; }
    public ActionEnded? Last { get; private set; }
    public ActionEnded? OwnerResult { get; private set; }
    public long Owner { get; private set; }
    public PoseSample? Sample { get; private set; }
    public LifeStory? Story { get; private set; }

    public DeskSession? Desk { get; private set; }

    public bool CanAccompany(PetMotion pet) =>
        CanSetDesk(pet, DeskTheme.Office) && Available(ActionCatalog.Find("play_phone")!) &&
        Available(ActionCatalog.Find("loosen")!);

    // A single local session, never a command in the model queue or a renewable tray loop.
    public bool StartCompanionOffice(double now, PetMotion pet, Random random)
    {
        if (!CanAccompany(pet)) return false;
        return Start("companion_office", ActionSource.Autonomous, now, pet, () =>
        {
            Desk = new(DeskTheme.Office, now, random, showcase: false, limited: true);
            pet.Choose(Travel.Stand);
            return true;
        });
    }

    public bool StartDesk(DeskTheme theme, double now, PetMotion pet, Random random, bool showcase = false)
    {
        var id = DeskSession.Id(theme);
        if (pet.DeskSpace() is string reason) return Reject(id, ActionSource.Tray, ActionResult.Denied, reason);
        if (theme == DeskTheme.Office ? !CanAccompany(pet) : !CanSetDesk(pet, theme))
            return Reject(id, ActionSource.Tray, ActionResult.Denied, "尚未停稳或缺少办公道具");
        return Start(id, ActionSource.Tray, now, pet, () =>
        {
            Desk = new(theme, now, random, showcase);
            pet.Choose(Travel.Stand);
            return true;
        });
    }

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
    public ActionDirector(ICompanionEventBus events, Func<Performance, float> length,
        Func<Performance, bool>? ready = null, Func<bool>? deskReady = null)
    {
        this.events = events;
        this.length = length;
        this.ready = ready;
        this.deskReady = deskReady;
    }

    public bool ReadyFor(Performance clip) => ready?.Invoke(clip) ?? true;
    // Even a typing-only office scene parks a cup on the coaster.
    public bool CanSetDesk(PetMotion pet, DeskTheme theme) => pet.CanResize && pet.DeskSpace() == null &&
        (deskReady?.Invoke() ?? true) && (theme != DeskTheme.Office || Available(ActionCatalog.Find("drink_milk_tea")!));
    public bool Available(Performance clip) => ValidLength(clip, length(clip));
    static bool ValidLength(Performance clip, float seconds) =>
        float.IsFinite(seconds) && seconds > 0 && clip.Cycles > 0 && seconds * clip.Cycles <= clip.Timeout;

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
        var definition = ActionCatalog.Lookup(id);
        if (definition == null || !definition.Allows(source))
            return Reject(definition?.Id ?? "unknown", source, ActionResult.Denied, "来源无此权限");
        var clip = definition as Performance;
        if (clip != null)
        {
            if (!clip.Fits(pet) || !ReadyFor(clip))
                return Reject(id, source, ActionResult.Denied, clip.Pose == StartPose.Seated ? "需要先坐稳" : "需要空手站稳");
            clipMode = pet.Mode;
            period = length(clip);
            if (!ValidLength(clip, period))
                return Reject(id, source, ActionResult.Failed, "片段不可用");
        }
        else if (source == ActionSource.Model && definition.ShortDesk is { } theme)
        {
            if (!CanSetDesk(pet, theme)) return Reject(id, source, ActionResult.Denied, "没有可用的桌面空间或骨骼映射");
            Desk = new(theme, now, Random.Shared, showcase: false, brief: true);
            pet.Choose(Travel.Stand);
        }
        else if (dispatch == null || !dispatch())
            return Reject(id, source, ActionResult.Denied, "动作条件不满足");

        elapsed = 0;
        engaged = reached = false;
        completion = definition.End;
        target = completion switch
        {
            Completion.Peek => pet.PeekHandle,
            Completion.SafePlace or Completion.Taskbar => 0,
            Completion.Window => pet.Destination,
            _ => pet.AnchorHandle
        };
        pid = pet.ProcessOf(target);
        Owner = ++serial;
        OwnerResult = null;
        double timeout = Desk != null ? Desk.Duration + 3 : clip == null ? definition.Timeout : period * clip.Cycles + 2;
        Current = new(Owner, id, source, now + timeout, step);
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
        Desk = null;
        OwnerResult = Last = new(run, active.Id, active.Source, result, reason);
        events.Publish(Last);
        return true;
    }

    public void Interrupt(string reason)
    {
        if (Current != null) Finish(Current.Run, ActionResult.Interrupted, reason);
    }

    public void Advance(double now, float dt, PetMotion pet, bool nearDesk = false, bool speaking = false)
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
        if (Desk is { } desk)
        {
            if (!pet.Grounded || pet.AnchorHandle != target) { Lost(); return; }
            int before = desk.Serial;
            if (desk.Advance(now, pet, nearDesk, speaking) is { } result)
            {
                End(result, result == ActionResult.Completed ? "已收工" : pet.DeskSpace() ?? "办公已中断");
                return;
            }
            if (before != desk.Serial) Current = active with { Deadline = Math.Min(desk.Expires, now + desk.Duration + 3) };
            Sample = desk.Pose(active.Run);
            return;
        }
        if (Sample is { } sample)
        {
            if (!pet.Grounded || pet.AnchorHandle != target) { Lost(); return; }
            if (pet.Mode != clipMode ||
                pet.Habit != Habit.None || pet.Busy || pet.Navigating || pet.Climbing)
            { Interrupt("姿态已切换"); return; }
            double remaining = (double)period * sample.Clip.Cycles - elapsed;
            if (remaining <= 0) { Done(); return; }
            float weight = (float)Math.Clamp(Math.Min(elapsed, remaining) / .19, 0, 1);
            Sample = sample with { Position = (float)(elapsed % period), Weight = weight * weight * (3 - 2 * weight) };
            return;
        }
        switch (completion)
        {
            case Completion.SafePlace:
                if (pet.Navigating) break;
                if (!pet.Grounded || pet.Elevated || (pet.Center - pet.SafeGoal).Length() > .08f * pet.HalfHeight) Lost();
                else if (pet.CanResize) Done();
                break;
            case Completion.Window: case Completion.Taskbar:
                if (pet.Climbing || pet.Navigating) break;
                if (!pet.Grounded || (completion == Completion.Taskbar ? pet.Elevated : pet.AnchorHandle != target)) Lost();
                else if (pet.CanResize) Done();
                break;
            case Completion.Peek:
                if (pet.PeekHandle == 0 || pet.PeekPhase == PeekStage.Exit) Lost();
                else if (pet.PeekPhase == PeekStage.Watch) Done();
                break;
            case Completion.ExitPeek:
                if (pet.PeekHandle == 0 && pet.Grounded) Done();
                break;
            case Completion.Sleep:
                if (pet.DeepSleep) Done();
                else if (!pet.Grounded || !pet.Resting) Lost();
                break;
            case Completion.Habit:
                if (!pet.Grounded) Lost();
                else if (pet.Habit == Habit.None) Done();
                break;
            case Completion.Play:
                engaged |= pet.Engaged;
                if (pet.Play == PlayPhase.Pant) End(ActionResult.Failed, "推窗未确认位移");
                else if (!pet.Busy || pet.Play == PlayPhase.Recoil)
                {
                    if (!engaged) Lost();
                    else if (active.Id == "push_window" && !pet.PushConfirmed) End(ActionResult.Failed, "未发生位移");
                    else Done();
                }
                break;
            case Completion.Pounce:
                reached |= pet.Pounce is PouncePhase.Touch or PouncePhase.Grab;
                if (pet.Pounce == PouncePhase.None) { if (reached) Done(); else Lost(); }
                break;
            case Completion.Tail:
                if (elapsed >= 2.2) Done();
                break;
            case Completion.Moving:
                if (!pet.Grounded) Lost();
                else if (pet.TravelSpeed > 0) Done();
                break;
            case Completion.Posture:
                if (!pet.Grounded) Lost();
                else if (pet.Mode == (active.Id == "sit" ? Travel.Sit : Travel.Stand) && elapsed >= .24) Done();
                break;
            default: End(ActionResult.Failed, "未知动作"); break;
        }
    }
}

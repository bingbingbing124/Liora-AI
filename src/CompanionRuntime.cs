using System;
using System.Linq;
using DesktopPet.Behavior;
using DesktopPet.Core;
using DesktopPet.Core.Events;
using DesktopPet.Core.Ai;
using DesktopPet.Character;
using DesktopPet.Platform;
using DesktopPet.World;
using Godot;
using Point = System.Numerics.Vector2;

namespace DesktopPet;

public partial class Main
{
    PetState state = new();
    UtilityBrain brain = null!;
    bool dailyProbe;
    DailyActivity dailyActivity = null!;
    readonly DynamicFrameScheduler scheduler = new();
    readonly CompanionEventBus events = new();
    public ICompanionEventBus Events => events;
    bool Live => platform != null && pushFixture == 0 && !smoke && probeHandle == 0 && !m3Probe;
    SafetySample input;
    WindowPush? push;
    Point previousSample;
    double thoughtBudget, manualUntil, nextSave, focusUntil, autoPeekUntil, playDeadline;
    nint focused;
    bool mouseTransparent, automaticPlay, testTug;
    double autoPounceUntil;
    double nextGreeting;
    (BaseState State, OverrideState Physics)? lastPose;

    static bool DisplaysChanged(DesktopSnapshot a, DesktopSnapshot b) =>
        a.Monitors.Length != b.Monitors.Length || a.Monitors.Any(m =>
            !b.Monitors.Any(n => m.Device == n.Device && n.Bounds == m.Bounds && n.DpiScale == m.DpiScale && n.Primary == m.Primary));

    void SaveState()
    {
        if (!Live || statePath == null || tray == null) return;
        try
        {
            var next = state with
            {
                Position = body.SavePosition() ?? state.Position, UserScale = scale.Applied,
                Tug = tray.Strength, Personality = tray.Personality, Performance = tray.Performance, Autonomous = tray.Autonomous,
                StartWithWindows = platform!.StartWithWindows, MischiefEnabled = tray.MischiefEnabled,
                WindowsEnabled = tray.WindowsEnabled, InteractionEnabled = tray.InteractionEnabled, Quiet = tray.Quiet
            };
            if (next != state || !System.IO.File.Exists(statePath) || nextSave == 0) next.Save(statePath);
            state = next;
        }
        catch (Exception e) { GD.PushWarning($"Pet state save: {e.Message}"); }
    }
    void PreferencesChanged()
    {
        brain.Mode = tray!.Personality;
        if (!tray.InteractionEnabled) attention.Clear();
        if (tray.Quiet) SilenceAutonomy();
        if (!tray.WindowsEnabled && director.Story?.NeedsWindow == true) director.Interrupt("窗口互动已关闭");
        if (!tray.Autonomous && state.Autonomous)
        {
            if (director.Current?.Source == ActionSource.Autonomous) director.Interrupt("关闭自主");
            if (automaticPlay) CancelPlay();
            if (director.Desk == null && (autoPeekUntil != 0 || !body.Navigating && body.Habit == Habit.None)) body.Choose(Travel.Stand);
            autoPeekUntil = 0;
        }
        bool off = !tray.MischiefEnabled || tray.Hidden;
        bool noPush = off || !tray.WindowsEnabled;
        bool noCatch = off || !tray.InteractionEnabled;
        if (body.Game == Intent.Push ? noPush : noCatch)
        {
            if (body.Busy) director.Interrupt("互动已关闭");
            CancelPlay();
        }
        if (noPush && pendingAction == DesktopAction.Push ||
            noCatch && pendingAction is DesktopAction.Latch or DesktopAction.Tug) pendingAction = null;
        SaveState();
    }
    void ManualChoice()
    {
        ai?.Manual();
        director.Interrupt("手动选择");
        pendingAction = null;
        autoPeekUntil = 0;
        CancelPlay();
        body.EndHabit();
        manualUntil = Time.GetTicksUsec() / 1e6 + 30;
        brain.Interacted(300);
    }
    void React(Gesture g)
    {
        if (g == Gesture.None) return;
        interactions.Touch(g);
        if (ActionCatalog.Reaction(g) is { } reaction)
        {
            if (!touch.Pressed && !body.Dragging)
            {
                ai?.Manual();
                director.Interrupt("触摸");
                resumeAfterPoke = body.Mode;
                if (body.CanResize && body.Habit == Habit.None && animation.ClipLength(reaction) > 0) body.Choose(Travel.Stand);
                director.Start(reaction.Id, ActionSource.Touch, Time.GetTicksUsec() / 1e6, body);
            }
        }
        else animation.React(g);
        brain.Interacted();
        events.Publish(new Touched(g));
    }
    void CancelPlay()
    {
        platform?.StopTug();
        if (body.Busy) body.ReleasePlay(true);
        ClearPlayInput();
    }
    void ClearPlayInput()
    {
        if (mouseTransparent) platform!.PassThrough(!tray!.InteractionEnabled);
        if (body.ExternalShakeSampling && playDeadline > 0 && platform != null)
        {
            GD.Print($"Tug finished: {platform.TugReport}");
            if (tray != null) tray.Tooltip = platform.ConfirmedWrites > 0
                ? $"Liora · 已确认 {platform.ConfirmedWrites} 次光标回拉" : "Liora · 本轮未确认光标位移，请检查游戏或全屏状态";
        }
        mouseTransparent = automaticPlay = testTug = false;
        playDeadline = 0;
        push = null;
    }
    // Why the last Perform call returned false: a short user-facing reason, a log
    // detail, and whether waiting cannot help (a menu switch is off).
    string refusal = "", refusalDetail = "";
    bool refusalFinal;
    bool Refuse(string reason, string detail, bool final = false)
    {
        refusal = reason;
        refusalDetail = detail;
        refusalFinal = final;
        return false;
    }
    bool Perform(Intent intent, Point cursor, bool automatic, bool aiRequest = false)
    {
        if (aiRequest && intent is Intent.Push or Intent.Tug) return Refuse("模型无此权限", "model denied", true);
        refusal = refusalDetail = "";
        refusalFinal = false;
        switch (intent)
        {
            case Intent.Stroll: body.Choose(Travel.Walk); break;
            case Intent.Jog: body.Choose(Travel.LightJog); break;
            case Intent.Sprint: body.Choose(Travel.FastRun); break;
            case Intent.Stand: body.Choose(Travel.Stand); break;
            case Intent.Rest: body.Choose(Travel.Sit); break;
            case Intent.Taskbar: if (!body.GoTo(body.Center, true)) return false; break;
            case Intent.Pounce:
                if (!body.ChasePointer(cursor, desktopCenter.Y - animation.Head.Y, visualOnly: true)) return false;
                autoPounceUntil = Time.GetTicksUsec() / 1e6 + 6;
                break;
            case Intent.Explore:
            case Intent.Climb:
                bool climb = intent == Intent.Climb;
                if (body.VisitTarget(input.Foreground, climb) is not { } dest || !body.GoTo(dest, false, climb)) return false;
                break;
            case Intent.Peek:
                if (!body.TogglePeek(input.Foreground)) return false;
                autoPeekUntil = Time.GetTicksUsec() / 1e6 + 10;
                break;
            case Intent.Tilt:
            case Intent.LookDown:
            case Intent.Nap:
                if (!body.StartHabit(intent, cursor.X - body.Center.X)) return false;
                break;
            case Intent.Latch:
            case Intent.Tug:
            case Intent.Push:
                bool explicitTug = intent == Intent.Tug && !automatic;
                if (!tray!.MischiefEnabled) return Refuse("调皮互动已关闭", "mischief disabled", true);
                if (touch.Pressed || hidden) return Refuse("正在按住角色或桌宠已隐藏", $"touchPressed={touch.Pressed} hidden={hidden}");
                if (input.Blocked) return Refuse("锁屏、全屏或检测到游戏窗口", "input blocked: " + platform?.SafetyReport);
                if (input.Escape) return Refuse("Esc 正被按住", "escape held");
                if (explicitTug ? input.JustPressed : input.Cancel)
                    return Refuse(input.Button || input.JustPressed ? "请先松开鼠标按键" : "检测到键盘或窗口操作，请停手",
                        $"input cancel: button={input.Button} justPressed={input.JustPressed} typing={input.Typing}; {platform?.SafetyReport}");
                if (!explicitTug && !body.CanResize) return Refuse("角色还在移动或落地缓冲", "pet not settled: " + body.ResizeBlocker);
                if (intent == Intent.Push)
                {
                    if (runtimeProbe || !tray.WindowsEnabled) return Refuse("窗口互动已关闭", "window interaction disabled", true);
                    var world = DesktopTopologyBuilder.Build(snapshot!);
                    var plan = PushPlan.Find(world, body.Center * dpi, automatic ? null : cursor * dpi,
                        body.HalfHeight * 2 * dpi, Random.Shared.Next(80, 161), automatic ? input.Foreground : 0);
                    if (plan == null || automatic && plan.Value.Inside) return Refuse("指针处没有可推的普通浮窗（需侧边露出、两侧留空、未最大化）",
                        "no push plan: " + PushPlan.Explain(world, automatic ? null : cursor * dpi));
                    if (!body.StartPlay(intent, plan.Value.Contact(0) / dpi, 0, plan.Value.Sign))
                        return Refuse("角色正忙", "StartPlay refused: " + body.ResizeBlocker);
                    push = new(plan.Value);
                }
                else
                {
                    if (!tray.InteractionEnabled) return Refuse("鼠标交互已关闭", "mouse interaction disabled", true);
                    if (!explicitTug && !body.HasCursorRoom(cursor, intent))
                        return Refuse("指针太靠下或不在工作区内，请移到屏幕中上部", $"no cursor room at ({cursor.X:F0},{cursor.Y:F0})");
                    if (!body.StartPlay(intent, cursor, Random.Shared.NextSingle(), test: explicitTug))
                        return Refuse("角色正忙", $"StartPlay refused: {body.ResizeBlocker} dragging={body.Dragging}");
                    testTug = explicitTug;
                    // Even the click that releases her should reach the app underneath.
                    platform!.PassThrough(true);
                    mouseTransparent = true;
                }
                automaticPlay = automatic;
                brain.Cooldown(intent);
                break;
            default: return false;
        }
        events.Publish(new ActionChosen(intent, automatic));
        return true;
    }

    void Think(double now, float dt, Point cursor, Vector2 fromHead)
    {
        var tray = this.tray!;
        var platform = this.platform!;
        if (body.Busy && body.Play != PlayPhase.Recoil)
        {
            bool cancelInput = body.Game == Intent.Tug ? input.JustPressed || input.Escape || input.Blocked :
                body.CursorHeld ? input.Button || input.Escape || input.Blocked : input.Cancel;
            if (cancelInput || touch.Pressed || !tray.MischiefEnabled || body.ExternalShakeSampling && body.CursorHeld && platform.HoldReleased ||
                playDeadline > 0 && now >= playDeadline)
            {
                platform.StopTug();
                body.ReleasePlay(measuredVelocity: body.CursorHeld && platform.HoldReleased ? platform.HoldVelocity / dpi : null);
                if (cancelInput || touch.Pressed || !tray.MischiefEnabled) director.Interrupt("用户或安全中止");
                ClearPlayInput();
                manualUntil = Math.Max(manualUntil, now + 4);
            }
            else if (body.Game == Intent.Push && push != null && body.Play != PlayPhase.Pant)
            {
                var current = platform.ReadPushTarget(push.Plan.Window.Handle) ?? default;
                if (automaticPlay && current.Handle == input.Foreground && !push.Plan.Inside)
                { director.Interrupt("目标已前置"); CancelPlay(); return; }
                var result = push.Advance(current, body.Play == PlayPhase.Push ? body.PlayTime : 0, now, platform.TryPush);
                if (result == PushResult.Lost)
                {
                    director.Finish(director.Owner, ActionResult.TargetLost, "推窗目标失效");
                    CancelPlay();
                }
                else if (director.Story?.Kind == StoryKind.Push && !push.Accepted &&
                    (result == PushResult.Blocked || push.Requested > 0))
                    director.Finish(director.Owner, ActionResult.Denied, "平台未受理");
                else body.TrackPlay(push.Plan.Contact(push.Actual) / dpi,
                    result == PushResult.Moved || MathF.Abs(push.Actual) >= 3, push.Accepted);
            }
            else if (body.Game is Intent.Latch or Intent.Tug) body.TrackPlay(cursor);
        }
        // Autonomous pounces only reach for the pointer. Never convert one to a physical tug.
        if (body.Pounce == PouncePhase.None) autoPounceUntil = 0;
        if (autoPounceUntil > 0 && body.Pounce == PouncePhase.Tracking &&
            (now >= autoPounceUntil || !tray.Autonomous || !tray.MischiefEnabled || !tray.InteractionEnabled || input.Cancel))
            body.Choose(Travel.Stand);
        if (autoPounceUntil == 0 && body.Reaching && tray.MischiefEnabled && tray.InteractionEnabled &&
            !input.Cancel && !touch.Pressed && !runtimeProbe && body.TryCatchPointer(cursor,
                animation.Fingertips.Left, animation.Fingertips.Right, Random.Shared.NextSingle()))
        {
            director.Interrupt("接住指针");
            director.Start(ActionCatalog.Name(body.Game), ActionSource.Tray, now, body, () => true);
            platform.PassThrough(true);
            mouseTransparent = true;
            brain.Cooldown(body.Game);
            events.Publish(new ActionChosen(body.Game, false));
        }
        if (ai?.Actions.ControlsPeek == true) autoPeekUntil = 0;
        if (autoPeekUntil > 0 && now >= autoPeekUntil)
        {
            if (body.PeekHandle != 0) body.Choose(Travel.Stand);
            autoPeekUntil = 0;
        }
        if (focused != input.Foreground) { focused = input.Foreground; focusUntil = now + 8; }
        thoughtBudget += dt;
        while (thoughtBudget + 1e-8 >= UtilityBrain.Period)
        {
            thoughtBudget -= UtilityBrain.Period;
            float speed = brain.Ticks == 0 ? 0 : Point.Distance(cursor, previousSample) * 10;
            previousSample = cursor;
            bool available = !Quiet && ai?.Focused != true && director.Current == null && ai?.Actions.Locked(now) != true && ai?.UserBusy != true &&
                tray.Autonomous && now >= manualUntil && pendingAction == null && !touch.Pressed &&
                !input.Button && !input.Escape && body.CanResize && body.Habit == Habit.None && !animation.Active &&
                animation.Expression is not { Tracking: true };
            var vibe = ai?.Mood.Active(now, Quiet) ?? Atmosphere.None;
            bool stay = vibe is Atmosphere.SelfPlay or Atmosphere.StayNear or Atmosphere.Relax;
            bool near = fromHead.Length() < body.HalfHeight * 1.03f;
            bool mischief = available && !runtimeProbe && !input.Cancel && tray.MischiefEnabled;
            bool visit = available && tray.WindowsEnabled && body.VisitTarget(focused, false) != null;
            var weights = emotion.WeightsFor(localProfile?.Recipe ?? defaultRecipe, localProfile?.Memory, localTime, body.Preferences);
            if (ai?.Running == true) weights = ai.Mood.Bias(weights, now, Quiet);
            // Do not retune a pendulum midway through the user's gesture.
            if (!body.Dragging) body.GrabResistance = weights.Mischief;
            var action = brain.Tick(new(input.Idle, speed, near, available && !stay, body.Moving, body.DeepSleep,
                body.NearEdge, body.Elevated, visit, visit && body.VisitTarget(focused, true) != null,
                tray.WindowsEnabled,
                mischief && tray.WindowsEnabled, mischief && tray.InteractionEnabled && body.HasCursorRoom(cursor, Intent.Latch),
                now < focusUntil), weights, ai?.Mood.Active(now, Quiet) == Core.Ai.Atmosphere.Sleepy ? 1 : emotion.Night, emotion.Current.Reserved);
            if (available && stay && (body.Mode is not (Travel.Sit or Travel.Stand) ||
                vibe == Atmosphere.Relax && body.Mode == Travel.Stand))
            {
                director.Start("sit", ActionSource.Autonomous, now, body, () => { body.Choose(Travel.Sit); return true; });
                continue;
            }
            var daily = dailyActivity.Choose(now, available && action == Intent.None && !input.Cancel &&
                (!runtimeProbe || dailyProbe || stay) && ai?.Speaking != true, body, director, emotion.Current, brain.Energy, vibe);
            if (daily != null) director.Start(daily.Id, ActionSource.Autonomous, now, body);
            if (action == Intent.None) continue;
            if (!runtimeProbe && TryStory(action, now, cursor)) continue;
            if (action == Intent.Stand && near && !emotion.Current.Reserved && body.Mode == Travel.Stand && !input.Cancel &&
                now >= nextGreeting && animation.ClipLength(ActionCatalog.Wave) > 0)
            {
                if (director.Start(ActionCatalog.Wave.Id, ActionSource.Autonomous, now, body)) nextGreeting = now + 90;
            }
            else director.Start(ActionCatalog.Name(action), ActionSource.Autonomous, now, body, () => Perform(action, cursor, true));
        }
    }
    void AfterStep(double now)
    {
        if (body.CursorHeld && playDeadline == 0)
        {
            playDeadline = now + body.HoldSeconds;
            if (!runtimeProbe && body.Play == PlayPhase.Pull)
            {
                var strength = testTug ? TugStrength.Strong : tray!.Strength;
                if (strength != TugStrength.VisualOnly)
                {
                    body.ExternalShakeSampling = true;
                    platform!.BeginTug(body.HoldSeconds, body.ContactPoint * dpi, body.TugAnchor * dpi, strength, testTug);
                    GD.Print($"Tug contact: mode={strength}, test={testTug}, seconds={body.HoldSeconds:F2}, {platform.TugReport}");
                }
            }
        }
        if (!body.Busy && (mouseTransparent || push != null))
        {
            platform!.StopTug();
            ClearPlayInput();
        }
        if (now >= nextSave && !body.Busy)
        {
            ai?.ExpireEvents();
            SaveState();
            nextSave = now + 10;
        }
    }
    void ScheduleFrame(double now)
    {
        bool active = ai?.Animating == true || director.Story != null || director.Desk != null || body.Moving || body.Busy || body.Recovery > 0 || body.Surprised || animation.Active ||
            body.Habit != Habit.None && !body.DeepSleep || touch.Pressed || pendingAction.HasValue || scale.Due(now) ||
            animation.Expression is { Attention: AttentionKind.Passing };
        int fps = scheduler.Evaluate(now, false, active, body.DeepSleep, tray!.Performance);
        if (Engine.MaxFps != fps) Engine.MaxFps = fps;
        var pose = (animation.State, animation.Physics);
        if (lastPose == pose) return;
        lastPose = pose;
        events.Publish(new PoseChanged(pose.State, pose.Physics));
    }
}

using System;
using DesktopPet.Behavior;
using DesktopPet.Core;
using Godot;
using Point = System.Numerics.Vector2;

namespace DesktopPet;

public partial class Main
{
    readonly Emotion emotion = new();
    Attention attention = new();
    readonly BehaviorRecipe defaultRecipe = new();
    CompanionProfile? localProfile;
    EmotionStore? emotionStore;
    DateTimeOffset localTime;
    Reunion reunion;
    double lastEmotion, nextCheckpoint, welcomeStart, nextTrace;
    bool traceEmotion, warnedEmotion;
    nint seenForeground;

    void StartEmotion(bool trace)
    {
        traceEmotion = trace;
        localProfile = ai?.Profile;
        localTime = DateTimeOffset.Now;
        lastEmotion = Time.GetTicksUsec() / 1e6;
        emotion.Advance(0, localTime, false, localProfile?.Recipe.DynamicMoodEnabled ?? true);
        if (localProfile != null) localProfile.HistoryReset += ResetEmotion;
        if (runtimeProbe)
        {
            welcomeStart = double.NegativeInfinity;
            return;
        }
        emotionStore = new(ProjectSettings.GlobalizePath("user://pet_emotion.json"));
        reunion = emotionStore.Load()?.Resume(localTime, emotion, brain) ?? Reunion.Hello;
        welcomeStart = lastEmotion;
        SaveEmotion(false);
    }

    void ResetEmotion()
    {
        emotion.Reset();
        attention.Clear();
        welcomeStart = double.NegativeInfinity;
        SaveEmotion(false);
    }

    void SaveEmotion(bool exit)
    {
        if (emotionStore == null) return;
        nextCheckpoint = lastEmotion + 30;
        if (emotionStore.Save(new(1, DateTimeOffset.Now, exit, emotion.Current, brain.Energy)) || warnedEmotion) return;
        warnedEmotion = true;
        const string warning = "情绪存档不可用，保留原文件。本次情绪可能无法保存。";
        GD.PushWarning(warning);
        if (tray != null) tray.Tooltip = "Liora · " + warning;
    }

    void UpdateEmotion(double now)
    {
        bool enabled = localProfile?.Recipe.DynamicMoodEnabled ?? true;
        bool changed = enabled != emotion.Enabled;
        if (!changed && now < lastEmotion + .1) return;
        double elapsed = now - lastEmotion;
        lastEmotion = now;
        localTime = DateTimeOffset.Now;
        bool resting = body.Grounded && !body.Dragging && !body.Busy &&
            (body.DeepSleep || body.Mode == Travel.Sit && body.Habit == Habit.None);
        emotion.Advance(elapsed, localTime, resting, enabled);
        if (elapsed > 5)
        {
            brain.RecoverEnergy(brain.Energy, elapsed);
            attention.Clear();
        }
        if (hidden || changed)
        {
            if (director.Story?.Kind == StoryKind.Welcome) director.Interrupt("重逢已跳过");
            welcomeStart = double.NegativeInfinity;
            attention.Clear();
            seenForeground = 0;
        }
        if (emotionStore != null && (changed || now >= nextCheckpoint)) SaveEmotion(false);
        if (traceEmotion && now >= nextTrace)
        {
            nextTrace = now + 2;
            GD.Print($"EMOTION {emotion.Current} energy={brain.Energy:F2} night={emotion.Night:F2} reunion={reunion} " +
                $"story={director.Story?.Kind}/{director.Story?.Step} quiet={Quiet} reading={focusBuffer.Reading} " +
                $"attention={animation.Expression?.Attention} action={director.Current?.Id ?? body.Mode.ToString()} " +
                $"source={director.Current?.Source} run={director.Current?.Run} last={director.Last?.Result} " +
                $"reason={director.Last?.Reason} ai={ai?.Running == true}");
        }
    }

    void Express(double now, Point cursor, Vector2 fromHead, bool pointerEnabled)
    {
        Point? focus = null;
        if (seenForeground != input.Foreground)
        {
            if (seenForeground != 0 && input.Foreground != 0 && tray!.WindowsEnabled)
                foreach (var window in snapshot!.Windows)
                    if (window.Handle == input.Foreground)
                    {
                        focus = (window.Bounds.Min + window.Bounds.Max) / (2 * dpi) - body.Center;
                        break;
                    }
            seenForeground = input.Foreground;
        }
        bool settled = !touch.Pressed && !input.Blocked && !input.Escape && !body.Moving && body.CanResize &&
            body.Habit == Habit.None && pendingAction == null;
        bool free = settled && director.Current == null;
        if (double.IsFinite(welcomeStart))
        {
            if (free && now - welcomeStart < 1 && !Quiet && ai?.Speaking != true && ai?.UserBusy != true &&
                ai?.Mood.Active(now) is not (Core.Ai.Atmosphere.Focus or Core.Ai.Atmosphere.SelfPlay or Core.Ai.Atmosphere.StayNear) &&
                tray!.Autonomous && emotion.Enabled && !animation.Active && !input.Button && now >= manualUntil)
                director.StartStory(StoryKind.Welcome, now, body, reunion: reunion, night: emotion.Night);
            welcomeStart = double.NegativeInfinity;
        }
        var signal = director.Story?.Cue(emotion.Current) ?? new Behavior.Expression(emotion.Current);
        bool available = settled && !body.Surprised && animation.FreeLook != LookChannels.None &&
            (free || director.Sample != null || director.Desk != null || director.Current?.Id == "happy_tail");
        if (!available)
        {
            attention.Clear();
            if (animation.Expression is { Tracking: true } or { Attention: AttentionKind.Hover } &&
                (input.Escape || input.Blocked || body.Dragging || !body.Grounded || body.Climbing || body.DeepSleep))
                animation.ResetLook();
        }
        else if (signal.Attention == AttentionKind.None)
            signal = attention.Sample(now, new(fromHead.X, fromHead.Y), cursor, body.HalfHeight,
                focus, emotion.Current, pointerEnabled);
        if (free && ai != null && (ai.Running || ai.Inspecting)) signal = ai.Pose(signal);
        animation.Expression = signal with { Speaking = ai?.Speaking == true };
    }
}

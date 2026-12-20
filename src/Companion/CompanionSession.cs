using System;
using System.Collections.Concurrent;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using DesktopPet.Behavior;
using DesktopPet.Core;
using DesktopPet.Core.Ai;
using DesktopPet.Core.Events;
using DesktopPet.Platform;
using DesktopPet.Platform.Windows;
using DesktopPet.World;
using Godot;

namespace DesktopPet.Companion;

// State and scene access stay on the Godot thread. Only immutable turn snapshots,
// the platform capture and cancellable HTTP work cross the thread boundary.
internal sealed class CompanionSession : IDisposable
{
    readonly IDesktopPlatformBridge platform;
    readonly TrayController tray;
    readonly PetMotion pet;
    readonly ICompanionEventBus events;
    readonly AiConfigFile file;
    readonly ICompanionClient client;
    readonly Func<string, nint, bool, CancellationToken, (Perception Desktop, byte[]? Jpeg)> observe;
    readonly ChatMemory memory = new();
    readonly CompanionProfile profile;
    public Weights EffectiveWeights => profile.Memory.Effective(profile.Recipe, DateTimeOffset.Now);
    public void RecordGrab() => profile.Record(Interaction.Grab, DateTimeOffset.Now);
    public void ExpireEvents() => profile.ExpireEvents(DateTimeOffset.Now);
    readonly ObservationTimer timer = new();
    readonly ConcurrentQueue<Action> pending = new();
    readonly SettingsPanel panel;
    readonly ChatOverlay chat;
    CancellationTokenSource? request, listing, compiling;
    AiSettings settings = new();
    SafetySample input;
    nint lastExternal;
    string notice = "";
    readonly Func<string> physical;
    double now, testAt;
    bool hidden, userTurn, inverted, shaken, broken, disposed, testPending;
    int manual;
    PlayPhase previous;
    public readonly CompanionActions Actions = new();
    public bool PanelOpen => panel.Open;
    public bool Running { get; private set; }
    public bool OverlayVisible => chat.Visible;
    public bool Animating => panel.Open || chat.Animating;

    public CompanionSession(Node parent, IDesktopPlatformBridge platform, TrayController tray, PetMotion pet,
        ICompanionEventBus events, Func<string> physical, ICompanionClient? client = null, AiConfigFile? config = null,
        Func<string, nint, bool, CancellationToken, (Perception Desktop, byte[]? Jpeg)>? observe = null)
    {
        this.platform = platform;
        this.tray = tray;
        this.pet = pet;
        this.physical = physical;
        this.events = events;
        this.client = client ?? new OpenAiClient();
        this.observe = observe ?? platform.Observe;
        file = config ?? new(ProjectSettings.GlobalizePath("user://ai_config.json"), WindowsSecrets.Protect, WindowsSecrets.Unprotect);
        try { settings = file.Load(); }
        catch { broken = true; notice = "读取失败，已停用 AI。重新填写并保存可重置配置。"; }
        Running = settings.Ready;
        profile = new(config == null ? ProjectSettings.GlobalizePath("user://") : null,
            DateTimeOffset.Now, settings.Personas[settings.Selected].Prompt);
        var theme = Ui.Style();
        float dpi = platform.DpiScale;
        chat = new(parent, theme, dpi, text => Start(text, true));
        panel = new(parent, dpi, theme, Save, Fetch, Clear, Sound, () => pending.Enqueue(RefreshRendering), profile, Compile);
        tray.ShowSound(settings.Volume, settings.Mute);
        tray.SettingsRequested += Open;
        tray.VolumeRequested += OpenSound;
        tray.MuteRequested += ToggleMute;
        tray.ChatRequested += Invite;
        events.Received += OnEvent;
    }

    void RefreshRendering()
    {
        if (!hidden) return;
        RenderingServer.RenderLoopEnabled = panel.Open;
        Engine.MaxFps = panel.Open ? 30 : 5;
    }
    void Open() => pending.Enqueue(() => { panel.Show(settings); panel.Notice(profile.Warning.Length > 0 ? profile.Warning : notice); });
    void OpenSound() => pending.Enqueue(() => panel.ShowSound(settings));
    void ToggleMute() => pending.Enqueue(() => Sound(settings.Volume, !settings.Mute));
    void Invite() => pending.Enqueue(() =>
    {
        if (!settings.Ready) { Open(); return; }
        if (hidden) { tray.Tooltip = "Liora · 请先显示桌宠"; return; }
        chat.Invite();
    });

    void Sound(int volume, bool mute)
    {
        settings = settings with { Volume = volume, Mute = mute };
        if (mute || volume == 0) chat.StopAudio();
        panel.SyncSound(settings);
        tray.ShowSound(volume, mute);
        if (broken) return;
        try { file.Save(settings); }
        catch { Status("音量只在本次运行生效，无法写入配置。"); }
    }
    void Status(string message)
    {
        notice = message;
        tray.Tooltip = "Liora · " + message;
        panel.Notice(message);
    }
    void Clear()
    {
        Stop();
        memory.Clear();
        chat.Clear();
        Status("对话记忆已清空。");
    }
    void Save(AiSettings value, bool observe)
    {
        try { file.Save(value); }
        catch { Status("无法保存，请检查用户数据目录和 Windows 加密服务。"); return; }
        Stop();
        chat.Clear();
        if (settings.Api != value.Api || settings.Key != value.Key || settings.Model != value.Model ||
            settings.Personas[settings.Selected] != value.Personas[value.Selected] || !value.Enabled)
            memory.Clear();
        memory.Trim(value.Capacity);
        settings = value;
        Running = value.Ready;
        broken = false;
        timer.Reset();
        tray.ShowSound(settings.Volume, settings.Mute);
        panel.SyncSound(settings);
        Actions.Cancel(pet);
        panel.Hide();
        Status(settings.Ready ? "设置已保存，单击角色可呼出聊天气泡。" : "本地自主陪伴");
        if (observe)
        {
            if (hidden) { Status("当前已隐藏、全屏或锁屏，未发起观察。"); return; }
            testPending = true;
            testAt = now + .45;
        }
        else if (settings.Ready && !hidden) chat.Invite();
    }
    static string Failure(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: { } code } => $"服务返回 HTTP {(int)code}，请检查地址、密钥和模型。",
        OperationCanceledException => "请求超时或桌面不可用，稍后再试。",
        HttpRequestException => "无法连接模型服务，请检查网络和地址。",
        _ => "没有收到有效回复，请检查模型及输出上限。"
    };
    void Fetch(AiSettings s)
    {
        if (listing != null) return;
        panel.Querying = true;
        panel.Notice("正在读取模型列表…");
        var source = listing = new(TimeSpan.FromSeconds(25));
        var token = source.Token;
        _ = Task.Run(async () =>
        {
            string[]? ids = null;
            string? error = null;
            try { ids = await client.Models(s, token).ConfigureAwait(false); }
            catch (Exception e) { error = Failure(e); }
            pending.Enqueue(() =>
            {
                panel.Querying = false;
                source.Dispose();
                listing = null;
                if (ids == null) panel.Notice(error!);
                else panel.Populate(s, ids);
            });
        });
    }
    void Compile(AiSettings draft)
    {
        if (compiling != null) return;
        var before = profile.Recipe;
        var prompt = draft.Personas[draft.Selected].Prompt;
        var source = compiling = new(TimeSpan.FromSeconds(20));
        var token = source.Token;
        panel.Compiling = true;
        panel.Notice("正在根据当前人设生成…");
        _ = Task.Run(async () =>
        {
            BehaviorRecipe? result = null;
            string error = "";
            try
            {
                var answer = await client.CompilePersona(draft, token).ConfigureAwait(false);
                result = before.Compile(prompt, answer);
                token.ThrowIfCancellationRequested();
            }
            catch (Exception ex) { result = null; error = Failure(ex); }
            pending.Enqueue(() =>
            {
                panel.Compiling = false;
                compiling = null;
                source.Dispose();
                if (result == null) panel.Notice(error + " 原权重已保留。");
                else if (!ReferenceEquals(before, profile.Recipe) || !panel.Matches(draft))
                    panel.Notice("设置已变更，未覆盖当前权重。");
                else panel.SaveRecipe(result);
            });
        });
    }
    public void Manual()
    {
        manual++;
        Actions.Cancel(pet);
    }
    void Stop()
    {
        request?.Cancel();
        request?.Dispose();
        request = null;
        testPending = false;
    }
    void Start(string text, bool user = false, bool test = false)
    {
        if (hidden || !settings.Ready || disposed || platform.Locked) return;
        if (request != null && !user && !test) return;
        string brief = "";
        if (user)
        {
            timer.Reset();
            var sent = DateTimeOffset.Now;
            brief = profile.Memory.Brief(sent, profile.Recipe.MemoryEnabled, profile.Recipe.DynamicMoodEnabled);
            profile.Record(Interaction.Chat, sent);
        }
        Stop();
        userTurn = user || test;
        var source = request = new(TimeSpan.FromSeconds(90));
        var token = source.Token;
        int revision = manual;
        var s = settings;
        var history = memory.Snapshot(s.Capacity);
        string pose = physical();
        nint active = lastExternal;
        bool vision = s.Vision && !panel.Open;
        if (test) Status("正在观察桌面…");
        _ = Task.Run(async () =>
        {
            byte[]? frame = null;
            try
            {
                var observation = observe(pose, active, vision && client.AcceptsImages(s), token);
                frame = observation.Jpeg;
                token.ThrowIfCancellationRequested();
                var seen = observation.Desktop;
                // Keep at most one pending text refresh, even on very fast long streams.
                string? latest = null;
                void Stream(string partial)
                {
                    if (Interlocked.Exchange(ref latest, partial) != null) return;
                    pending.Enqueue(() =>
                    {
                        string current = Interlocked.Exchange(ref latest, null)!;
                        if (request == source && !token.IsCancellationRequested) chat.Receive(current, false);
                    });
                }
                var reply = await client.Complete(s, seen, history, text, frame, Stream, token, brief).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                pending.Enqueue(() =>
                {
                    if (request != source) return;
                    chat.Receive(reply.Text, true);
                    chat.EndStream();
                    memory.Commit(s.Capacity, user ? text : null, reply);
                    if (revision == manual && !pet.Dragging) Actions.Enqueue(reply.Actions, seen, now);
                    if (test)
                    {
                        var mode = seen.Private ? "隐私保护，已使用文字" : frame == null || !client.AcceptsImages(s) ? "文字" : "图片";
                        Status($"观察完成（{mode}）" + (reply.Silent ? "，选择安静陪伴。" : "。"));
                    }
                    Stop();
                });
            }
            catch (Exception ex)
            {
                string message = Failure(ex);
                pending.Enqueue(() =>
                {
                    if (request != source) return;
                    chat.EndStream();
                    Status(message);
                    if (user || test) chat.Begin(message, "连接提示", false);
                    Stop();
                });
            }
            finally { if (frame != null) Array.Clear(frame); }
        });
    }
    void OnEvent(CompanionEvent e)
    {
        if (e is VisibilityChanged show)
        {
            hidden = !show.Visible;
            if (hidden)
            {
                Stop();
                chat.Clear();
                Manual();
                shaken = inverted = false;
                previous = PlayPhase.None;
            }
            return;
        }
        if (hidden) return;
        if (e is Touched touch)
        {
            profile.Record(touch.Gesture switch
            {
                Gesture.Petting => Interaction.Pat, Gesture.Shake => Interaction.Shake, _ => Interaction.Click
            }, DateTimeOffset.Now);
        }
        if (!Running) return;
        if (e is Touched { Gesture: Gesture.Poke }) chat.Invite();
        if (e is Touched { Gesture: Gesture.Shake }) shaken = true;
        if (e is InteractionFinished result && settings.Reactions && !Paused && request == null &&
            timer.TryReaction(now, profile.Recipe.Weights.Chattiness))
        {
            var detail = result.Outcome switch
            {
                InteractionOutcome.InvertedLanding => "刚才被拎着腿倒挂，猛甩后终于落地",
                InteractionOutcome.TugEnded => "与鼠标的拔河较劲刚结束",
                _ => "刚才推不动窗口，正扶膝喘气"
            };
            Start($"你{detail}。应景吐槽一句，别重复该动作。");
        }
    }
    public void AfterMotion()
    {
        if (!Running) return;
        if (pet.Dragging && pet.Grip.Leg && pet.Inversion > .5f) inverted = true;
        if (inverted && pet.Tumbling) shaken = true;
        if (pet.Grounded && !pet.Dragging)
        {
            if (inverted && (shaken || pet.ImpactSpeed > 1200)) events.Publish(new InteractionFinished(InteractionOutcome.InvertedLanding));
            inverted = shaken = false;
        }
        if (previous == PlayPhase.Pull && pet.Play != PlayPhase.Pull) events.Publish(new InteractionFinished(InteractionOutcome.TugEnded));
        if (previous != PlayPhase.Pant && pet.Play == PlayPhase.Pant) events.Publish(new InteractionFinished(InteractionOutcome.PushFailed));
        previous = pet.Play;
    }
    bool Paused => hidden || platform.Locked || input.Idle >= 600 || panel.Open || chat.Editing;
    public void Pump()
    {
        for (int i = 0; i < 128 && pending.TryDequeue(out var action); i++) action();
    }
    public void Tick(double time, float dt, SafetySample sample)
    {
        now = time;
        input = sample;
        if (Running && sample.Foreground != lastExternal && platform.IsExternal(sample.Foreground)) lastExternal = sample.Foreground;
        if (!userTurn && request != null && input.Idle >= 600) { Stop(); chat.EndStream(); }
        Pump();
        if (!Running) return;
        if (testPending && time >= testAt)
        {
            testPending = false;
            Start("请观察现在的桌面，主动说一句应景的话。", test: true);
        }
        if (timer.Due(dt, settings.Minutes, Paused || request != null || pet.Dragging || testPending, profile.Recipe.Weights.Chattiness))
            Start("定时观察。用户专注时可只输出 [SILENT] 和动作，适合打招呼时自然聊一句。");
    }
    public void Place(float dt, DesktopRect work, DesktopRect bounds) =>
        chat.Update(dt, settings, work, bounds, input.JustPressed);

    public void Dispose()
    {
        disposed = true;
        events.Received -= OnEvent;
        tray.SettingsRequested -= Open;
        tray.ChatRequested -= Invite;
        tray.VolumeRequested -= OpenSound;
        tray.MuteRequested -= ToggleMute;
        Stop();
        listing?.Cancel();
        listing?.Dispose();
        compiling?.Cancel();
        compiling?.Dispose();
        client.Dispose();
    }
}

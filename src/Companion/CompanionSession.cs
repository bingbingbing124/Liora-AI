using System;
using System.Collections.Concurrent;
using System.Net.Http;
using System.Linq;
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
internal sealed partial class CompanionSession : IDisposable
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
    internal CompanionProfile Profile => profile;
    internal bool Speaking => chat.Revealing;
    internal bool UserBusy => chat.Editing || PanelOpen || userTurn && request != null || asking != null;
    internal bool Reading { get; set; }
    bool Quiet => tray.Quiet || input.Blocked || Reading;
    bool automaticActions;
    Interaction? recent;
    double recentAt;
    void Record(Interaction interaction)
    {
        recent = interaction;
        recentAt = now;
        profile.Record(interaction, DateTimeOffset.Now);
        NoteInteraction(interaction);
    }
    public void RecordGrab() => Record(Interaction.Grab);
    internal float Energy { get; set; }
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
    bool hidden, userTurn, broken, disposed, testPending;
    readonly ActionDirector director;
    readonly TurnGate turns = new();
    readonly Outreach outreach = new();
    internal readonly CompanionMood Mood = new();
    internal System.Numerics.Vector2 Cursor { get; set; }
    internal Emotion Emotion { get; set; } = new();
    internal bool Focused => Mood.Active(now) == Atmosphere.Focus;
    internal bool Thinking => request != null && userTurn && now - started is >= .45 and < 3.5;
    internal bool Trace { get; set; }
#if DEBUG
    internal int ProbeHistory => memory.Snapshot(50).Length;
    internal bool ProbeWaiting => request != null;
    internal void ProbeTurn(string line) => Start(line, true);
    internal void ProbeAutomatic() => Start("定时观察。");
    internal void ProbeTimeout() => request?.Cancel();
    internal ChatOverlay ProbeOverlay => chat;
#endif
    const double RequestSeconds = 90;
    double started, fallbackUntil;
    ActionPermissions Permissions => new(tray.WindowsEnabled, tray.InteractionEnabled, tray.MischiefEnabled);
    bool Blocked => hidden || disposed || platform.Locked || input.Escape || input.Blocked;
    bool Paused => Quiet || Focused || Mood.Active(now) is Atmosphere.SelfPlay or Atmosphere.Work || Blocked || input.Idle >= 600 || PanelOpen || chat.Editing ||
        pet.Dragging || testPending;
    internal Behavior.Expression Pose(Behavior.Expression basis) =>
        Inspecting ? basis with { Look = new(.12f, .88f), Attention = AttentionKind.Hover, Sleepy = .18f } :
            Mood.Pose(basis, now, Quiet, Thinking || now < fallbackUntil);
    void TraceTurn(string phase, string result)
    {
        if (Trace) GD.Print($"COMPANION phase={phase} ms={(now - started) * 1000:F0} result={result}");
    }
    public readonly CompanionActions Actions;
    public bool PanelOpen => panel.Open || desk?.Visible == true;
    public bool Running { get; private set; }
    public bool OverlayVisible => chat.Visible;
    public bool Animating => PanelOpen || chat.Animating || Inspecting;

    public CompanionSession(Node parent, IDesktopPlatformBridge platform, TrayController tray, PetMotion pet,
        ICompanionEventBus events, Func<string> physical, ActionDirector director, ICompanionClient? client = null, AiConfigFile? config = null,
        Func<string, nint, bool, CancellationToken, (Perception Desktop, byte[]? Jpeg)>? observe = null)
    {
        this.platform = platform;
        this.tray = tray;
        this.pet = pet;
        this.physical = physical;
        this.events = events;
        this.director = director;
        Actions = new(director);
        this.client = client ?? new OpenAiClient();
        this.observe = observe ?? platform.Observe;
        file = config ?? new(ProjectSettings.GlobalizePath("user://ai_config.json"), WindowsSecrets.Protect, WindowsSecrets.Unprotect);
        try { settings = file.Load(); }
        catch { broken = true; notice = "读取失败，已停用 AI。请保留原配置，检查版本与加密状态。"; }
        Running = settings.Ready;
        profile = new(config == null ? ProjectSettings.GlobalizePath("user://") : null,
            DateTimeOffset.Now, settings.Personas[settings.Selected].Prompt);
        var theme = Ui.Style();
        float dpi = platform.DpiScale;
        chat = new(parent, theme, dpi, text => Start(text, true)) { Nickname = settings.Personas[settings.Selected].Nickname };
        panel = new(parent, dpi, theme, Save, Fetch, Clear, Sound, () => pending.Enqueue(RefreshRendering), profile, Compile);
        panel.AuthorizationChanged += Revoke;
        profile.HistoryReset += () => { recent = null; Revoke(); chat.Clear(); };
        chat.CancelRequested += Manual;
        tray.CancelRequested += Cancel;
        tray.Changed += PermissionsChanged;
        lastPermissions = Permissions;
        tray.ShowSound(settings.Volume, settings.Mute);
        tray.SettingsRequested += Open;
        tray.VolumeRequested += OpenSound;
        tray.MuteRequested += ToggleMute;
        tray.ChatRequested += Invite;
        events.Received += OnEvent;
        SetupSharing(parent, theme, config != null);
    }

    void RefreshRendering()
    {
        if (!hidden) return;
        RenderingServer.RenderLoopEnabled = panel.Open;
        Engine.MaxFps = panel.Open ? 30 : 5;
    }
    void Open() => pending.Enqueue(() => { desk?.Hide(); Manual(); chat.CloseHistory(); panel.Show(settings); panel.Notice(profile.Warning.Length > 0 ? profile.Warning : notice); });
    void OpenSound() => pending.Enqueue(() => { desk?.Hide(); panel.ShowSound(settings); });
    void ToggleMute() => pending.Enqueue(() => Sound(settings.Volume, !settings.Mute));
    void Invite() => pending.Enqueue(() =>
    {
        desk?.Hide();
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
        Revoke();
        memory.Clear();
        chat.Clear();
        Status("对话记忆已清空。");
    }
    void Save(AiSettings value, bool observe)
    {
        try { file.Save(value); }
        catch
        {
            Revoke();
            Running = false;
            memory.Clear();
            chat.Clear();
            Status("保存失败，本次已停用 AI。原文件保留，重启前请检查配置版本、目录和加密服务。");
            return;
        }
        Revoke();
        var previous = settings.Personas[settings.Selected];
        var next = value.Personas[value.Selected];
        // A nickname-only edit keeps the existing conversation and local review.
        bool reset = settings.Api != value.Api || settings.Key != value.Key || settings.Model != value.Model ||
            settings.Titles != value.Titles || settings.Vision != value.Vision || settings.ShareState != value.ShareState ||
            settings.Selected != value.Selected || previous.Name != next.Name || previous.Prompt != next.Prompt || !value.Enabled;
        chat.Clear(forgetHistory: reset);
        if (reset) memory.Clear();
        memory.Trim(value.Capacity);
        settings = value;
        chat.Nickname = next.Nickname;
        Running = value.Ready;
        broken = false;
        timer.Reset();
        tray.ShowSound(settings.Volume, settings.Mute);
        panel.SyncSound(settings);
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
        PictureUnavailableException => "这张图没能送到，也没有单独补发文字。换个能看图的模型试试吧。",
        PrivateContentException => "好像有私密信息，已在本机替你挡住。可以看看输入、人设和纸条。",
        HttpRequestException { StatusCode: { } code } => $"服务暂时没能回应（HTTP {(int)code}），可以看看地址、密钥和模型设置。",
        OperationCanceledException => "让你久等啦，这次没能收到回音，稍后再试试吧。",
        HttpRequestException => "暂时没连上模型服务，可以看看网络和地址设置。",
        _ => "刚才的回话没传好，可以看看模型和输出上限的设置。"
    };
    void Fetch(AiSettings s)
    {
        if (!s.Enabled || Blocked || listing != null || !panel.Authorized) return;
        panel.Querying = true;
        panel.Notice("正在读取模型列表…");
        var source = listing = new(TimeSpan.FromSeconds(25));
        var token = source.Token;
        _ = Task.Run(async () =>
        {
            string[]? ids = null;
            string? error = null;
            try { token.ThrowIfCancellationRequested(); ids = await client.Models(s, token).ConfigureAwait(false); }
            catch (Exception e) { error = Failure(e); }
            pending.Enqueue(() =>
            {
                if (listing != source) return;
                panel.Querying = false;
                source.Dispose();
                listing = null;
                if (Blocked || !panel.Authorized) return;
                if (token.IsCancellationRequested) { panel.Notice("模型列表请求已超时。"); return; }
                if (ids == null) panel.Notice(error!);
                else panel.Populate(s, ids);
            });
        });
    }
    void Compile(AiSettings draft)
    {
        if (!draft.Ready || Blocked || compiling != null || !panel.Authorized) return;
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
                token.ThrowIfCancellationRequested();
                var answer = await client.CompilePersona(draft, token).ConfigureAwait(false);
                result = before.Compile(prompt, answer);
                token.ThrowIfCancellationRequested();
            }
            catch (Exception ex) { result = null; error = Failure(ex); }
            pending.Enqueue(() =>
            {
                if (compiling != source) return;
                panel.Compiling = false;
                compiling = null;
                source.Dispose();
                if (Blocked || !panel.Authorized) return;
                if (token.IsCancellationRequested) { panel.Notice("人设请求已超时，原权重已保留。"); return; }
                if (result == null) panel.Notice(error + " 原权重已保留。");
                else if (!ReferenceEquals(before, profile.Recipe) || !panel.Matches(draft))
                    panel.Notice("设置已变更，未覆盖当前权重。");
                else panel.SaveRecipe(result);
            });
        });
    }
    ActionPermissions lastPermissions;
    void PermissionsChanged()
    {
        if (Permissions != lastPermissions) Manual();
        if (tray.Quiet || !tray.Autonomous) EndLocalIntent();
        lastPermissions = Permissions;
        if (tray.Quiet && !userTurn) Manual();
    }

    void EndLocalIntent()
    {
        if (Mood.Active(now) is not (Atmosphere.Work or Atmosphere.StayNear or Atmosphere.SelfPlay) &&
            director.Current?.Id != "companion_office") return;
        Mood.Clear();
        if (director.Current?.Source == ActionSource.Autonomous) director.Interrupt("结束陪伴意图");
        Actions.Cancel(pet);
    }

    public void Manual()
    {
        EndLocalIntent();
        CancelPolish();
        CancelQuestion();
        inspectUntil = 0;
        Stop();
        Actions.Cancel(pet);
        chat.CancelPlayback();
        fallbackUntil = 0;
        Mood.EndCue();
    }

    void Revoke()
    {
        Manual();
        Mood.Clear();
        listing?.Cancel();
        listing?.Dispose();
        listing = null;
        compiling?.Cancel();
        compiling?.Dispose();
        compiling = null;
        panel.Querying = panel.Compiling = false;
    }
    void Cancel()
    {
        desk?.Hide();
        Revoke();
        Status("已停止当前请求、表演与临时氛围。");
    }
    void Stop()
    {
        chat.CancelWait();
        turns.Revoke();
        request?.Cancel();
        request?.Dispose();
        request = null;
        testPending = false;
    }

    string[] Offer(bool automatic) => ActionOffer.Available(pet, Permissions, director,
        tray.Quiet || automatic, !automatic && settings.Titles, Cursor, Reading);

    Atmosphere[] Vibes(string[] actions) => CompanionMood.Options(actions, tray.Autonomous, tray.Quiet,
        director.CanAccompany(pet));

    void Start(string text, bool user = false, bool test = false, Offering? gift = null)
    {
        bool automatic = !user && !test;
        if (Blocked || !Running || !settings.Ready || PanelOpen || automatic && asking != null)
        { gift?.Dispose(); return; }
        if (automatic && !outreach.TryBegin(now, !Paused && request == null && !chat.Revealing &&
            !Actions.Locked(now) && director.Current == null, profile.Recipe.Weights.Chattiness)) return;
        if (!automatic)
        {
            Manual();
            if (director.Current?.Source == ActionSource.Autonomous) director.Interrupt("用户对话");
        }
        string brief = "";
        var s = gift?.Isolate(settings) ?? SharingPolicy.ForTurn(settings, automatic);
        string pose = gift == null ? physical() : "";
        Keepsake[] recalls = [];
        if (s.ShareState)
            pose += "。" + SharingPolicy.DescribeState(Emotion.Current, Energy, now - recentAt < 300 ? recent : null, profile.Memory);
        if (user)
        {
            outreach.Engaged(now);
            timer.Reset();
            var sent = DateTimeOffset.Now;
            if (gift == null)
            {
                recalls = bookBusy ? [] : book.Related(text, settings, Clock());
                brief = profile.Memory.Brief(sent, profile.Recipe.MemoryEnabled, profile.Recipe.DynamicMoodEnabled)
                    + Keepsakes.Context(recalls);
            }
            else inspectUntil = now + 1.25;
            Record(Interaction.Chat);
        }
        userTurn = !automatic;
        var ticket = turns.Begin(Permissions, automatic);
        var source = request = new(TimeSpan.FromSeconds(RequestSeconds));
        var token = source.Token;
        ChatLine[] history = automatic || gift != null ? [] : memory.Snapshot(s.Capacity);
        var offered = gift == null ? Offer(automatic) :
            Offer(true).Where(a => ActionCatalog.Lookup(a)?.Gift == true).ToArray();
        Atmosphere[] vibes = user && gift == null ? Vibes(offered) : [];
        nint active = lastExternal;
        bool vision = s.Vision && !panel.Open;
        started = now;
        // Respect the same no-history boundary for offerings and recalled private facts.
        bool reviewable = gift == null && recalls.Length == 0;
        if (user && gift == null) chat.WaitForReply(SharingPolicy.Confidential(text, s.Key) ? "" : text, reviewable);
        TraceTurn("准备", "开始");
        if (test) Status("正在观察桌面…");
        bool Current() => request == source && now >= started &&
            turns.Current(ticket, Permissions, Running, Blocked || PanelOpen || pet.Dragging, Paused);
        void Failed(Exception ex)
        {
            if (!Current()) { if (request == source) Stop(); return; }
            if (token.IsCancellationRequested || now - started >= RequestSeconds) ex = new OperationCanceledException();
            TraceTurn("接收", ex switch
            {
                OperationCanceledException => "超时", HttpRequestException => "网络",
                PrivateContentException => "隐私拦截", _ => "格式"
            });
            Status(Failure(ex));
            if (gift != null) chat.ShowNotice(Failure(ex), "投喂提示");
            else if (user) chat.ShowNotice(ex switch
            {
                OperationCanceledException => "让你久等啦，晚点再聊聊好吗？",
                HttpRequestException => "刚才没连上，过一会儿再聊吧。",
                PrivateContentException => "好像有私密信息，先替你挡住啦。",
                _ => "刚才那句回话没传好，再试试吧。"
            }, "本地提示");
            if (!automatic) fallbackUntil = now + 1.3;
            Stop();
        }
        // Surface a timeout even when the transport ignores cancellation. Stop invalidates the
        // request before queued callbacks run, so replacement or revocation stays silent.
        token.Register(() => pending.Enqueue(() => Failed(new OperationCanceledException())));
        _ = Task.Run(async () =>
        {
            byte[]? frame = null;
            try
            {
                token.ThrowIfCancellationRequested();
                if (SharingPolicy.Confidential(text, s.Key) || SharingPolicy.Confidential(brief, s.Key) ||
                    gift == null && SharingPolicy.Confidential(s.Personas[s.Selected].ForApi(), s.Key)) throw new PrivateContentException();
                bool capture = vision && client.AcceptsImages(s);
                (Perception Desktop, byte[]? Jpeg) observation = s.Titles || capture
                    ? observe(pose, active, capture, token) : (new(DateTime.Now, pose, "", 0, [], false), null);
                frame = observation.Jpeg;
                token.ThrowIfCancellationRequested();
                var seen = SharingPolicy.Filter(observation.Desktop, s);
                if (gift != null)
                {
                    frame = gift.Jpeg;
                    if (frame != null && !client.AcceptsImages(s)) throw new PictureUnavailableException();
                    await Task.Delay(700, token).ConfigureAwait(false);
                }
                else if (seen.Private || !capture)
                {
                    if (frame != null) Array.Clear(frame);
                    frame = null;
                }
                if (seen.Active == 0) offered = offered.Where(n => ActionCatalog.Lookup(n)?.Requires.HasFlag(Requirement.Titles) == false).ToArray();
                seen = seen with { Offered = offered, Vibes = vibes };
                // SSE is consumed off thread. Never publish a partial protocol to the UI.
                var reply = await client.Complete(s, seen, history, text, frame, _ => { }, token, brief).ConfigureAwait(false);
                if (gift != null) reply = reply with { Cue = ResponseCue.None, Vibe = Atmosphere.None };
                token.ThrowIfCancellationRequested();
                if (SharingPolicy.Confidential(reply.Text, s.Key)) throw new PrivateContentException();
                bool image = frame != null && client.AcceptsImages(s);
                pending.Enqueue(() =>
                {
                    if (!Current()) { if (request == source) Stop(); return; }
                    if (token.IsCancellationRequested || now - started >= RequestSeconds) { Failed(new OperationCanceledException()); return; }
                    var available = Offer(automatic);
                    var denied = reply.Actions.FirstOrDefault(a => !ActionOffer.Accepts(a, offered) ||
                        !ActionOffer.Accepts(a, available) || ActionCatalog.Lookup(a.Name)!.Requires.HasFlag(Requirement.Titles) &&
                        (seen.Resolve(a) is not { } w || !pet.HasWindow(w.Handle, w.Pid)));
                    bool valid = !reply.ActionsDiscarded && reply.Actions.Length <= CompanionActions.MaxSteps && denied == null &&
                        ActionOffer.ValidOrder(reply.Actions, pet.Mode) && CompanionMood.Accepts(reply, vibes, Vibes(available), Focused);
                    if (valid && reply.Vibe == Atmosphere.Work)
                        valid = director.StartCompanionOffice(now, pet, Random.Shared);
                    if (!valid)
                    {
                        var id = denied?.Name;
                        director.Reject(id != null && (CompanionCommand.Allowed(id) || id is "push_window" or "tug_cursor") ?
                            id : "unknown", ActionSource.Model, ActionResult.Denied, "动作不可用或超限");
                        reply = new(reply.Text, []) { ActionsDiscarded = true };
                    }
                    TraceTurn("校验", reply.ActionsDiscarded ? "动作丢弃" : reply.Silent ? "静默" : "通过");
                    if (reply.ActionsDiscarded && reply.Silent)
                    {
                        if (user) chat.ShowNotice("这个有点难呀，换个小花样好不好？", gift == null ? "本地提示" : "投喂提示");
                        Stop();
                        return;
                    }
                    chat.Receive(reply.Text, automatic, reviewable);
                    if (!automatic && gift == null && recalls.Length == 0) memory.Commit(s.Capacity, user ? text : null, reply);
                    if (recalls.Length > 0) RecordRecall(recalls);
                    if (gift != null && reply.Silent) Status("投喂完成，模型选择保持安静。");
                    if (automatic && !reply.Silent) outreach.Delivered(now);
                    if (!reply.ActionsDiscarded) Mood.Respond(reply, now, user, Emotion);
                    // A proximity request uses the existing single, permission-checked local destination.
                    CompanionCommand[] steps = reply.Vibe == Atmosphere.StayNear ? [new("come_near")] : reply.Actions;
                    if (steps.Length > 0)
                    {
                        automaticActions = automatic;
                        Actions.Enqueue(steps, seen, now);
                    }
                    if (test)
                    {
                        var mode = seen.Private ? "隐私保护，已使用文字" : image ? "图片" : "文字";
                        Status($"观察完成（{mode}）" + (reply.Silent ? "，选择安静陪伴。" : "。"));
                    }
                    Stop();
                });
            }
            catch (Exception ex) { pending.Enqueue(() => Failed(ex)); }
            finally { if (frame != null) Array.Clear(frame); gift?.Dispose(); }
        });
    }
    void OnEvent(CompanionEvent e)
    {
        if (e is VisibilityChanged show)
        {
            sampler.Break();
            hidden = !show.Visible;
            if (hidden)
            {
                desk?.Hide();
                Revoke();
                chat.Clear(forgetHistory: false);
            }
            return;
        }
        if (e is ActionEnded { Id: "companion_office" } deskEnd && deskEnd.Run == director.Owner)
            Mood.Clear();
        if (hidden) return;
        if (e is Touched touch)
        {
            outreach.Engaged(now);
            Record(touch.Gesture switch
            {
                Gesture.Petting => Interaction.Pat, Gesture.Shake => Interaction.Shake, _ => Interaction.Click
            });
        }
        if (!Running) return;
        if (e is Touched { Gesture: Gesture.Poke } && !PanelOpen) chat.Invite();
        if (e is InteractionFinished result && settings.Reactions && !Paused && request == null)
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
    public void Pump()
    {
        for (int i = 0; i < 128 && pending.TryDequeue(out var action); i++) action();
    }
    public void Tick(double time, float dt, SafetySample sample)
    {
        now = time;
        input = sample;
        if (input.Escape || input.Blocked) chat.CloseHistory();
        if (tray.Quiet || !tray.Autonomous || pet.Dragging) EndLocalIntent();
        if (platform.TakeDrop() is { } files && tray.InteractionEnabled) Dropped(files);
        if (Running && (settings.Titles || settings.Vision) && sample.Foreground != lastExternal &&
            platform.IsExternal(sample.Foreground)) lastExternal = sample.Foreground;
        bool afterFocus = outreach.Update(now, Quiet || Focused);
        if ((input.Escape || input.Blocked) && (request != null || listing != null || compiling != null ||
            testPending || Actions.Locked(now) || chat.Revealing || Mood.Active(now) != Atmosphere.None)) Revoke();
        if (Blocked) desk?.Hide();
        if (request != null && (!userTurn && Paused || pet.Dragging || PanelOpen)) Manual();
        if (Paused) chat.SilenceAutomatic();
        if (Paused && automaticActions) { Actions.Cancel(pet); automaticActions = false; }
        Pump();
        TickJournal();
        TickQuestion();
        if (!Running) return;
        if (testPending && time >= testAt)
        {
            testPending = false;
            Start("请观察现在的桌面，主动说一句应景的话。", test: true);
        }
        bool due = timer.Due(dt, settings.Minutes, Paused || request != null, profile.Recipe.Weights.Chattiness);
        if (settings.Minutes > 0 && (afterFocus || due))
            Start("定时观察。适合关心时简短说一句，其他时间输出 [SILENT]。");
    }
    public void Place(float dt, DesktopRect work, DesktopRect bounds, float headX) =>
        chat.Update(dt, settings, work, bounds, headX, input.JustPressed, DisplayServer.MouseGetPosition(), input.Escape || input.Blocked);

    public void Dispose()
    {
        disposed = true;
        CloseSharing();
        events.Received -= OnEvent;
        tray.SettingsRequested -= Open;
        tray.ChatRequested -= Invite;
        tray.VolumeRequested -= OpenSound;
        tray.MuteRequested -= ToggleMute;
        tray.CancelRequested -= Cancel;
        tray.Changed -= PermissionsChanged;
        Revoke();
        client.Dispose();
    }
}

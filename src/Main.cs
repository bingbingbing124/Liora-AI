using System;
using System.IO;
using System.Linq;
using DesktopPet.Character;
using DesktopPet.Behavior;
using DesktopPet.Core.Events;
using DesktopPet.Core;
using DesktopPet.World;
using DesktopPet.Platform;
using DesktopPet.Platform.Windows;
using Godot;
using Point = System.Numerics.Vector2;

namespace DesktopPet;

public partial class Main : Node3D
{
    IDesktopPlatformBridge? platform;
    TrayController? tray;
    AppSettings settings = null!;
    CharacterAnimator animation = null!;
    PassthroughController hull = null!;
    PetMotion body = null!;
    Camera3D camera = null!;
    SubViewport? supersample;
    Node3D pivot = null!;
    TouchClassifier touch = new();
    DesktopSnapshot? snapshot;
    DesktopColliders colliders = null!;
    PhantomOccluderManager phantom = null!;
    readonly DisplayScale scale = new();
    CoordinateMapper mapper;
    string? statePath;
    GripHit pressedGrip;
    DesktopAction? pendingAction;
    double actionAt;
    bool hidden, windowsEnabled = true;
    float dpi = 1, baseScale;
    Point windowOrigin, desktopCenter;
    double hullDelta;
    bool headless, ready, smoke, springProbe, calibrationProbe, runtimeProbe;
    Point startLift;
    int frame;
    bool swung, landed;
    Vector2I expectedSize;

    public override void _Ready()
    {
        try { Initialize(); }
        catch (Exception e) { GD.PushError(e.ToString()); GetTree().Quit(1); }
    }
    void Initialize()
    {
        var args = OS.GetCmdlineUserArgs();
        bool inspect = args.Contains("--inspect-rig");
        headless = DisplayServer.GetName() == "headless";
        m3Probe = args.Contains("--smoke-m3");
        frameProbe = args.Contains("--smoke-edges");
        runtimeProbe = OS.HasFeature("editor") && args.Contains("--smoke-runtime");
        dailyProbe = runtimeProbe && args.Contains("--test-daily-idle") && !args.Contains("--smoke-ai");
        retryProbe = runtimeProbe && args.Contains("--test-retry");
        lifeProbe = runtimeProbe && args.Contains("--test-life");
        m4Probe = args.Contains("--smoke-m4");
        if (OS.HasFeature("editor") && !headless)
            deskTest = new[] { "gallery", "soak", "baseline", "cycles" }.FirstOrDefault(x => args.Contains("--desk-" + x));
        gazeProbe = OS.HasFeature("editor") && !headless && args.Contains("--gaze-gallery");
        m3Probe |= deskTest != null || gazeProbe;
        galleryProbe = args.Contains("--pose-gallery");
        dailyGallery = galleryProbe && OS.HasFeature("editor") && args.Contains("--daily-preview");
        baselineGallery = dailyGallery && args.Contains("--baseline");
        scaleProbe = m4Probe && args.Contains("--test-150");
        actionProbe = args.Contains("--smoke-actions");
        emotionProbe = OS.HasFeature("editor") && args.Contains("--smoke-emotion");
        m3Probe |= frameProbe || m4Probe || galleryProbe || actionProbe || emotionProbe;
        springProbe = args.Contains("--smoke-springs");
        calibrationProbe = args.Contains("--smoke-calibration");
        smoke = calibrationProbe || springProbe || args.Contains("--smoke");
        string? probe = args.FirstOrDefault(a => a.StartsWith("--smoke-desktop=", StringComparison.Ordinal));
        if (probe != null) probeHandle = (nint)long.Parse(probe.Split('=')[1]);
        var fixture = args.FirstOrDefault(a => a.StartsWith("--smoke-push=", StringComparison.Ordinal));
        if (fixture != null && OS.HasFeature("editor") && !headless) pushFixture = (nint)long.Parse(fixture.Split('=')[1]);
        ConfigureStoryProbe(args);
        m3Probe |= storyProbe;
        string root = ProjectSettings.GlobalizePath("res://");
        var (profile, options, dump) = OS.HasFeature("editor")
            ? RigInspector.Scan(root, inspect ? s => GD.Print(s) : null)
            : PackedRig.Scan(inspect);
        if (inspect) { GetTree().Quit(); return; }
        settings = options;
        if (!smoke && probeHandle == 0 && pushFixture == 0 && !headless && !m3Probe && !runtimeProbe)
        {
            statePath = ProjectSettings.GlobalizePath("user://pet_state.json");
            try { state = PetState.Load(statePath); scale.Restore(state.UserScale); }
            catch (Exception ex) { statePath = null; GD.PushWarning($"State unavailable: {ex.Message}"); }
        }
        brain = new(state.PersonalitySeed, state.Personality);
        dailyActivity = new(dailyProbe ? 306 : state.PersonalitySeed);
        windowsEnabled = state.WindowsEnabled;
        events.SubscriberError += e => GD.PushWarning(e.Message);
        var bounds = Bounds.Union(dump.Meshes.Select(m => m.LocalBounds));
        var min = new Vector3(bounds.Min[0], bounds.Min[1], bounds.Min[2]);
        var max = new Vector3(bounds.Max[0], bounds.Max[1], bounds.Max[2]);
        float height = max.Y - min.Y;
        float aspect = (max.X - min.X) / height;
        if (height <= 0 || settings.ViewportSize < 128 || settings.CharacterHeight <= 0 ||
            settings.CharacterHeight * MathF.Sqrt(1 + aspect * aspect) + 16 > settings.ViewportSize ||
            settings.DetachThreshold <= 0 || settings.Gravity <= 0 || settings.MaxThrowSpeed <= 0 || settings.Restitution is < 0 or >= 1 || settings.Stiffness <= 0 || settings.Damping <= 0)
            throw new InvalidDataException("Check app_settings.json: invalid physics or insufficient viewport padding for rotation");
        var window = GetWindow();
        window.TransparentBg = true;
        if (!headless)
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Use --headless for GLB inspection outside Windows.");
            window.Transparent = true;
            window.Unfocusable = true;
            var bridge = new Win32DwmBridge(window, settings.ViewportSize * scale.Applied);
            platform = bridge;
            dpi = platform.DpiScale;
            snapshot = platform.PollDesktop(Time.GetTicksUsec() / 1e6);
            GD.Print($"Desktop: hooks={bridge.HookCount}, monitors={snapshot.Monitors.Length}, windows={snapshot.Windows.Length}, taskbars={snapshot.Windows.Count(w => w.Bar != BarEdge.None)}, fullscreen={snapshot.Fullscreen}");
        }
        else window.Size = new(settings.ViewportSize, settings.ViewportSize);
        mapper = new(settings.ViewportSize, settings.CharacterHeight, height, dpi, scale.Applied);
        body = new(settings, aspect, new(1920, 1040), m3Probe ? () => .1f : null);
        body.PixelScale = dpi;
        body.Resize(scale.Applied);
        colliders = new(this);
        if (m3Probe) snapshot = M3Desktop();
        if (probeHandle != 0 && headless) snapshot = SimulatedDesktop(0);
        if (snapshot != null) { RebuildDesktop(snapshot); body.RestorePosition(state.Position); }
        pivot = new Node3D { Name = "PetPivot" };
        AddChild(pivot);
        var model = GD.Load<PackedScene>("res://" + profile.Asset)?.Instantiate<Node3D>() ?? throw new InvalidDataException("Run godot --headless --import --quit first.");
        pivot.AddChild(model);
        model.RotationDegrees = new(0, profile.YawDegrees, 0);
        model.Position = -(model.Basis * new Vector3((min.X + max.X) / 2, (min.Y + max.Y) / 2, 0));
        var skeleton = model.FindChildren("*", "Skeleton3D", true, false).OfType<Skeleton3D>().First();
        camera = new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal,
            Size = mapper.CameraSize,
            Position = new(0, 0, 800),
            Far = 1800,
            Current = true
        };
        AddChild(camera);
        var style = profile.Asset == "assets/character/Liora_R12_Pet.glb" ? settings.Liora : null;
        if (!headless && style is { Enabled: true, Supersample: true }) EnableSupersampling(window);
        AddChild(new DirectionalLight3D { RotationDegrees = new(-25, 25, 0), LightEnergy = 1.1f });
        baseScale = mapper.PixelsPerMeter;
        pivot.Scale = Vector3.One * baseScale; // Uniform calibration only. Never animate the mesh scale.
        var samples = SkinHull.Read(OS.HasFeature("editor") ? File.OpenRead(Path.Combine(root, profile.Asset)) : PackedRig.Model());
        animation = new(model, skeleton, profile, height, min.Y, samples, emotionProbe || storyProbe || dailyGallery || deskTest != null || gazeProbe ? 306 : null);
        director = new(events, animation.ClipLength, animation.ReadyFor,
            () => animation.CanUseDesk && !scale.Due(Time.GetTicksUsec() / 1e6));
        traceActions = args.Contains("--trace-actions");
        events.Received += ObserveExecution;
        body.SetArmLengths(animation.ArmLengths * (settings.CharacterHeight / height));
        phantom = new(this, model, camera, style);
        hull = new(samples, skeleton, camera, dpi, profile);
        // Outside this signal Godot restores the pre-modifier skeleton. Both
        // picking and the Win32 polygon must use the actual rendered pose.
        skeleton.SkeletonUpdated += UpdateHull;
        if (platform != null)
        {
            tray = new TrayController { Visible = false };
            AddChild(tray);
            tray.Setup(platform, Recall, ChooseTravel, ArmAction, Preview,
                item => !hidden && !touch.Pressed && animation.ReadyFor(item) && item.Fits(body, prepareStand: true) && director.Available(item),
                director.Available, value => { ManualChoice(); scale.Request(value, 0); }, state);
            tray.DeskRequested += DeskRequest;
            tray.Changed += PreferencesChanged;
            if (Live && !runtimeProbe) StartCompanion();
#if DEBUG
            if (Live && runtimeProbe && args.Contains("--smoke-ai")) StartAiProbe();
#endif
        }
        PositionPet();
        animation.Advance(0, Vector2.Zero, Vector2.Zero, body);
        hull.Update(0, platform, 0, [], 0);
        animation.Schedule(0, desktopCenter);
        expectedSize = window.Size;
        SetHidden(Live && (snapshot?.Fullscreen == true || platform?.Locked == true), true);
        if (Live) SaveState();
        if (Live) StartEmotion(args.Contains("--trace-emotion"));
        ready = true;
        GD.Print($"{profile.Asset}: {skeleton.GetBoneCount()} bones, {dump.Animations.Length} clips; {window.Size} @ {dpi}x; {hull.Polygon.Length} hull points; transparent={window.Transparent && window.TransparentBg}");
    }

    void EnableSupersampling(Window window)
    {
        supersample = new SubViewport
        {
            Name = "PetRender", Size = window.Size * 2, TransparentBg = true,
            Msaa3D = Viewport.Msaa.Msaa8X,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always
        };
        AddChild(supersample);
        // Share the scene and lens, keeping projection and picking in native window pixels.
        RenderingServer.ViewportAttachCamera(supersample.GetViewportRid(), camera.GetCameraRid());
        window.Disable3D = true;
        var display = new TextureRect
        {
            Name = "PetDisplay", Texture = supersample.GetTexture(),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, MouseFilter = Control.MouseFilterEnum.Ignore,
            TextureFilter = CanvasItem.TextureFilterEnum.Linear,
            Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.PremultAlpha }
        };
        AddChild(display);
        display.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
    }

    void RebuildDesktop(DesktopSnapshot desktop)
    {
        bool recover = Live && ready && DisplaysChanged(snapshot!, desktop);
        bool held = body.Dragging || touch.Pressed;
        var saved = recover && !held ? body.SavePosition() ?? state.Position : null;
        snapshot = desktop;
        windowsEnabled = tray?.WindowsEnabled ?? state.WindowsEnabled;
        var world = DesktopTopologyBuilder.Build(desktop, dpi, windowsEnabled && !smoke);
        body.SetDesktop(world);
        colliders.Rebuild(world);
        if (recover && !held)
        {
            ManualChoice();
            touch = new();
            body.RestorePosition(saved);
        }
    }
    void SetHidden(bool value, bool initial = false)
    {
        if (!initial && hidden == value) return;
        hidden = value;
        if (hidden)
        {
            attention.Clear();
            animation.ResetLook();
            seenForeground = 0;
            director.Interrupt("隐藏");
        }
        if (hidden && Live)
        {
            pendingAction = null;
            recallPending = false;
            interactions.Reset();
            CancelPlay();
            platform!.StopTug();
            SaveState();
        }
        events.Publish(new VisibilityChanged(!value));
        platform?.Show(!value);
        RenderingServer.RenderLoopEnabled = !value || ai?.PanelOpen == true;
        if (value) scheduler.Evaluate(0, true, false, false, default);
        Engine.MaxFps = value ? 5 : 60;
    }
    void Recall()
    {
        if (body.Dragging || touch.Pressed) { recallPending = true; return; }
        recallPending = false;
        ManualChoice();
        touch = new();
        body.Recall();
        PositionPet();
    }
    void ArmAction(DesktopAction action)
    {
        if (touch.Pressed || body.Dragging || hidden) return;
        ManualChoice();
        pendingAction = action;
        waitReason = refusal = "";
        if (action >= DesktopAction.Latch && body.PeekHandle != 0) body.Choose(Travel.Stand);
        actionAt = Time.GetTicksUsec() / 1e6 + (action is DesktopAction.Taskbar or DesktopAction.Peek ? 0 : 2);
    }
    // Quick tests (Latch and later) stay armed for this long after the countdown.
    const double ActionWindow = 3;
    string waitReason = "";
    void Act(double now, Point cursor)
    {
        if (pendingAction is not { } action || touch.Pressed) return;
        if (action == DesktopAction.Tug && input.JustPressed && now > actionAt - 1.8)
        {
            DropAction(action, "mouse button pressed during countdown");
            return;
        }
        if (now < actionAt) return;
        if (retryProbe && action == DesktopAction.Latch && now < actionAt + .25)
            input = input with { Typing = true };
        if (action == DesktopAction.Tug && input.Button) { DropAction(action, "mouse button held at trigger time"); return; }
        bool retry = action >= DesktopAction.Latch;
        if (now > actionAt + ActionWindow)
        {
            pendingAction = null;
            director.Reject(TrayId(action), ActionSource.Tray, ActionResult.TimedOut, "等待超时");
            Unavailable(action, waitReason.Length > 0 ? waitReason : "pet never settled");
            return;
        }
        if (action != DesktopAction.Peek && body.PeekHandle != 0)
        {
            body.Choose(Travel.Stand);
            return;
        }
        if (action is not (DesktopAction.Peek or DesktopAction.Tug) && (body.Recovery > 0 || !body.Grounded))
        {
            if (retry)
            {
                refusal = "角色还在移动或落地缓冲";
                NoteWait(action, "pet not settled: " + body.ResizeBlocker);
            }
            return;
        }
        pendingAction = null;
        refusal = refusalDetail = "";
        refusalFinal = false;
        bool started = StartTrayAction(action, cursor, now);
        if (started)
        {
            if (waitReason.Length > 0) GD.Print($"Action {action} started after waiting");
            waitReason = "";
            if (tray != null) tray.Tooltip = "Liora · DesktopPet";
            return;
        }
        string detail = refusalDetail.Length > 0 ? refusalDetail : "check support, visible ledge and headroom";
        // A held key, a pointer micro-movement read as typing or a landing
        // spring is momentary. Keep trying until the window closes instead of
        // discarding the request on the first refused frame.
        if (retry && !refusalFinal)
        {
            pendingAction = action;
            NoteWait(action, detail);
            return;
        }
        Unavailable(action, detail);
    }
    bool DispatchTray(DesktopAction action, Point cursor) => action switch
        {
            DesktopAction.Window => body.GoTo(cursor),
            DesktopAction.Taskbar => body.GoTo(body.Center, true),
            DesktopAction.Chase => body.ChasePointer(cursor, desktopCenter.Y - animation.Head.Y),
            DesktopAction.Peek => body.TogglePeek(),
            _ => Perform(ActionCatalog.TrayItem(action).Intent, cursor, false)
        };
    void NoteWait(DesktopAction action, string detail)
    {
        if (detail == waitReason) return;
        waitReason = detail;
        GD.Print($"Action {action} waiting");
    }
    void DropAction(DesktopAction action, string why)
    {
        pendingAction = null;
        director.Reject(TrayId(action), ActionSource.Tray, ActionResult.Interrupted, "倒计时取消");
        waitReason = "";
        GD.Print($"Action {action} cancelled: {why}");
        if (tray != null) tray.Tooltip = why == "Esc" ? "Liora · 已取消：按下了 Esc" : "Liora · 已取消：倒计时内按下了鼠标键";
    }
    void Unavailable(DesktopAction action, string detail)
    {
        waitReason = "";
        GD.Print($"Unavailable action {action}");
        if (tray != null) tray.Tooltip = refusal.Length > 0 ? "Liora · " + refusal : action switch
        {
            DesktopAction.Push => "Liora · 请选边框露出的普通窗口，松开按键后重试",
            DesktopAction.Latch or DesktopAction.Tug => "Liora · 请松开按键，在屏幕中上部重试",
            _ => "Liora · 请检查可见边缘和站立空间"
        };
    }
    void CommitScale(double now)
    {
        if (director.Desk != null && scale.Due(now)) director.Interrupt("调整大小");
        if (!scale.Due(now) || !scale.Commit(now, !touch.Pressed && body.SettleForScale())) return;
        float ratio = scale.Applied / mapper.UserScale;
        mapper = mapper with { UserScale = scale.Applied };
        body.Resize(scale.Applied);
        baseScale = mapper.PixelsPerMeter;
        pivot.Scale = Vector3.One * baseScale;
        animation.Rescale(ratio);
        camera.Size = mapper.CameraSize;
        expectedSize = new(mapper.PhysicalSize, mapper.PhysicalSize);
        if (GetWindow().Size != expectedSize) GetWindow().Size = expectedSize;
        if (supersample != null) supersample.Size = expectedSize * 2;
        hullDelta = 1.0 / 30;
        PositionPet();
        tray?.ShowScale(scale.Applied);
        SaveState();
    }
    void PositionPet()
    {
        float lean = director.Desk == null ? body.Lean : 0;
        pivot.Rotation = new(0, 0, -body.Angle + lean);
        float leg = body.HalfHeight - animation.SeatOffset;
        var center = body.Center + new Point(-leg * MathF.Sin(lean), body.HalfHeight - leg * MathF.Cos(lean));
        if (!DesktopRecovery.Writable(center * dpi)) return;
        var origin = mapper.Origin(center);
        if (!DesktopRecovery.Writable(origin)) return;
        windowOrigin = origin;
        // Win32 rounds the host origin to whole physical pixels. Use its
        // actual projection centre for edge IK so the toe meets the same
        // pixel column as the depth quad, even on a fractional-DPI monitor.
        desktopCenter = body.MaskHandle == 0 && !body.Engaged && !body.Resting && body.Mode != Travel.Sit ? center : mapper.ViewCenter(windowOrigin);
        colliders.CenterOn(desktopCenter);
        float z = phantom.Place(snapshot, body.MaskHandle, windowOrigin, mapper, body.PlaneOffset);
        platform?.Move(windowOrigin);
        var residual = body.Play == PlayPhase.Hang ? mapper.Residual(center, windowOrigin) : Point.Zero;
        // Screen Y points down. IK uses the actual integer view centre and
        // already sees this offset in the rig, so never add it a second time.
        pivot.Position = new(residual.X, -residual.Y, z);
    }
    void UpdateHull()
    {
        // Side/rear review cameras are outside the desktop picking projection.
        if (hidden || dailyView != 0) return;
        if (m4Probe) MeasureM4();
        phantom.Contact(animation.Palms);
        hull.Desk = director.Desk == null ? null : animation.Furniture;
        hull.DeskMoving = director.Desk?.Beat is DeskBeat.Unpack or DeskBeat.Pack or DeskBeat.Draw or DeskBeat.Write or DeskBeat.Tea or DeskBeat.Phone;
        hull.Update(hullDelta, platform, (body.Tumbling || body.Inversion > 0 ? 23 : body.Dragging || body.Climbing || body.Flapping ? 9 : 0) * dpi * scale.Applied,
            phantom.Planes, phantom.FrontDepth, body.Climbing ? body.Facing : 0, body.Peeking && body.PeekGrip > .8f);
        hullDelta = 0;
    }
    void InputFrame(double now, Point cursor, Vector2 fromHead)
    {
        if (platform == null) return;
        while (platform.TryRead(out var e))
        {
            var p = e.Position / dpi;
            if (e.Cancel || !tray!.InteractionEnabled)
            {
                if (body.Dragging) body.Release(p, e.Time);
                touch = new();
                continue;
            }
            if (e.Zoom != 0)
            {
                if (hull.Contains(e.Position - windowOrigin)) scale.Wheel(e.Zoom, e.Time);
                continue;
            }
            if (e.Down)
            {
                if (!hull.Contains(e.Position - windowOrigin)) continue;
                bool deskGrab = director.Desk != null;
                ai?.NotePress();
                ai?.Manual();
                director.Interrupt("用户接管");
                CancelPlay();
                body.Wake();
                brain.Interacted();
                manualUntil = now + 6;
                pressedGrip = deskGrab ? default : animation.Pick(p);
                touch.Press(p, e.Time);
                pendingAction = null;
            }
            else
            {
                if (!touch.Pressed) continue;
                AnimateTouch(p, e.Time, false);
                if (body.Dragging)
                {
                    body.Release(p, e.Time);
                    ai?.NoteRelease();
                }
                else if (body.Peeking) body.Duck();
                React(touch.Release(p, e.Time));
            }
        }
        if (!tray!.InteractionEnabled)
        {
            if (body.Dragging) body.CancelGrab();
            if (touch.Pressed) touch = new();
            return;
        }
        var local = cursor * dpi - windowOrigin;
        bool over = MathF.Abs(fromHead.X) < body.HalfHeight * .4f && fromHead.Y >= -body.HalfHeight * .3f &&
            fromHead.Y < body.HalfHeight * .84f && hull.Contains(local);
        AnimateTouch(cursor, now, over);
        React(touch.Poll(now));
    }
    void AnimateTouch(Point point, double time, bool over)
    {
        React(touch.Move(point, time, over));
        if (touch.Dragging && !body.Dragging)
        {
            director.Interrupt("用户抓取");
            body.Grab(touch.Start, touch.StartedAt, pressedGrip);
            if (body.Dragging) ai?.RecordGrab();
        }
        if (body.Dragging) body.Drag(point, time);
    }
    public override void _Process(double delta)
    {
        if (!ready) return;
        try
        {
            double now = Time.GetTicksUsec() / 1e6;
            if (platform != null && !m3Probe)
            {
                var desktop = runtimeProbe && (ai != null || lifeProbe) ? snapshot! : platform.PollDesktop(now);
                if (snapshot != desktop || windowsEnabled != tray!.WindowsEnabled) RebuildDesktop(desktop);
                SetHidden(Live && (tray!.Hidden || desktop.Fullscreen || platform.Locked));
            }
            float dt = smoke || probeHandle != 0 || m3Probe ? 1f / 60 : (float)Math.Min(delta, .1);
            if (Live) UpdateEmotion(now);
            if (hidden)
            {
                ai?.Pump();
                if (ai?.PanelOpen == true) Engine.MaxFps = 30;
                if (body.Dragging) body.CancelGrab();
                if (touch.Pressed) touch = new();
                CheckDesktop(now);
                while (platform!.TryRead(out _)) { }
                return;
            }
            var cursor = new Point(1500, 800);
            if (Live)
            {
                input = platform!.SampleInput(now, out var physical);
                cursor = physical / dpi;
            }
            if (runtimeProbe)
            {
                cursor = body.Lower + new Point(210, 45);
                input = default;
                if (lifeProbe) DriveLifeProbe(now);
                SetMeta("life_ticks", brain.Ticks);
                SetMeta("life_play", body.Play.ToString());
                SetMeta("life_sleep", body.DeepSleep);
                SetMeta("life_habit", body.Habit.ToString());
            }
            var head = camera.UnprojectPosition(animation.Head) / dpi;
            var offset = cursor - windowOrigin / dpi;
            var fromHead = new Vector2(offset.X, offset.Y) - head;
            if (Live)
            {
                if (!runtimeProbe) focusBuffer.Sample(now, input.Typing, input.Button || input.Idle < .12f);
                if (Quiet) SilenceAutonomy();
            }
            if (gazeProbe) { now = frame / 60d; DriveGaze(now, ref cursor, ref fromHead); }
            else if (deskTest != null) { now = frame / 60d; DriveDesk(now, ref fromHead); }
            else if (storyProbe) { now = frame / 60d; DriveStory(now); }
            else if (pushFixture != 0) DrivePushFixture(now);
            else if (emotionProbe) DriveEmotion();
            else if (actionProbe) DriveActions();
            else if (dailyGallery) { now = frame / 60d; DriveDaily(); }
            else if (galleryProbe) DriveGallery();
            else if (m4Probe) DriveM4();
            else if (frameProbe) DriveEdges();
            else if (m3Probe) DriveM3();
            else if (probeHandle != 0) DriveProbe();
            else if (smoke) DriveSmoke();
            else if (!runtimeProbe) InputFrame(now, cursor, fromHead);

            if (recallPending && !touch.Pressed && !body.Dragging) Recall();
            if (Live && input.Escape)
            {
                director.Interrupt("Esc");
                if (pendingAction is { } armed) DropAction(armed, "Esc");
            }
            Act(now, cursor);
            TickCompanion(now, dt, cursor);
            if (Live) Think(now, dt, cursor, fromHead);
            if (!m3Probe) body.TrackPointer(cursor, desktopCenter.Y - animation.Head.Y);
            CommitScale(now);
            body.Step(dt);
            if (Live) CheckDesktop(now);
            if (Live) AfterStep(now);
            interactions.AfterMotion(body, events);
            // Pause oral performances while speaking. Safety and the existing deadline still apply.
            bool yieldMouth = director.Sample is { Clip.Prop.Lip: not null } &&
                (Live ? ai?.Speaking == true : animation.Expression is { Speaking: true });
            bool pointerEnabled = tray?.InteractionEnabled == true && !input.Blocked && !input.Escape;
            bool nearDesk = director.Desk?.InRange(pointerEnabled, fromHead.Length(), body.HalfHeight) == true;
            director.Advance(now, yieldMouth ? 0 : dt, body, nearDesk, ai?.Speaking == true);
            animation.SetDesk(director.Desk);
            if (director.Desk is { } desk)
            {
                camera.Rotation = new(-.115f * desk.Blend, .94f * desk.Blend, 0);
                camera.Position = camera.Basis.Z * 800 + (camera.Basis.X * .14f - Vector3.Up * .10f) * (body.HalfHeight * desk.Blend);
            }
            animation.PerformancePose = director.Sample;
            if (Live || gazeProbe) Express(now, cursor, fromHead, pointerEnabled);
            else if (storyProbe) animation.Expression = director.Story?.Cue(emotion.Current);
            animation.Advance(dt, Live && !pointerEnabled ? default : fromHead, new(cursor.X, cursor.Y), body);
            PositionPet();
            hullDelta += dt;
            animation.Schedule(dt, desktopCenter);
            if (Live) ScheduleFrame(now);
            PlaceCompanion(dt);
            tray?.ShowTravel(body.Mode);
            if (gazeProbe) CheckGaze();
            else if (deskTest != null) CheckDesk();
            else if (storyProbe) CheckStory();
            else if (emotionProbe) CheckEmotion();
            else if (actionProbe) CheckActions();
            else if (dailyGallery) CheckDaily();
            else if (galleryProbe) CheckGallery();
            else if (m4Probe) CheckM4();
            else if (frameProbe) CheckEdges();
            else if (m3Probe) CheckM3();
            else if (probeHandle != 0) CheckProbe();
            else if (smoke) CheckSmoke(head);
        }
        catch (Exception e) { platform?.StopTug(); ready = false; GD.PushError(e.ToString()); GetTree().Quit(1); }
    }
    void DriveSmoke()
    {
        // Scripted input in work-area units. Never synthesize OS mouse events.
        double now = frame / 60.0;
        if (calibrationProbe)
        {
            if (frame == 1200) body.Mode = Travel.Sit;
            if (frame == 2400) body.Mode = Travel.Stand;
            return;
        }
        if (springProbe)
        {
            if (frame == 20)
            {
                startLift = body.Center - new Point(0, 60);
                body.Grab(startLift, now);
            }
            if (frame is >= 20 and <= 226)
            {
                float t = Math.Clamp((frame - 20) / 40f, 0, 1);
                float shake = frame is > 130 and < 190 ? MathF.Sin((frame - 130) * MathF.Tau / 30) * 100 : 0;
                var point = startLift + new Point(-250 * t + shake, -330 * t);
                body.Drag(point, now);
                if (frame == 226) body.Release(point, now);
            }
            return;
        }
        if (frame == 10) React(Gesture.Poke);
        if (frame == 90) touch.Press(body.Center - new Point(0, 60), now);
        if (frame is > 90 and <= 108)
        {
            float t = (frame - 90) / 18f;
            var point = touch.Start - new Point(300 * t * t, 180 * t);
            AnimateTouch(point, now, true);
            if (frame == 108)
            {
                body.Release(point, now);
                touch.Release(point, now);
            }
        }
    }
    void CheckSmoke(Vector2 head)
    {
        if (GetWindow().Size != expectedSize) throw new InvalidOperationException("Viewport changed during smoke test");
        swung |= body.Dragging && MathF.Abs(body.Angle) > .01f;
        if (!pivot.Scale.IsEqualApprox(Vector3.One * baseScale)) throw new InvalidOperationException("Rig scale changed");
        landed |= body.LandingCompression > .025f && animation.PelvisDrop > .01f;
        if (calibrationProbe)
        {
            if (++frame >= 2470) GetTree().Quit();
            return;
        }
        if (++frame == 90 && !springProbe)
        {
            var poly = hull.Polygon;
            GD.Print($"Smoke: clip={director.Sample?.Clip.Clip ?? animation.Playing}, hull X={poly.Min(p => p.X):F1}..{poly.Max(p => p.X):F1}, Y={poly.Min(p => p.Y):F1}..{poly.Max(p => p.Y):F1}, head={head}");
            bool ok = poly.Length >= 3 && poly.All(p => p.IsFinite() && p.X >= 0 && p.Y >= 0 && p.X <= GetWindow().Size.X && p.Y <= GetWindow().Size.Y) && animation.SmokeReactionActive;
            if (!ok) throw new InvalidOperationException("Clip or hull smoke check failed");
        }
        if (frame == (springProbe ? 335 : 270))
        {
            GD.Print($"Smoke: size={expectedSize}, swing={swung}, kneeAbsorption={landed}, grounded={body.Grounded}");
            GetTree().Quit(swung && landed && body.Grounded ? 0 : 1);
        }
    }
    public override void _ExitTree()
    {
        platform?.StopTug();
        director?.Interrupt("退出");
        ai?.Dispose();
        if (ready) SaveEmotion(true);
        if (ready) SaveState();
        platform?.Dispose();
    }
}

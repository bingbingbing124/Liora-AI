# AGENTS.md — Liora 桌宠工程约定

## 当前版本与开发顺序

- 默认用中文协作。以 v0.2.0（`5688730`）为兼容基线。先读 [PROGRESS.md](PROGRESS.md) 的最新交接和 [v0.3.0 开发方案](docs/v0.3.0/README.md)，再核对当前代码、工作区及用户本轮授权。旧版外部 SPEC、投喂卡和 `CODEX_PROMPTS/` 仅供历史参考。
- v0.3.0 按阶段 0–7 逐段开展。每次只执行用户授权的阶段。每阶段记录改动、验证证据、未测项、回退方式和下一步，汇报后等待用户确认。仅整理文档不触发构建、导入、运行或下一阶段。
- 维持离线生活能力。保留现有可选 AI 聊天、配置、人设和手写纸条。模型只提议角色行为，本地复核可用动作、目标、有效期与授权。模型不能直接写鼠标、推真实窗口或指定任意坐标、句柄、文件及系统命令。用户输入与安全中止优先。
- 新增隐私能力须明确授权。测试使用隔离数据和模拟服务，保护真实存档、密钥和已发布文件。禁止把敏感内容写入日志或测试证据。修改产品边界、现有隐私设置含义或旧功能前先说明影响。未经用户要求不提交、不发布。
- 下文保留 M1–M4 的工程约束。当前工具链为 Godot 4.7.2 .NET、.NET 8、GL Compatibility。用实际源码和 [验收计划](docs/v0.3.0/验收计划.md) 核对现状，旧里程碑描述不能充当实测结果。

You are a Principal 3D Engine & Windows Systems Architect working inside this repository. We are building an original, production-grade 3D Desktop Pet application for Windows 10/11 using **Godot 4.3+ (.NET 8 / C#)** with native Win32/DWM P/Invoke integration.

## 1. Asset Context & Hard Constraints

1. **True Non-VRM Custom 3D GLB Asset**:
   - Our character is an original rigged 3D `.glb` model with custom skeletal hierarchy, textures/materials, and skeletal animations stored under `assets/character/`.
   - **NEVER assume VRM Humanoid bone conventions, Unity Humanoid Avatar mappings, or Live2D/2D sprites.**
   - All skeletal references (root, spine/chest, neck/head, left/right eyes, jaw/blink morph targets or bones, tail/ears, and 2-bone/FABRIK limb IK chains for hands/paws and feet) MUST be data-driven through `config/rig_profile.json`.
   - Include an automatic startup/CLI rig inspector (`src/Character/RigInspector.cs`) that scans any `.glb` in `assets/character/`, dumps every bone path, rest-pose forward axis, mesh AABB, morph target track, and animation clip name/duration to `config/rig_dump.json`, and generates a sensible default `config/rig_profile.json` if one does not exist yet.
2. **Current Product Scope**:
   - Prioritize **lifelike physical presence, 3-layer HFSM animation blending, skeletal micro-motions, IK limb contact, and deep real-desktop window/taskbar physics & 2.5D depth occlusion**.
   - Extend the existing optional chat and settings in `src/Companion/` and the client in `src/Core/Ai/` within the approved phase. Reuse `ICompanionEventBus` (`src/Core/Events/ICompanionEventBus.cs`) for local interaction outcomes. Keep rendering and physics independent of network access. Speech recognition and heavy background servers remain out of scope.
3. **Fixed-Size Sliding Viewport (CRITICAL DWM Rule)**:
   - **NEVER dynamically resize the OS window width/height mid-jump, mid-drag, or mid-animation** (resizing a transparent Direct3D/OpenGL swapchain under Windows DWM causes buffer recreation stutter and flicker).
   - Keep a **fixed-size compact transparent OS window** (default `420x420` logical pixels scaled by monitor DPI, configurable in `config/app_settings.json` with generous padding for drag swing and jump squash).
   - Move the pet across the desktop by translating the OS window's `(X, Y)` screen coordinates via `SetWindowPos(..., SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE)` at 60 Hz, and transform external desktop window/taskbar rectangles into the pet window's local 3D camera space (`localRect = desktopRect - petWindowOrigin`).
4. **Strict Clean-Room MIT Hygiene**:
   - Write 100% original MIT-compatible code. Never copy source code from GPL, AGPL, or unlicensed repositories.
5. **Testable Pure-C# Core**:
   - Decouple pure math, Z-order interval subtraction, 2.5D coordinate projection, trajectory solving, 3-layer HFSM state arbitration, and Utility AI scoring from `Godot.Node` where possible so `dotnet test` can verify core logic deterministically in milliseconds without launching a GUI window.

## 2. Four-Layer Codebase Architecture

Organize all C# source files under `src/` and xUnit tests under `tests/`:

### Layer 1: Platform Bridge (`src/Platform/`)
Isolate all OS-specific calls behind `IDesktopPlatformBridge` so 90% of the engine remains cross-platform (future macOS/Linux):
- **Win32 Non-Activating Transparent Window (`Windows/Win32WindowStylist.cs`)**:
  - Configure Godot for per-pixel transparent background, borderless, and always-on-top (`GL Compatibility` or `Forward+` verified alpha output).
  - Apply Win32 extended styles `WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE` to the Godot HWND and handle `WM_MOUSEACTIVATE -> MA_NOACTIVATE` if needed so clicking, petting, or dragging the character **never steals keyboard/window focus** from the user's active IDE, browser, or document, and hides the window from `Alt+Tab` and taskbar buttons.
- **Zero-Readback Polygon Click-Through (`PassthroughController.cs`)**:
  - Project active skeletal capsules / mesh bounding hull vertices into 2D viewport coordinates at 30 Hz (with a small 6px margin) and call `DisplayServer.WindowSetMousePassthrough(polygon)`.
  - Transparent pixels outside the character hull pass mouse clicks directly to underlying software with **zero `glReadPixels` GPU-to-CPU stall**. Remember: only visible (unoccluded) body parts should remain inside the interactive polygon when hiding behind a window!
- **Event-Driven Desktop Topology (`Windows/Win32DwmBridge.cs`)**:
  - Register `SetWinEventHook` (`WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS`) for `EVENT_OBJECT_LOCATIONCHANGE`, `EVENT_SYSTEM_FOREGROUND`, `EVENT_OBJECT_REORDER`, `EVENT_SYSTEM_MINIMIZESTART`, `EVENT_SYSTEM_MINIMIZEEND`, `EVENT_OBJECT_DESTROY`, and `EVENT_OBJECT_HIDE`.
  - Pair hooks with a lightweight 3 Hz `EnumWindows` reconciliation pass so custom-drawn windows never drift out of sync.
- **Exact DWM Visible Bounds & Ghost Filtering**:
  - **NEVER use raw `GetWindowRect` for physics surfaces** (on Windows 10/11 it includes ~7px*DPI invisible resize borders that make characters hover in mid-air). Always read `DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, ...)`.
  - Read `DWMWA_WINDOW_CORNER_PREFERENCE` to assign accurate corner radii (`8px * dpiScale` for standard Win11 floating windows, `0px` for maximized/square windows).
  - Filter out every invalid or ghost window: `DWMWA_CLOAKED != 0` (suspended UWP apps like Settings/Calculator), `IsIconic(hwnd)`, `!IsWindowVisible(hwnd)`, `WS_EX_TRANSPARENT`, tiny transient popups (`< 120x60 px`), `Progman` / `WorkerW` desktop wallpaper hosts, and our own process HWND.
- **Multi-Monitor Per-Monitor DPI v2 & Taskbars**:
  - Enable `PerMonitorV2` DPI awareness and unify all desktop geometry in **Virtual Screen physical pixel coordinates** (`SM_XVIRTUALSCREEN`, `SM_YVIRTUALSCREEN`, `SM_CXVIRTUALSCREEN`, `SM_CYVIRTUALSCREEN`).
  - Track all monitors (`EnumDisplayMonitors` + `GetMonitorInfoW`) and locate primary (`Shell_TrayWnd`) and secondary (`Shell_SecondaryTrayWnd`) taskbars (bottom, top, left, right, and auto-hide slide offsets) via `SHAppBarMessage(ABM_GETTASKBARPOS)` and window rects.
- **Smart Fullscreen Game Auto-Hide**:
  - Combine `SHQueryUserNotificationState` (`QUNS_RUNNING_D3D_FULL_SCREEN` / `QUNS_PRESENTATION_MODE`) with foreground window bounds comparison against its monitor's `rcMonitor`, explicitly excluding normal maximized windows (`WS_MAXIMIZE` that only fill `rcWork` or retain a title bar). When a true fullscreen game runs, hide the pet and throttle rendering to `0 FPS` (zero process injection, 100% anti-cheat safe).
- **System Tray & Boot (`TrayController.cs`)**:
  - Use Godot 4 `StatusIndicator` (or Win32 `Shell_NotifyIconW`) providing: Show/Hide, Recall to Primary Taskbar, Toggle Window Interaction, Performance Mode (`Auto / 60 FPS / Power Saver`), Launch on Windows Startup (Registry `HKCU\...\Run` shortcut toggle), and Quit.

### Layer 2: 2.5D World Topology & Phantom Depth Occlusion (`src/World/`)
- **Pixel-to-Meter 2.5D Calibration (`CoordinateMapper.cs`)**:
  - Use an orthographic camera (or narrow-FOV perspective camera with exact plane calibration) mapping `PixelsPerMeter` to the character's configured screen height.
  - Sort tracked visible windows front-to-back by Z-order (`k = 0, 1, 2, ...`) and assign virtual depth planes `Z_k = -k * 0.8f` (with taskbar assigned its true Z-order layer).
- **Z-Order Interval Subtraction (`IntervalSubtractor.cs` & `DesktopTopologyBuilder.cs`)**:
  - For each window `W_i`:
    - Subtract horizontal intervals of all higher Z-order windows `W_j (j < i)` covering `W_i.Top` so **only truly visible, unoccluded top edge segments** become `WalkableLedge` platforms.
    - Subtract vertical intervals of all higher Z-order windows `W_j (j < i)` covering `W_i.Left` and `W_i.Right` so **only exposed vertical borders** become `ClimbableWall` segments.
  - Build a dynamic `PlatformNavGraph` that solves collision-free parabolic jump trajectories (`v0_x, v0_y`) between reachable ledges under gravity `g`.
- **Collision Layer Isolation**:
  - Put desktop window/taskbar physics colliders on **Physics Layer 2** and character mouse-picking hitboxes on **Physics Layer 1** so invisible window colliders never block mouse raycasts.
- **2.5D Phantom Window Occluder & Behind-Window Peeking (`shaders/phantom_occluder.gdshader` & `PhantomOccluderManager.cs`)**:
  - To let the 3D character hide behind any software window `W_k` and peek out its side or top **while gripping the front of the window frame with its front paws/hands**—without ever dropping OS Topmost status:
    1. Position the character root behind `W_k`'s depth plane (`Z_pet = Z_k - 0.25f`).
    2. Convert every foreground window `W_j (j <= k)` that overlaps our `420x420` pet window into local camera coordinates and update a pooled `MeshInstance3D` quad at `Z = Z_j`.
    3. In `phantom_occluder.gdshader`: set `render_priority = -10` and `depth_draw_always`; compute a 2D Rounded-Box SDF using the window's pixel dimensions and Win11 corner radius `r`, calling `discard;` outside the rounded corners (`sdf > 0.0`); inside the window, write depth to the Depth Buffer while outputting `ALPHA = 0.0` (transparent background) so any character geometry at `Z < Z_j` fails the depth test and becomes 100% transparent, revealing the real desktop window underneath!
    4. Position the character's gripping front paws/hands IK targets slightly in front of the window plane (`Z_paw = Z_k + 0.12f`) so they pass the depth test and render crisply in front of the real window border, and render a subtle soft Contact AO shadow (`rgba(0, 0, 0, 0.22)`) on the phantom quad strictly within a small radius beneath front-side limbs.
    5. Apply the same depth plane rule to the Windows taskbar so the pet can lean on the taskbar with front paws in front and hind legs/lower torso occluded behind the taskbar when configured.
    6. Exclude clipped behind-window mesh regions from the 2D mouse-passthrough polygon so clicking inside the obscuring software window passes straight through to that app, while clicking the peeking head or front gripping paws triggers pet reactions!

### Layer 3: Character Animation, IK & Physics (`src/Character/`)
- **3-Layer HFSM + Bone Arbitration (`ThreeLayerHfsm.cs`)**:
  - **Base Layer**: Idle variations, Walk, Run, SitRest, LieSleep, ClimbVerticalEdge, LedgeGrab, PeekBehindWindow, ParabolicJump, LandRecovery. Smooth cross-fades via `AnimationTree`.
  - **Overlay Layer (Additive Procedural Life)**: Continuous subtle sinusoidal chest/spine breathing, slow micro weight-shifting, randomized natural blinking (morph target or eyelid bone), ear/tail/secondary-bone follow-through inertia, and dual-stage cursor tracking (`LookAtModifier3D` eyes track cursor faster/wider than damped head/neck rotation, with natural attention timeouts so it doesn't stare robotically forever).
  - **Physics / Interaction Override Layer**:
    - *Pendulum Drag*: Grabbing the pet suspends it from the cursor grab offset with damped 2D angular pendulum swing driven by cursor acceleration.
    - *Velocity Throw & Bounce*: Track a rolling 100ms cursor position buffer on release to compute throw velocity (clamped to safe max speed), entering airborne ballistic motion with gravity, screen/window edge restitution bounce, floor friction, high-speed `FacePlant` tumble, and spring-damped landing squash-and-stretch (`stiffness = 140`, `damping = 12`).
    - *Touch Classifier*: Distinguish single-click poke, double-click special action, slow gentle cursor stroking across head/back (`Petting` happy reaction), and rapid erratic shaking.
- **Full X/Y Window Anchor & Loss-of-Support Gravity (`WindowAnchorController.cs`)**:
  - When standing, sitting, sleeping, climbing, or peeking on `anchor_hwnd`, store normalized horizontal/vertical anchor coordinates.
  - On `EVENT_OBJECT_LOCATIONCHANGE`, translate the pet smoothly in **both X and Y** alongside the dragged/resized window and feed window acceleration into procedural body lean.
  - If the user shakes the window violently (`|v_window| > detachThreshold`), minimizes it, or closes it (`DESTROY` / `HIDE`), immediately detach `anchor_hwnd`, inherit `v_window` as initial velocity, play a brief surprised reaction, and fall naturally under gravity onto the next visible window ledge or taskbar below.
- **Non-VRM Limb Contact IK (`LimbIkController.cs`)**:
  - Configure Godot 4 `SkeletonModifier3D` / Two-Bone IK (or FABRIK for multi-joint limbs) from `config/rig_profile.json`.
  - Cast short local rays against `WalkableLedge` and `ClimbableWall` planes so feet plant flush on window title bars without floating or clipping, and hands/paws lock onto window edges during climbing and behind-window peeking.

### Layer 4: Autonomous Utility AI & Frame Scheduler (`src/Behavior/`)
- **Deterministic Utility Brain (`UtilityBrain.cs`, evaluated at 10 Hz)**:
  - Seed an 8-dimensional personality profile (Curiosity, EnergyDecay, Playfulness, Shyness, ClimberAffinity, NapPreference, CursorInterest, Mischief) saved persistently in `user://pet_state.json`.
  - Score candidate behaviors dynamically without an LLM: patrol taskbar, hop onto newly focused coding/browser window, climb vertical window border, duck behind a background window and peek out when cursor moves nearby, sit and dangle legs over a title bar, or curl up to sleep after prolonged user inactivity.
- **Dynamic 4-Tier Frame Rate Scheduler (`DynamicFrameScheduler.cs`)**:
  - `60 FPS`: Active locomotion, climbing, jumping, dragging, throwing, or active window dragging.
  - `24 FPS`: Stationary idle breathing and occasional glance/blink.
  - `10 FPS`: Deep sleep state.
  - `0 FPS`: Hidden (tray hide, screen lock, or fullscreen game auto-hide).

## 3. v0.3.0 交付与 M1–M4 回归范围

每个编码阶段运行 `dotnet build`、`dotnet test` 和 `godot --headless --import --quit`。没有全局 Godot 命令时使用 `.\tools\Godot\godot.cmd`。按改动补充相关探针及 Windows 实测，注明失败和未验证项。以下旧里程碑均纳入回归范围。

- **Milestone 1**: Asset rig scan (`RigInspector` -> `config/rig_profile.json`), Godot `.csproj` & `project.godot` transparent non-activating fixed `420x420` window, polygon click-through, system tray, 3-layer HFSM + `AnimationTree`, procedural breathing/blinking/cursor `LookAt`, pendulum drag, 100ms velocity throw/bounce, and spring-squash landing on the primary taskbar floor.
- **Milestone 2**: `Win32DwmBridge` (`SetWinEventHook` + 3 Hz reconciliation + `DWMWA_EXTENDED_FRAME_BOUNDS` + `DWMWA_CLOAKED` filter + `PerMonitorV2` multi-monitor & taskbar detection + smart fullscreen game auto-hide), xUnit-tested `IntervalSubtractor`, visible window top walking/sitting, vertical window-edge climbing, full X/Y window-drag anchor follow, and window-close/shake gravity fall.
- **Milestone 3**: `phantom_occluder.gdshader` (Win11 rounded-corner SDF + depth cutout + front-paw Contact AO shadow), `PhantomOccluderManager`, behind-window peeking with front-paw border gripping, taskbar front/back depth occlusion, Two-Bone/FABRIK limb contact IK, and `PlatformNavGraph` parabolic jumping across windows.
- **Milestone 4**: 10 Hz `UtilityBrain` autonomous personality & drives, `DynamicFrameScheduler` (`60/24/10/0 FPS`), persistent state/multi-monitor position recovery, `ICompanionEventBus` extension hook, and one-command Windows standalone release packaging script (`scripts/export_windows.ps1`).

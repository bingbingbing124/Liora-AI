using System;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using DesktopPet.Core;
using DesktopPet.World;
using DisplayServer = Godot.DisplayServer;
using Vector2 = System.Numerics.Vector2;

namespace DesktopPet.Platform.Windows;

public sealed partial class Win32DwmBridge
{
    const uint SWP_NOSIZE = 1, SWP_NOZORDER = 4, SWP_NOACTIVATE = 16, SWP_ASYNCWINDOWPOS = 0x4000;
    volatile bool unavailable, game, coveredDisplay;
    long lastInputPoll;
    volatile TugSession? tug;
    uint previousInput;
    Vector2 previousCursor;
    double quietUntil;
    bool firstInput = true;
    bool cursorValid = true, quietInput, modifierHeld, foregroundBusy;
    public string SafetyReport => $"sessionLocked={host.Locked} noInputDesktop={unavailable} gameWindow={game} " +
        $"fullscreen={snapshot?.Fullscreen} cursorOk={cursorValid} inputWithoutCursorMove={quietInput} " +
        $"modifierHeld={modifierHeld} foregroundCaptureOrMenu={foregroundBusy}";
    public bool Locked => host.Locked || unavailable;
    public bool HoldReleased => tug is { Cancelled: true };
    public bool DraggingCursor => tug is { Cancelled: false };
    public Vector2 HoldVelocity => tug?.Velocity ?? default;
    public DesktopWindow? ReadPushTarget(nint handle) => ReadWindow(handle);
    public void PassThrough(bool enabled) => DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.MousePassthrough, enabled);

    static bool GameClass(string name) => name is "UnityWndClass" or "UnrealWindow" or "Valve001" or "GLFW30" or
        "SDL_app" or "SDL3_app" or "LWJGL" or "Godot" or "GodotEngine" || name.StartsWith("UnrealWindow", StringComparison.Ordinal);
    static string ClassOf(nint h)
    {
        var name = new StringBuilder(256);
        return GetClassNameW(h, name, name.Capacity) > 0 ? name.ToString() : "";
    }

    void CheckDesktopSafety()
    {
        nint desk = OpenInputDesktop(0, false, 1);
        unavailable = desk == 0;
        if (desk != 0) CloseDesktop(desk);
        // Include minimized game windows. A class is a veto, never proof of safety.
        bool found = false;
        EnumWindows((h, _) =>
        {
            if (GetWindowThreadProcessId(h, out uint owner) == 0 || owner == Environment.ProcessId) return true;
            if (!GameClass(ClassOf(h))) return true;
            found = true;
            return false;
        }, 0);
        game = found;
        if (game || Locked) StopTug();
    }

    static bool Pressed(int key) => GetAsyncKeyState(key) < 0; // never consume historical low bits
    static int PrimaryButtons() => (Pressed(1) ? 1 : 0) | (Pressed(2) ? 2 : 0);
    static bool Buttons() => PrimaryButtons() != 0 || Pressed(4) || Pressed(5) || Pressed(6);
    static bool ModifierHeld() => Pressed(16) || Pressed(17) || Pressed(18) || Pressed(91) || Pressed(92);
    static bool Manipulating()
    {
        GuiInfo gui = new() { Size = Marshal.SizeOf<GuiInfo>() };
        return !GetGUIThreadInfo(0, ref gui) || gui.Capture != 0 || (gui.Flags & 0x1e) != 0;
    }
    ButtonEdges buttons;
    public SafetySample SampleInput(double now, out Vector2 position)
    {
        bool valid = GetCursorPos(out var point);
        position = valid ? point.V : previousCursor;
        var input = new LastInput { Size = 8 };
        bool hasIdle = GetLastInputInfo(ref input);
        int current = PrimaryButtons();
        bool justPressed = buttons.Sample(current);
        bool button = current != 0 || Pressed(4) || Pressed(5) || Pressed(6);
        bool esc = Pressed(27);
        if (hasIdle && !firstInput && input.Tick != previousInput && previousCursor == position &&
            !button && !DraggingCursor) quietUntil = now + 1.15;
        firstInput = false;
        previousCursor = position;
        previousInput = input.Tick;
        float idle = hasIdle ? unchecked((uint)Environment.TickCount - input.Tick) * .001f : 0;
        bool blocked = !valid || Locked || game || snapshot?.Fullscreen != false;
        cursorValid = valid;
        quietInput = now < quietUntil;
        modifierHeld = ModifierHeld();
        foregroundBusy = Manipulating();
        bool typing = quietInput || modifierHeld || foregroundBusy;
        if (blocked || justPressed || esc) StopTug();
        Volatile.Write(ref lastInputPoll, Stopwatch.GetTimestamp());
        return new(button, esc, typing, blocked, idle, GetForegroundWindow(), justPressed);
    }

    internal bool IsPushFixture(nint h) => GetWindowThreadProcessId(h, out var pid) != 0 &&
        GetPropW(h, "Liora.PushFixture") == (nint)pid;
    [DllImport("user32", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern nint GetPropW(nint hwnd, string key);

    PushPlan? sending;
    int originX, originY;
    public bool TryPush(PushPlan plan, int dx)
    {
        nint h = plan.Window.Handle;
        if (disposed || game || Locked || Buttons() || Pressed(27) || Manipulating() || Fullscreen() ||
            !plan.SafeAt(dx) || IsZoomed(h) || GetWindowThreadProcessId(h, out uint pid) == 0 ||
            pid != plan.Window.ProcessId || pid == Environment.ProcessId ||
            ReadWindow(h) is not { Pushable: true, Maximized: false, Bar: BarEdge.None } current) return false;
        var monitor = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(MonitorFromWindow(h, 0), ref monitor) || !monitor.Work.Rect.Matches(plan.Work)) return false;
        var b = current.Bounds;
        var start = plan.Window.Bounds;
        float done = b.Left - start.Left;
        if (!plan.SafeAt(done) || b.Top != start.Top || b.Bottom != start.Bottom || b.X.Length != start.X.Length ||
            done * plan.Sign > dx * plan.Sign) return false;
        // Capture the native origin ONCE, while it still corresponds to the
        // initial DWM rectangle. Never add an unacknowledged delta twice.
        WindowInfo info = new() { Size = Marshal.SizeOf<WindowInfo>() };
        if (!GetWindowInfo(h, ref info) || Buttons() || Pressed(27) || Manipulating() || IsZoomed(h)) return false;
        if (sending != plan)
        {
            if (done != 0) return false;
            originX = info.Window.L;
            originY = info.Window.T;
            sending = plan;
        }
        if (info.Window.T != originY || (info.Window.L - originX) * plan.Sign < 0 ||
            (info.Window.L - originX) * plan.Sign > dx * plan.Sign) return false;
        if (GetWindowThreadProcessId(h, out pid) == 0 || pid != plan.Window.ProcessId || Locked || game ||
            !IsWindowVisible(h) || IsIconic(h)) return false;
        return SetWindowPos(h, 0, originX + dx, originY, 0, 0,
            SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS);
    }

    public void StopTug()
    {
        if (tug is { } session) session.Cancelled = true;
    }

    sealed class TugSession(float duration, bool manual)
    {
        public readonly long Start = Stopwatch.GetTimestamp();
        public readonly double Duration = Math.Clamp(duration, 3.5f, 4.5f);
        public readonly bool Manual = manual;
        public volatile bool Cancelled;
        public Vector2 Velocity;
        public int Writes, Confirmed;
        public double LastConfirmed;
        public float Displacement;
        public string Reason = "active";
    }

    // A manual tray command works on normal desktop surfaces regardless
    // of application. Automatic tugs remain restricted to known work apps.
    bool Protected(TugSession session)
    {
        if (session != tug || session.Cancelled || Locked || game || coveredDisplay) return true;
        if (SHQueryUserNotificationState(out int state) != 0 || state is 1 or 3 or 4) return true;
        var h = GetForegroundWindow();
        if (h == 0) return true;
        string name = ClassOf(h);
        if (GetWindowThreadProcessId(h, out uint foregroundPid) == 0 || string.IsNullOrEmpty(name) ||
            foregroundPid != Environment.ProcessId && GameClass(name)) return true;
        if (name is not ("WorkerW" or "Progman" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"))
        {
            if (!session.Manual && name is not ("CabinetWClass" or "Notepad" or "MSPaintApp")) return true;
            MonitorInfo m = new() { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfoW(MonitorFromWindow(h, 0), ref m) ||
                DwmGetWindowAttribute(h, DWMWA_EXTENDED_FRAME_BOUNDS, out NativeRect frame, 16) != 0 ||
                frame.L <= m.Bounds.L && frame.T <= m.Bounds.T && frame.R >= m.Bounds.R && frame.B >= m.Bounds.B)
                return true;
        }
        return !GetClipCursor(out var clip) || clip.L != GetSystemMetrics(76) || clip.T != GetSystemMetrics(77) ||
            clip.R - clip.L != GetSystemMetrics(78) || clip.B - clip.T != GetSystemMetrics(79);
    }

    public void BeginTug(float duration, Vector2 start, Vector2 chest, TugStrength strength, bool manual)
    {
        StopTug();
        var session = new TugSession(duration, manual);
        tug = session;
        if (disposed || strength == TugStrength.VisualOnly || Locked || game || coveredDisplay)
        {
            session.Cancelled = true;
            session.Reason = "protected";
            return;
        }
        // This thread is never started for swinging. Only the render sample
        // drives the swing. A new thread starts at each genuine tug contact.
        var worker = new Thread(() => RunTug(session, start, chest, strength))
            { IsBackground = true, Name = "Liora tug" };
        worker.Start();
    }

    void RunTug(TugSession session, Vector2 origin, Vector2 chest, TugStrength strength)
    {
        nint timer = 0;
        var originalDpi = SetThreadDpiAwarenessContext(-4);
        try
        {
            if (originalDpi == 0) { session.Reason = "dpi"; return; }
            timer = CreateWaitableTimerExW(0, null, 2, 0x1f0003);
            long due = -40000;
            bool timed = timer != 0 && SetWaitableTimer(timer, ref due, 4, 0, 0, false);
            long last = session.Start;
            var edges = new ButtonEdges(PrimaryButtons());
            var model = new CursorResistance(origin, chest, strength);
            Vector2 sample = default;

            bool Abort()
            {
                if (session.Cancelled || session != tug) return true;
                if (Pressed(27) || edges.Sample(PrimaryButtons())) { session.Reason = "input"; return true; }
                if (Stopwatch.GetElapsedTime(session.Start).TotalSeconds >= session.Duration)
                { session.Reason = "timeout"; return true; }
                if (Locked || game || coveredDisplay) { session.Reason = "protected"; return true; }
                return false;
            }
            CursorWrite Commit(Vector2 target)
            {
                if (Abort() || Protected(session)) return CursorWrite.Refused;
                var dest = new NativePoint((int)target.X, (int)target.Y);
                if (MonitorFromPoint(dest, 0) == 0 || !GetCursorPos(out var latest)) return CursorWrite.Refused;
                if (latest.V != sample) return CursorWrite.Resample;
                if (Abort()) return CursorWrite.Refused;
                if (!SetCursorPos(dest.X, dest.Y) || !GetCursorPos(out var read)) return CursorWrite.Refused;
                Interlocked.Increment(ref session.Writes);
                if (read.V == target)
                {
                    Interlocked.Increment(ref session.Confirmed);
                    session.LastConfirmed = Stopwatch.GetElapsedTime(session.Start).TotalSeconds;
                    session.Displacement = Vector2.Distance(origin, read.V);
                }
                // If hardware has delivered another move, its difference
                // from dest remains visible to the next sample.
                if (read.V == sample && (target - sample).LengthSquared() >= 4)
                { session.Reason = "write denied"; return CursorWrite.Refused; }
                return CursorWrite.Applied;
            }
            while (!Abort())
            {
                if (timed) timed = WaitForSingleObject(timer, 12) == 0;
                else Thread.Sleep(3);
                if (Abort()) break;
                long stamp = Stopwatch.GetTimestamp();
                float dt = (float)Stopwatch.GetElapsedTime(last, stamp).TotalSeconds;
                double age = Stopwatch.GetElapsedTime(session.Start, stamp).TotalSeconds;
                last = stamp;
                if (dt <= 0) continue;
                // A slow frame skips this tick only. Never replay a backlog.
                if (Stopwatch.GetElapsedTime(Volatile.Read(ref lastInputPoll)).TotalMilliseconds > 80) continue;
                if (!GetCursorPos(out var raw) || Protected(session))
                { session.Reason = "protected"; break; }
                sample = raw.V;
                bool ok = model.Step(sample, dt, age, false, Commit);
                session.Velocity = model.UserVelocity;
                if (!ok)
                {
                    if (session.Reason == "active") session.Reason = "shake or input guard";
                    break;
                }
            }
        }
        catch (Exception e) { session.Reason = e.GetType().Name; }
        finally
        {
            session.Cancelled = true;
            if (timer != 0) CloseHandle(timer);
            if (originalDpi != 0) SetThreadDpiAwarenessContext(originalDpi);
        }
    }

    public string TugReport => tug is { } s
        ? $"writes={s.Writes} confirmed={s.Confirmed} shift={s.Displacement:F1}px last={s.LastConfirmed:F3}s status={s.Reason}" : "idle";
    public int ConfirmedWrites => tug?.Confirmed ?? 0;
    [DllImport("user32")] static extern nint GetShellWindow();
    [DllImport("user32")] static extern nint MonitorFromPoint(NativePoint point, uint flags);
    [StructLayout(LayoutKind.Sequential)] struct NativePoint(int x, int y)
    { public int X = x, Y = y; public readonly Vector2 V => new(X, Y); }
    [StructLayout(LayoutKind.Sequential)] struct CursorInfo { public int Size, Flags; public nint Cursor; public NativePoint Position; }
    [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint Size, Tick; }
    [StructLayout(LayoutKind.Sequential)] struct GuiInfo
    { public int Size, Flags; public nint Active, Focus, Capture, Menu, Move, Caret; public NativeRect CaretRect; }
    [StructLayout(LayoutKind.Sequential)] struct WindowInfo
    {
        public int Size; public NativeRect Window, Client;
        public uint Style, ExStyle, Status, BorderX, BorderY;
        public ushort Type, Version;
    }
    [DllImport("user32")] static extern bool GetWindowInfo(nint h, ref WindowInfo info);
    [DllImport("user32")] static extern nint GetWindow(nint h, uint cmd);
    [DllImport("user32")] static extern bool IsZoomed(nint h);
    [DllImport("user32")] static extern bool SetWindowPos(nint h, nint z, int x, int y, int w, int height, uint flags);
    [DllImport("user32")] static extern nint OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32")] static extern bool CloseDesktop(nint desk);
    [DllImport("user32")] static extern nint WindowFromPoint(NativePoint p);
    [DllImport("user32")] static extern nint GetAncestor(nint h, uint flags);
    [DllImport("user32")] static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);
    [DllImport("user32")] static extern bool GetLastInputInfo(ref LastInput info);
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] static extern bool GetClipCursor(out NativeRect clip);
    [DllImport("user32")] static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32")] static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32")] static extern bool SetCursorPos(int x, int y);
    [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern nint CreateWaitableTimerExW(nint attributes, string? name, uint flags, uint access);
    [DllImport("kernel32")] static extern bool SetWaitableTimer(nint timer, ref long due, int period, nint callback, nint arg, bool resume);
    [DllImport("kernel32")] static extern uint WaitForSingleObject(nint handle, uint timeout);
    [DllImport("kernel32")] static extern bool CloseHandle(nint handle);
}

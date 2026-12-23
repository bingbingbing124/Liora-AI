using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using DesktopPet.World;

namespace DesktopPet.Platform.Windows;

[SupportedOSPlatform("windows")]
public sealed partial class Win32DwmBridge : IDesktopPlatformBridge
{
    const uint Foreground = 3, MinimizeStart = 0x16, MinimizeEnd = 0x17,
        Destroy = 0x8001, Hide = 0x8003, Reorder = 0x8004, Location = 0x800B;
    const uint WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;
    const uint DWMWA_EXTENDED_FRAME_BOUNDS = 9, DWMWA_CLOAKED = 14, DWMWA_WINDOW_CORNER_PREFERENCE = 33, ABM_GETTASKBARPOS = 5;
    const long WS_THICKFRAME = 0x40000, WS_MAXIMIZE = 0x01000000, WS_CAPTION = 0xC00000, WS_EX_TRANSPARENT = 0x20;
    readonly Win32WindowStylist host;
    readonly nint previousContext;
    readonly WinEvent callback;
    readonly List<nint> hooks = [];
    readonly HashSet<nint> moved = [], removed = [];
    readonly Dictionary<nint, MonitorArea> screens = [];
    readonly List<DesktopWindow> windows = [];
    DesktopSnapshot? snapshot;
    bool reorder = true, disposed;
    double nextScan;
    public float DpiScale => host.DpiScale;
    public bool TryRead(out PointerEdge edge) => host.TryRead(out edge);
    public string[]? TakeDrop() => host.TakeDrop();
    public void Move(Vector2 physicalOrigin) => host.Move(physicalOrigin);
    public void Clip(VisibleRegion region) => host.Clip(region);
    public void Show(bool visible) => host.Show(visible);
    public bool StartWithWindows { get => host.StartWithWindows; set => host.StartWithWindows = value; }
    public int HookCount => hooks.Count;

    public Win32DwmBridge(Godot.Window window, float size)
    {
        // Godot already owns the process and HWND. Opt the message/geometry thread
        // into PER_MONITOR_AWARE_V2 rather than trying to reset process awareness.
        previousContext = SetThreadDpiAwarenessContext(-4);
        if (previousContext == 0) throw new Win32Exception();
        callback = OnEvent;
        try
        {
            host = new(window, size);
            foreach (uint ev in new[] { Foreground, MinimizeStart, MinimizeEnd, Destroy, Hide, Reorder, Location })
            {
                nint hook = SetWinEventHook(ev, ev, 0, callback, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
                if (hook != 0) hooks.Add(hook);
                else Godot.GD.PushWarning($"WinEvent {ev:X} unavailable; using 3 Hz reconciliation.");
            }
        }
        catch { Dispose(); throw; }
    }

    // Out-of-context events are delivered by the installing thread's message pump.
    // No DWM queries, scene calls, or enumeration inside a reentrant callback.
    void OnEvent(nint hook, uint ev, nint h, int obj, int child, uint thread, uint timestamp)
    {
        if (disposed || ev >= 0x8000 && ev != Reorder && (obj != 0 || child != 0)) return;
        switch (ev)
        {
            case Location: moved.Add(h); break;
            case Destroy: case Hide: case MinimizeStart: removed.Add(h); break;
            case MinimizeEnd: removed.Remove(h); reorder = true; break;
            default: reorder = true; break;
        }
    }

    public DesktopSnapshot PollDesktop(double now)
    {
        bool periodic = now >= nextScan;
        if (!periodic && !reorder && moved.Count == 0 && removed.Count == 0 && snapshot != null) return snapshot;
        var lost = removed.ToArray(); removed.Clear();
        var changes = moved.ToArray(); moved.Clear();
        if (periodic || reorder)
        {
            reorder = false;
            if (periodic) nextScan = now + 1.0 / 3;
            screens.Clear();
            if (!EnumDisplayMonitors(0, 0, MonitorCallback, 0) || !screens.Values.Any(m => m.Primary))
            {
                reorder = true;
                if (snapshot != null) return snapshot;
                throw new Win32Exception();
            }
            windows.Clear();
            CheckDesktopSafety();
            EnumWindows((h, _) => { if (ReadWindow(h) is { } w) windows.Add(w); return true; }, 0);
        }
        else
        {
            foreach (var h in changes)
            {
                int i = windows.FindIndex(w => w.Handle == h);
                if (i < 0) continue; // unknown children/popups reconciled at 3 Hz
                if (ReadWindow(h) is { } w) windows[i] = w;
                else windows.RemoveAt(i);
            }
        }
        // MINIMIZESTART can precede IsIconic by several compositor frames.
        foreach (var h in lost) windows.RemoveAll(w => w.Handle == h);
        var monitors = screens.Values.ToArray();
        foreach (var bar in windows)
        {
            if (bar.Bar == BarEdge.None) continue;
            for (int i = 0; i < monitors.Length; i++)
                monitors[i] = monitors[i] with { Work = DesktopPolicy.WorkWithBar(monitors[i], bar) };
        }
        int x = GetSystemMetrics(76), y = GetSystemMetrics(77);
        DesktopRect bounds = new(x, y, x + GetSystemMetrics(78), y + GetSystemMetrics(79));
        // A second monitor may be covered by another application even when
        // the foreground HWND looks safe. This veto only affects cursor writes.
        coveredDisplay = windows.Any(w => w.Bar == BarEdge.None && monitors.Any(m =>
            w.Bounds.Left <= m.Bounds.Left && w.Bounds.Top <= m.Bounds.Top &&
            w.Bounds.Right >= m.Bounds.Right && w.Bounds.Bottom >= m.Bounds.Bottom));
        if (coveredDisplay && DraggingCursor) StopTug();
        bool hidden = Fullscreen();
        if (snapshot == null || snapshot.VirtualScreen != bounds || hidden != snapshot.Fullscreen ||
            !snapshot.Windows.SequenceEqual(windows) || !snapshot.Monitors.SequenceEqual(monitors))
            snapshot = new(bounds, monitors, windows.ToArray(), hidden);
        return snapshot;
    }

    bool MonitorCallback(nint monitor, nint dc, nint rect, nint data)
    {
        MonitorInfo info = new() { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(monitor, ref info)) return true;
        float dpi = GetDpiForMonitor(monitor, 0, out uint x, out _) == 0 ? x / 96f : DpiScale;
        screens[monitor] = new(info.Bounds.Rect, info.Work.Rect, (info.Flags & 1) != 0, dpi, info.Device);
        return true;
    }

    DesktopWindow? ReadWindow(nint h)
    {
        if (!IsWindowVisible(h) || IsIconic(h) || GetWindowThreadProcessId(h, out var pid) == 0 || pid == Environment.ProcessId) return null;
        if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int ghost, 4) != 0 || ghost != 0) return null;
        var buffer = new StringBuilder(256);
        if (GetClassNameW(h, buffer, buffer.Capacity) == 0) return null;
        var name = buffer.ToString();
        if (name is "Progman" or "WorkerW" or "SHELLDLL_DefView" or "#32768" or "SysShadow" || name.Contains("tooltip", StringComparison.OrdinalIgnoreCase)) return null;
        bool bar = name is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
        if (!bar && (GetWindowLongPtrW(h, -20).ToInt64() & WS_EX_TRANSPARENT) != 0) return null;
        // Only visible DWM bounds, never the invisible sizing border.
        bool valid = DwmGetWindowAttribute(h, DWMWA_EXTENDED_FRAME_BOUNDS, out NativeRect frame, 16) == 0;
        var b = frame.Rect;
        if (bar)
        {
            AppBarData data = new() { Size = Marshal.SizeOf<AppBarData>(), Hwnd = h };
            bool primary = name == "Shell_TrayWnd" && SHAppBarMessage(ABM_GETTASKBARPOS, ref data) != 0;
            if (!valid && !primary) return null;
            if (!valid) b = data.Bounds.Rect;
            if (!screens.TryGetValue(MonitorFromWindow(h, 2), out var m)) return null;
            var screen = primary ? screens.Values.First(s => s.Primary).Bounds : m.Bounds;
            BarEdge edge = primary ? (BarEdge)(data.Edge + 1) : b.X.Length > b.Y.Length ?
                (b.Top + b.Bottom < screen.Top + screen.Bottom ? BarEdge.Top : BarEdge.Bottom) :
                (b.Left + b.Right < screen.Left + screen.Right ? BarEdge.Left : BarEdge.Right);
            // A sliding bar may extend onto the adjacent monitor. Only its
            // intersection with its owner can reserve space or block ledges.
            var x = b.X.Clip(screen.X);
            var y = b.Y.Clip(screen.Y);
            return new(h, new(x.Start, y.Start, x.End, y.End), 0, edge);
        }
        if (!valid || b.X.Length < 120 || b.Y.Length < 60) return null;
        bool square = (GetWindowLongPtrW(h, -16).ToInt64() & WS_MAXIMIZE) != 0;
        float radius = 0;
        if (!square && DwmGetWindowAttribute(h, DWMWA_WINDOW_CORNER_PREFERENCE, out int pref, 4) == 0 && pref != 1 &&
            screens.TryGetValue(MonitorFromWindow(h, 2), out var monitor) && !b.Matches(monitor.Bounds))
            radius = (pref == 3 ? 4 : 8) * monitor.DpiScale;
        long style = GetWindowLongPtrW(h, -16);
        bool normal = ((style & WS_CAPTION) == WS_CAPTION || (style & WS_THICKFRAME) != 0) &&
            (style & 0x40000000) == 0 &&
            (GetWindowLongPtrW(h, -20).ToInt64() & 0x08000080) == 0 && GetWindow(h, 4) == 0 &&
            name is not ("#32770" or "TaskListThumbnailWnd" or "MultitaskingViewFrame" or "Windows.UI.Core.CoreWindow") &&
            h != GetShellWindow() && !GameClass(name);
        return new(h, b, radius, ProcessId: pid, Maximized: IsZoomed(h), Pushable: normal);
    }

    bool Fullscreen()
    {
        var h = GetForegroundWindow();
        int state = SHQueryUserNotificationState(out var value) == 0 ? value : 0;
        // QUNS_RUNNING_D3D_FULL_SCREEN / PRESENTATION_MODE can lack a queryable HWND.
        var active = windows.Find(w => w.Handle == h);
        if (active.Handle == 0 || active.Bar != BarEdge.None || !screens.TryGetValue(MonitorFromWindow(h, 2), out var m))
            return state is 3 or 4;
        long style = GetWindowLongPtrW(h, -16);
        return DesktopPolicy.ShouldHide(active.Bounds, m, (style & WS_MAXIMIZE) != 0, (style & WS_CAPTION) == WS_CAPTION, state == 3, state == 4);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        StopTug();
        foreach (var hook in hooks) UnhookWinEvent(hook);
        host?.Dispose();
        SetThreadDpiAwarenessContext(previousContext);
    }

    [StructLayout(LayoutKind.Sequential)] struct NativeRect { public int L, T, R, B; public DesktopRect Rect => new(L, T, R, B); }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct MonitorInfo
    {
        public int Size;
        public NativeRect Bounds, Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }
    [StructLayout(LayoutKind.Sequential)] struct AppBarData { public int Size; public nint Hwnd; public uint Message, Edge; public NativeRect Bounds; public nint Param; }
    delegate void WinEvent(nint hook, uint ev, nint h, int obj, int child, uint thread, uint time);
    delegate bool EnumWindow(nint h, nint param);
    delegate bool EnumMonitor(nint monitor, nint dc, nint rect, nint param);
    [DllImport("user32", SetLastError = true)] static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32")] static extern nint SetWinEventHook(uint min, uint max, nint module, WinEvent callback, uint pid, uint tid, uint flags);
    [DllImport("user32")] static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32")] static extern bool EnumWindows(EnumWindow callback, nint data);
    [DllImport("user32")] static extern bool EnumDisplayMonitors(nint dc, nint clip, EnumMonitor callback, nint data);
    [DllImport("user32")] static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
    [DllImport("user32")] static extern nint MonitorFromWindow(nint h, uint flags);
    [DllImport("user32")] static extern int GetSystemMetrics(int metric);
    [DllImport("user32")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] static extern bool IsIconic(nint h);
    [DllImport("user32")] static extern nint GetForegroundWindow();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    [DllImport("user32", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern int GetClassNameW(nint h, StringBuilder buffer, int count);
    [DllImport("user32")] static extern nint GetWindowLongPtrW(nint h, int index);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(nint h, uint attribute, out int value, int size);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(nint h, uint attribute, out NativeRect value, int size);
    [DllImport("shell32")] static extern nuint SHAppBarMessage(uint message, ref AppBarData data);
    [DllImport("shell32")] static extern int SHQueryUserNotificationState(out int state);
    [DllImport("shcore")] static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
}

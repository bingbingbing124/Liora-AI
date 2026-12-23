using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using DesktopPet.Core.Ai;
using DesktopPet.World;

namespace DesktopPet.Platform.Windows;

public sealed partial class Win32DwmBridge
{
    [DllImport("user32", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    static extern int GetWindowTextW(nint hwnd, StringBuilder buffer, int size);

    public bool IsExternal(nint handle) => handle != 0 &&
        GetWindowThreadProcessId(handle, out uint pid) != 0 && pid != Environment.ProcessId;

    static string ProcessName(uint id)
    {
        try { using var p = Process.GetProcessById((int)id); return p.ProcessName; }
        catch { return ""; }
    }

    // Deliberately independent of the physics filter. Even a tiny credential dialog
    // or a transparent browser popup must be able to veto the entire frame.
    Perception Describe(string pose, nint previous, out bool own)
    {
        nint foreground = GetForegroundWindow();
        own = !IsExternal(foreground);
        var active = own ? previous : foreground;
        bool uncertain = own;
        GuiInfo focus = new() { Size = Marshal.SizeOf<GuiInfo>() };
        if (!GetGUIThreadInfo(0, ref focus) || focus.Active != foreground || focus.Focus == 0) uncertain = true;
        else
        {
            string control = ClassOf(focus.Focus);
            long style = GetWindowLongPtrW(focus.Focus, -16).ToInt64();
            if (control.Length == 0 || style == 0 || SharingPolicy.PasswordControl(control, style))
                uncertain = true;
        }
        List<WindowLabel> windows = [];
        var title = new StringBuilder(4096);
        bool scanned = EnumWindows((h, _) =>
        {
            if (h != active && (!IsWindowVisible(h) || IsIconic(h))) return true;
            if (GetWindowThreadProcessId(h, out var pid) == 0) { uncertain = true; return true; }
            if (pid == Environment.ProcessId)
            {
                if (h != host.Handle && h != 0 && (GetWindowLongPtrW(h, -20).ToInt64() & 0x08000000) == 0)
                    uncertain = true;
                return true;
            }
            if (h != active && DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int ghost, 4) == 0 && ghost != 0) return true;
            title.Clear();
            int n = GetWindowTextW(h, title, title.Capacity);
            if (n >= title.Capacity - 1 || n == 0 && Marshal.GetLastWin32Error() != 0) uncertain = true;
            var text = title.ToString();
            if (Perception.Sensitive(text)) { uncertain = true; return true; }
            if (h != active && (n == 0 || ClassOf(h) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")) return true;
            string process = ProcessName(pid);
            if (process.Length == 0 || Perception.Sensitive(process)) { uncertain = true; return true; }
            windows.Add(new(h, pid, text, process));
            return true;
        }, 0);
        return Perception.Describe(DateTime.Now, pose, active, windows.ToArray(),
            uncertain || !scanned || foreground != GetForegroundWindow());
    }

    // Runs on a worker. Do not enumerate the mutable DWM physics collections here.
    public (Perception Desktop, byte[]? Jpeg) Observe(string pose, nint previous, bool vision, CancellationToken ct)
    {
        nint dpi = SetThreadDpiAwarenessContext(-4);
        byte[]? frame = null;
        try
        {
            void Guard()
            {
                ct.ThrowIfCancellationRequested();
                if (Locked || disposed || SHQueryUserNotificationState(out var status) != 0 || status is 1 or 3 or 4)
                    throw new OperationCanceledException();
            }
            Guard();
            var info = Describe(pose, previous, out bool own);
            if (dpi == 0 || own || info.Private) return (info with { Private = true }, null);
            if (!vision) return (info, null);
            var monitor = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfoW(MonitorFromWindow(info.Active, 2), ref monitor)) return (info, null);
            Guard();
            try { frame = MonitorJpeg.Capture(monitor.Bounds.Rect); }
            catch { return (info, null); }
            Guard();
            var after = Describe(pose, previous, out _);
            if (after.Private || after.Active != info.Active || !after.Windows.SequenceEqual(info.Windows))
                return (after with { Private = true }, null);
            var image = frame;
            frame = null;
            return (after, image);
        }
        finally
        {
            if (frame != null) Array.Clear(frame);
            if (dpi != 0) SetThreadDpiAwarenessContext(dpi);
        }
    }
}

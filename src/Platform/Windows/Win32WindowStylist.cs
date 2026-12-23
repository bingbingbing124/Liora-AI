using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using DesktopPet.World;
using Godot;
using Vector2 = System.Numerics.Vector2;

namespace DesktopPet.Platform.Windows;

[SupportedOSPlatform("windows")]
internal sealed class Win32WindowStylist : IDisposable
{
    const int GWL_EXSTYLE = -20;
    const long WS_EX_TOPMOST = 8, WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_APPWINDOW = 0x40000;
    const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4, SWP_NOACTIVATE = 16, SWP_FRAMECHANGED = 32;
    const uint WM_MOUSEACTIVATE = 0x21, WM_LBUTTONDOWN = 0x201, WM_LBUTTONDBLCLK = 0x203, WM_LBUTTONUP = 0x202, WM_CAPTURECHANGED = 0x215;
    const int MA_NOACTIVATE = 3;
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "DesktopPet.Liora";
    readonly nint hwnd;
    internal nint Handle => hwnd;
    readonly SubclassProc handler;
    readonly Queue<PointerEdge> edges = new();
    string[]? drop;
    public string[]? TakeDrop()
    {
        var files = drop;
        drop = null;
        return files;
    }
    bool captured;
    internal volatile bool Locked;
    readonly bool listening;
    (int, int)? previous;
    public float DpiScale { get; }
    Vector2 lastCursor;
    public Vector2 Cursor
    {
        get
        {
            // A lock or secure desktop can race the notification. Never crash
            // or synthesize a jump to the origin when user32 denies access.
            if (GetCursorPos(out var p)) lastCursor = new(p.X, p.Y);
            return lastCursor;
        }
    }
    public Win32WindowStylist(Window window, float logicalSize)
    {
        hwnd = (nint)DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle);
        DpiScale = Math.Max(1, GetDpiForSystem() / 96f);
        int size = (int)MathF.Round(logicalSize * DpiScale);
        window.Size = new(size, size); // Subsequent size changes require a committed preference.
        handler = WindowProc;
        const long flags = WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
        long style = GetWindowLongPtrW(hwnd, GWL_EXSTYLE);
        SetWindowLongPtrW(hwnd, GWL_EXSTYLE, (nint)((style | flags) & ~WS_EX_APPWINDOW));
        if (!SetLayeredWindowAttributes(hwnd, 0, 255, 2) ||
            !SetWindowPos(hwnd, -1, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE | SWP_FRAMECHANGED) ||
            (GetWindowLongPtrW(hwnd, GWL_EXSTYLE).ToInt64() & flags) != flags ||
            !SetWindowSubclass(hwnd, handler, 1, 0)) throw new Win32Exception();
        listening = WTSRegisterSessionNotification(hwnd, 0);
        DragAcceptFiles(hwnd, true);
        // Some Godot builds activate their splash HWND before managed _Ready.
        // Hiding the active HWND hands focus back to Windows; never force-focus another app.
        if (GetForegroundWindow() == hwnd) ShowWindow(hwnd, 0);
    }
    public bool TryRead(out PointerEdge edge)
    {
        if (edges.TryDequeue(out edge)) return true;
        // A background HWND can lose the mouse-up outside its region. Check the
        // physical primary button only while a grab originated on this pet.
        if (!captured || GetAsyncKeyState(GetSystemMetrics(23) != 0 ? 2 : 1) < 0) return false;
        captured = false;
        ReleaseCapture();
        edge = new(false, Cursor, Time.GetTicksUsec() / 1e6);
        return true;
    }
    // Queue edges on the HWND thread. Do not drive scene methods from a native callback.
    nint WindowProc(nint h, uint msg, nint w, nint l, nuint id, nuint data)
    {
        if (msg == 0x0233) // WM_DROPFILES. Never open files or touch the scene from the window proc.
        {
            try
            {
                if (Locked || captured || drop != null) return 0;
                uint count = DragQueryFileW(w, uint.MaxValue, null, 0);
                uint length = count == 1 ? DragQueryFileW(w, 0, null, 0) : 0;
                if (length is 0 or > 32767) { drop = []; return 0; }
                var path = new System.Text.StringBuilder((int)length + 1);
                if (DragQueryFileW(w, 0, path, length + 1) == length) drop = [path.ToString()];
            }
            finally { DragFinish(w); }
            return 0;
        }
        if (msg == 0x02B1) // WM_WTSSESSION_CHANGE
        {
            if (w is 7 or 2 or 4) Locked = true;
            if (w is 8 or 1 or 3) Locked = false;
        }
        if (msg == 0x02E0) return 0; // WM_DPICHANGED: ignore suggested resize across monitors.
        if (msg == WM_MOUSEACTIVATE) return MA_NOACTIVATE;
        if (msg == 0x020A && (w & 8) != 0) // WM_MOUSEWHEEL with MK_CONTROL
        {
            var position = new Vector2((short)l, (short)(l >> 16));
            edges.Enqueue(new(false, position, Time.GetTicksUsec() / 1e6, Zoom: (short)(w >> 16) / 120f));
            return 0;
        }
        if (msg is WM_LBUTTONDOWN or WM_LBUTTONDBLCLK or WM_LBUTTONUP || msg == WM_CAPTURECHANGED && captured)
        {
            bool down = msg is WM_LBUTTONDOWN or WM_LBUTTONDBLCLK;
            // Query the event's screen point rather than the current cursor after a queued fast fling.
            uint point = GetMessagePos();
            var position = new Vector2((short)point, (short)(point >> 16));
            if (msg == WM_CAPTURECHANGED && GetCursorPos(out var p)) position = new(p.X, p.Y);
            edges.Enqueue(new(down, position, Time.GetTicksUsec() / 1e6, msg == WM_CAPTURECHANGED));
            captured = down;
            if (down) SetCapture(h);
            else if (msg == WM_LBUTTONUP) ReleaseCapture();
            if (msg != WM_CAPTURECHANGED) return 0;
        }
        return DefSubclassProc(h, msg, w, l);
    }
    public void Move(Vector2 physicalOrigin)
    {
        if (!Core.DesktopRecovery.Writable(physicalOrigin)) return;
        int x = (int)MathF.Round(physicalOrigin.X), y = (int)MathF.Round(physicalOrigin.Y);
        if (previous == (x, y)) return;
        if (!SetWindowPos(hwnd, 0, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE)) throw new Win32Exception();
        previous = (x, y);
    }
    public void Show(bool visible)
    {
        if (!visible) drop = null;
        if (!visible && captured) ReleaseCapture();
        ShowWindow(hwnd, visible ? 4 : 0); // SW_SHOWNOACTIVATE / SW_HIDE
    }
    public void Clip(VisibleRegion region)
    {
        // WINDING unions consistently oriented convex pieces without a
        // clickable bridge across disjoint hands. Windows takes ownership
        // of the HRGN on success, including an entirely empty region.
        List<Point> vertices = [];
        List<int> counts = [];
        foreach (var part in region.Pieces)
        {
            counts.Add(part.Length);
            foreach (var p in part) vertices.Add(new Point { X = (int)MathF.Round(p.X), Y = (int)MathF.Round(p.Y) });
        }
        var rgn = counts.Count == 0 ? CreateRectRgn(0, 0, 0, 0) :
            CreatePolyPolygonRgn(vertices.ToArray(), counts.ToArray(), counts.Count, 2);
        if (rgn == 0) throw new Win32Exception();
        if (SetWindowRgn(hwnd, rgn, true) == 0)
        {
            DeleteObject(rgn);
            throw new Win32Exception();
        }
    }
    public bool StartWithWindows
    {
        get { using var key = Registry.CurrentUser.OpenSubKey(RunKey); return key?.GetValue(RunName) != null; }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (!value) { key.DeleteValue(RunName, false); return; }
            string command = $"\"{OS.GetExecutablePath()}\"";
            if (OS.HasFeature("editor")) command += $" --path \"{ProjectSettings.GlobalizePath("res://").TrimEnd('/', '\\')}\"";
            key.SetValue(RunName, command);
        }
    }

    public void Dispose()
    {
        DragAcceptFiles(hwnd, false);
        if (captured) ReleaseCapture();
        if (listening) WTSUnRegisterSessionNotification(hwnd);
        RemoveWindowSubclass(hwnd, handler, 1);
    }
    [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }
    [DllImport("shell32")] static extern void DragAcceptFiles(nint window, bool accept);
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern uint DragQueryFileW(nint drop, uint index, System.Text.StringBuilder? name, uint length);
    [DllImport("shell32")] static extern void DragFinish(nint drop);
    [DllImport("gdi32", SetLastError = true)] static extern nint CreatePolyPolygonRgn(Point[] p, int[] counts, int length, int mode);
    [DllImport("gdi32", SetLastError = true)] static extern nint CreateRectRgn(int l, int t, int r, int b);
    [DllImport("gdi32")] static extern bool DeleteObject(nint obj);
    [DllImport("user32", SetLastError = true)] static extern int SetWindowRgn(nint hwnd, nint region, bool redraw);

    [DllImport("wtsapi32")] static extern bool WTSRegisterSessionNotification(nint window, uint flags);
    [DllImport("wtsapi32")] static extern bool WTSUnRegisterSessionNotification(nint window);
    delegate nint SubclassProc(nint h, uint message, nint w, nint l, nuint id, nuint data);
    [DllImport("user32", SetLastError = true)] static extern nint GetWindowLongPtrW(nint h, int index);
    [DllImport("user32", SetLastError = true)] static extern nint SetWindowLongPtrW(nint h, int index, nint style);
    [DllImport("user32", SetLastError = true)] static extern bool SetLayeredWindowAttributes(nint h, uint key, byte alpha, uint flags);
    [DllImport("user32", SetLastError = true)] static extern bool SetWindowPos(nint h, nint z, int x, int y, int width, int height, uint flags);
    [DllImport("user32")] static extern nint GetForegroundWindow();
    [DllImport("user32")] static extern bool ShowWindow(nint h, int command);
    [DllImport("user32")] static extern uint GetDpiForSystem();

    [DllImport("user32", SetLastError = true)] static extern bool GetCursorPos(out Point p);
    [DllImport("user32")] static extern uint GetMessagePos();
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] static extern int GetSystemMetrics(int index);
    [DllImport("user32")] static extern nint SetCapture(nint h);
    [DllImport("user32")] static extern bool ReleaseCapture();
    [DllImport("comctl32", SetLastError = true)] static extern bool SetWindowSubclass(nint h, SubclassProc proc, nuint id, nuint data);
    [DllImport("comctl32")] static extern bool RemoveWindowSubclass(nint h, SubclassProc proc, nuint id);
    [DllImport("comctl32")] static extern nint DefSubclassProc(nint h, uint msg, nint w, nint l);
}

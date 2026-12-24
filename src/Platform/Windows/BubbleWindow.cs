using System;
using System.Runtime.InteropServices;
using Godot;

namespace DesktopPet.Platform.Windows;

// Unfocusable Godot windows do not receive ordinary Control clicks on every
// Windows backend. Queue local pointer data here, handle UI on the Godot thread.
internal sealed class BubbleWindow
{
    readonly Callback callback;
    public Vector2I? Click { get; private set; }
    public float Wheel { get; private set; }
    public void Reset() { Click = null; Wheel = 0; }
    public BubbleWindow() => callback = Receive;
    public void Attach(Window window)
    {
        nint h = (nint)DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle, window.GetWindowId());
        long style = GetWindowLongPtrW(h, -20);
        SetWindowLongPtrW(h, -20, (nint)((style | 0x08000080) & ~0x40020L));
        SetWindowSubclass(h, callback, 12, 0);
    }
    nint Receive(nint h, uint msg, nint wp, nint lp, nuint id, nuint data)
    {
        if (msg == 0x21) return 3;
        if (msg == 0x201) return 0;
        if (msg == 0x202) { Click = new((short)lp, (short)(lp >> 16)); return 0; }
        if (msg == 0x020A) // WM_MOUSEWHEEL uses screen coordinates, including negative origins.
        {
            var point = new Vector2I((short)lp, (short)(lp >> 16));
            if (ScreenToClient(h, ref point) && GetClientRect(h, out var bounds) &&
                point.X >= 0 && point.Y >= 0 && point.X < bounds.Right && point.Y < bounds.Bottom)
            {
                Wheel += (short)(wp >> 16) / 120f;
                return 0; // Consume even at a scroll boundary.
            }
        }
        if (msg == 0x82) RemoveWindowSubclass(h, callback, id);
        return DefSubclassProc(h, msg, wp, lp);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Bounds { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] static extern bool ScreenToClient(nint hwnd, ref Vector2I point);
    [DllImport("user32")] static extern bool GetClientRect(nint hwnd, out Bounds rect);
    delegate nint Callback(nint h, uint msg, nint wp, nint lp, nuint id, nuint data);
    [DllImport("user32")] static extern nint GetWindowLongPtrW(nint h, int index);
    [DllImport("user32")] static extern nint SetWindowLongPtrW(nint h, int index, nint style);
    [DllImport("comctl32")] static extern bool SetWindowSubclass(nint h, Callback callback, nuint id, nuint data);
    [DllImport("comctl32")] static extern bool RemoveWindowSubclass(nint h, Callback callback, nuint id);
    [DllImport("comctl32")] static extern nint DefSubclassProc(nint h, uint msg, nint wp, nint lp);
}

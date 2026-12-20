using System;
using System.Runtime.InteropServices;
using Godot;

namespace DesktopPet.Platform.Windows;

// Unfocusable Godot windows do not receive ordinary Control clicks on every
// Windows backend. Capture only left-button activation on the native bubble.
internal sealed class BubbleWindow
{
    readonly Callback callback;
    public bool Clicked { get; set; }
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
        if (msg == 0x202) { Clicked = true; return 0; }
        if (msg == 0x82) RemoveWindowSubclass(h, callback, id);
        return DefSubclassProc(h, msg, wp, lp);
    }
    delegate nint Callback(nint h, uint msg, nint wp, nint lp, nuint id, nuint data);
    [DllImport("user32")] static extern nint GetWindowLongPtrW(nint h, int index);
    [DllImport("user32")] static extern nint SetWindowLongPtrW(nint h, int index, nint style);
    [DllImport("comctl32")] static extern bool SetWindowSubclass(nint h, Callback callback, nuint id, nuint data);
    [DllImport("comctl32")] static extern bool RemoveWindowSubclass(nint h, Callback callback, nuint id);
    [DllImport("comctl32")] static extern nint DefSubclassProc(nint h, uint msg, nint wp, nint lp);
}

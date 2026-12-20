using System;
using System.Runtime.InteropServices;
using DesktopPet.World;

namespace DesktopPet.Platform.Windows;

// Capture only a downscaled DIB. GDI+ encodes directly into an in-memory IStream.
internal static class MonitorJpeg
{
    public static byte[]? Capture(DesktopRect r)
    {
        int w = Math.Min(1024, (int)r.X.Length);
        int h = (int)Math.Round(r.Y.Length * w / r.X.Length);
        if (w < 1 || h is < 1 or > 4096) return null;
        nint screen = GetDC(0), dc = 0, dib = 0, old = 0;
        if (screen == 0) return null;
        try
        {
            dc = CreateCompatibleDC(screen);
            if (dc == 0) return null;
            var info = new BitmapInfo { Size = 40, Width = w, Height = -h, Planes = 1, Bits = 32 };
            dib = CreateDIBSection(dc, ref info, 0, out nint pixels, 0, 0);
            if (dib == 0) return null;
            old = SelectObject(dc, dib);
            if (old == 0) return null;
            SetStretchBltMode(dc, 4);
            SetBrushOrgEx(dc, 0, 0, 0);
            if (!StretchBlt(dc, 0, 0, w, h, screen, (int)r.Left, (int)r.Top,
                (int)r.X.Length, (int)r.Y.Length, 0x00CC0020)) return null;
            GdiFlush();
            try { return Encode(pixels, w, h); }
            finally
            {
                byte[] emptyRow = new byte[w * 4];
                for (int row = 0; row < h; row++) Marshal.Copy(emptyRow, 0, pixels + row * emptyRow.Length, emptyRow.Length);
            }
        }
        finally
        {
            if (old != 0) SelectObject(dc, old);
            if (dib != 0) DeleteObject(dib);
            if (dc != 0) DeleteDC(dc);
            ReleaseDC(0, screen);
        }
    }

    internal static byte[]? Encode(nint pixels, int w, int h)
    {
        var startup = new Startup { Version = 1 };
        if (GdiplusStartup(out var session, ref startup, 0) != 0) return null;
        nint bitmap = 0;
        try
        {
            if (GdipCreateBitmapFromScan0(w, h, w * 4, 0x22009, pixels, out bitmap) != 0) return null;
            foreach (int quality in new[] { 78, 61, 46, 32, 20, 12 })
            {
                if (CreateStreamOnHGlobal(0, true, out var stream) != 0) return null;
                try
                {
                    Guid codec = new("557cf401-1a04-11d3-9a73-0000f81ef32e");
                    var parameters = new Quality
                    {
                        Count = 1, Encoder = new("1d5be4b5-fa4a-452d-9cdd-5db35105e7eb"), Values = 1, Type = 4,
                        Value = Marshal.AllocHGlobal(4)
                    };
                    try
                    {
                        Marshal.WriteInt32(parameters.Value, quality);
                        if (GdipSaveImageToStream(bitmap, stream, ref codec, ref parameters) != 0) return null;
                    }
                    finally { Marshal.FreeHGlobal(parameters.Value); }
                    if (GetHGlobalFromStream(stream, out var handle) != 0) return null;
                    int length = checked((int)GlobalSize(handle));
                    int allocated = length;
                    nint ptr = GlobalLock(handle);
                    if (ptr == 0) return null;
                    try
                    {
                        if (length > 69120 && quality > 12) continue;
                        while (length >= 2 && (Marshal.ReadByte(ptr, length - 2) != 0xff || Marshal.ReadByte(ptr, length - 1) != 0xd9)) length--;
                        if (length < 2) return null;
                        var bytes = new byte[length];
                        Marshal.Copy(ptr, bytes, 0, length);
                        return bytes;
                    }
                    finally
                    {
                        try { Marshal.Copy(new byte[allocated], 0, ptr, allocated); }
                        finally { GlobalUnlock(handle); }
                    }
                }
                finally { Marshal.Release(stream); }
            }
            return null;
        }
        finally
        {
            if (bitmap != 0) GdipDisposeImage(bitmap);
            GdiplusShutdown(session);
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct Startup { public uint Version; public nint Callback; public int Thread, Codecs; }
    [StructLayout(LayoutKind.Sequential)] struct Quality { public int Count, Padding; public Guid Encoder; public int Values, Type; public nint Value; }
    [StructLayout(LayoutKind.Sequential)] struct BitmapInfo
    {
        public int Size, Width, Height;
        public short Planes, Bits;
        public int Compression, Bytes, X, Y, Used, Important, Color;
    }

    [DllImport("user32")] static extern nint GetDC(nint window);
    [DllImport("user32")] static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] static extern nint CreateDIBSection(nint dc, ref BitmapInfo info, int usage, out nint pixels, nint section, uint offset);
    [DllImport("gdi32")] static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32")] static extern bool DeleteObject(nint obj);
    [DllImport("gdi32")] static extern int SetStretchBltMode(nint dc, int mode);
    [DllImport("gdi32")] static extern bool SetBrushOrgEx(nint dc, int x, int y, nint old);
    [DllImport("gdi32")] static extern bool StretchBlt(nint dc, int x, int y, int w, int h, nint src, int sx, int sy, int sw, int sh, uint rop);
    [DllImport("gdi32")] static extern bool GdiFlush();
    [DllImport("gdiplus")] static extern int GdiplusStartup(out nint session, ref Startup startup, nint output);
    [DllImport("gdiplus")] static extern void GdiplusShutdown(nint session);
    [DllImport("gdiplus")] static extern int GdipCreateBitmapFromScan0(int w, int h, int stride, int format, nint scan, out nint bitmap);
    [DllImport("gdiplus")] static extern int GdipDisposeImage(nint image);
    [DllImport("gdiplus")] static extern int GdipSaveImageToStream(nint image, nint stream, ref Guid codec, ref Quality quality);
    [DllImport("ole32")] static extern int CreateStreamOnHGlobal(nint memory, bool delete, out nint stream);
    [DllImport("ole32")] static extern int GetHGlobalFromStream(nint stream, out nint memory);
    [DllImport("kernel32")] static extern nuint GlobalSize(nint memory);
    [DllImport("kernel32")] static extern nint GlobalLock(nint memory);
    [DllImport("kernel32")] static extern bool GlobalUnlock(nint memory);
}

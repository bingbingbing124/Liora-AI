using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace DesktopPet.Platform.Windows;

internal static class WindowsSecrets
{
    public static string Protect(string key) => Transform(Encoding.UTF8.GetBytes(key), true);
    public static string Unprotect(string ciphertext) => Transform(Convert.FromBase64String(ciphertext), false);

    [StructLayout(LayoutKind.Sequential)]
    struct Blob { public int Length; public nint Data; }
    static string Transform(byte[] source, bool encrypt)
    {
        var pin = GCHandle.Alloc(source, GCHandleType.Pinned);
        var input = new Blob { Length = source.Length, Data = pin.AddrOfPinnedObject() };
        Blob result = default;
        try
        {
            if (!(encrypt ? CryptProtectData(ref input, 0, 0, 0, 0, 1, out result)
                : CryptUnprotectData(ref input, 0, 0, 0, 0, 1, out result))) throw new Win32Exception();
            var bytes = new byte[result.Length];
            try
            {
                Marshal.Copy(result.Data, bytes, 0, bytes.Length);
                return encrypt ? Convert.ToBase64String(bytes) : Encoding.UTF8.GetString(bytes);
            }
            finally
            {
                Array.Clear(bytes);
                Marshal.Copy(bytes, 0, result.Data, bytes.Length);
            }
        }
        finally
        {
            if (result.Data != 0) LocalFree(result.Data);
            pin.Free();
            Array.Clear(source);
        }
    }

    [DllImport("crypt32", SetLastError = true)]
    static extern bool CryptProtectData(ref Blob data, nint description, nint entropy, nint reserved, nint prompt, uint flags, out Blob result);
    [DllImport("crypt32", SetLastError = true)]
    static extern bool CryptUnprotectData(ref Blob data, nint description, nint entropy, nint reserved, nint prompt, uint flags, out Blob result);
    [DllImport("kernel32")] static extern nint LocalFree(nint data);
}

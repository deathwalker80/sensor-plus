using System.Runtime.InteropServices;
using System.Text;

namespace SensorPlus.Core;

/// <summary>A password that must be used again, closed by Windows so that only this user of this PC can open it.</summary>
public static class Sealed
{
    public static string? Close(string text) => OperatingSystem.IsWindows() ? Work(Encoding.UTF8.GetBytes(text), true) is { } b ? Convert.ToBase64String(b) : null
        : Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

    public static string? Open(string? kept)
    {
        if (string.IsNullOrEmpty(kept))
        {
            return null;
        }
        try
        {
            byte[] b = Convert.FromBase64String(kept);
            return !OperatingSystem.IsWindows() ? Encoding.UTF8.GetString(b) : Work(b, false) is { } open ? Encoding.UTF8.GetString(open) : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static byte[]? Work(byte[] data, bool close)
    {
        const int noWindows = 1;
        GCHandle pin = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            var from = new Blob { Size = data.Length, Data = pin.AddrOfPinnedObject() };
            if (!(close ? CryptProtectData(ref from, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, noWindows, out Blob to)
                : CryptUnprotectData(ref from, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, noWindows, out to)))
            {
                return null;
            }
            var result = new byte[to.Size];
            Marshal.Copy(to.Data, result, 0, to.Size);
            LocalFree(to.Data);
            return result;
        }
        finally
        {
            pin.Free();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref Blob from, string? about, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob to);

    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref Blob from, IntPtr about, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob to);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}

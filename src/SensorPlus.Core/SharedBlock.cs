using System.ComponentModel;
using System.Runtime.InteropServices;

namespace SensorPlus.Core;

/// <summary>
/// Named shared memory of the user's session. Sensor Plus runs as administrator and Rainmeter does not: the access list says
/// it plainly (administrators and system write, the interactive user only reads).
/// </summary>
public sealed class SharedBlock : IDisposable
{
    private const uint PageReadWrite = 4;
    private const uint MapWrite = 2;
    private const uint MapRead = 4;
    private const int ErrorAlreadyExists = 183;
    private const string Access = "D:P(A;;GA;;;BA)(A;;GA;;;SY)(A;;GA;;;OW)(A;;GR;;;IU)";

    private readonly int _size;
    private readonly int _sequenceAt;
    private IntPtr _handle;
    private IntPtr _view;
    private uint _sequence;

    /// <summary>The name is in use: another program (SpeedFan itself, for its block) is already publishing it.</summary>
    public sealed class NameInUseException(string name) : IOException(name);

    /// <param name="sequenceAt">Where the sequence number is, or -1 if the layout has none.</param>
    public SharedBlock(string name, int size, int sequenceAt)
    {
        _size = size;
        _sequenceAt = sequenceAt;
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(Access, 1, out IntPtr sd, IntPtr.Zero))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        try
        {
            var sa = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), Descriptor = sd };
            _handle = CreateFileMappingW(new IntPtr(-1), ref sa, PageReadWrite, 0, (uint)size, name);
            int error = Marshal.GetLastWin32Error();
            if (_handle == IntPtr.Zero)
            {
                throw new Win32Exception(error);
            }
            if (error == ErrorAlreadyExists)
            {
                CloseHandle(_handle);
                _handle = IntPtr.Zero;
                throw new NameInUseException(name);
            }
        }
        finally
        {
            LocalFree(sd);
        }
        _view = MapViewOfFile(_handle, MapRead | MapWrite, 0, 0, (nuint)size);
        if (_view == IntPtr.Zero)
        {
            int error = Marshal.GetLastWin32Error();
            Dispose();
            throw new Win32Exception(error);
        }
    }

    public void Write(byte[] data, int length = int.MaxValue)
    {
        ObjectDisposedException.ThrowIf(_view == IntPtr.Zero, this);
        int n = Math.Min(Math.Min(data.Length, length), _size);
        if (_sequenceAt < 0)
        {
            Marshal.Copy(data, 0, _view, n);
            return;
        }
        Marshal.WriteInt32(_view, _sequenceAt, unchecked((int)++_sequence));
        Thread.MemoryBarrier();
        int after = _sequenceAt + 4;
        Marshal.Copy(data, 0, _view, _sequenceAt);
        Marshal.Copy(data, after, _view + after, n - after);
        Thread.MemoryBarrier();
        Marshal.WriteInt32(_view, _sequenceAt, unchecked((int)++_sequence));
    }

    public void Dispose()
    {
        if (_view != IntPtr.Zero)
        {
            UnmapViewOfFile(_view);
            _view = IntPtr.Zero;
        }
        if (_handle != IntPtr.Zero)
        {
            CloseHandle(_handle);
            _handle = IntPtr.Zero;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr Descriptor;
        public int Inherit;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string text, int revision, out IntPtr sd, IntPtr size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileMappingW(IntPtr file, ref SecurityAttributes sa, uint protect, uint high, uint low, string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr MapViewOfFile(IntPtr mapping, uint access, uint high, uint low, nuint size);

    [DllImport("kernel32.dll")]
    private static extern bool UnmapViewOfFile(IntPtr view);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}

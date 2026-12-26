using System.Runtime.InteropServices;

namespace SensorPlus.Core;

/// <summary>The System log of Windows, read through its own library.</summary>
public static class EventLog
{
    /// <summary>The lines that answer the question, newest first, as XML.</summary>
    public static IEnumerable<string> Read(string query)
    {
        const int channel = 1, newestFirst = 0x200, asXml = 1;
        IntPtr all = EvtQuery(IntPtr.Zero, "System", query, channel | newestFirst);
        if (all == IntPtr.Zero)
        {
            yield break;
        }
        try
        {
            var one = new IntPtr[1];
            while (EvtNext(all, 1, one, 1000, 0, out int got) && got == 1)
            {
                string? xml = null;
                try
                {
                    EvtRender(IntPtr.Zero, one[0], asXml, 0, null, out int bytes, out _);
                    var text = new char[bytes / 2 + 1];
                    if (bytes > 0 && EvtRender(IntPtr.Zero, one[0], asXml, text.Length * 2, text, out _, out _))
                    {
                        xml = new string(text).TrimEnd('\0');
                    }
                }
                finally
                {
                    EvtClose(one[0]);
                }
                if (xml != null)
                {
                    yield return xml;
                }
            }
        }
        finally
        {
            EvtClose(all);
        }
    }

    /// <summary>Windows calls when a line of this kind is written: until then nothing runs. Dispose to stop.</summary>
    public sealed class Watch : IDisposable
    {
        // kept here: Windows holds only its address
        private readonly Told _told;
        private IntPtr _handle;

        public Watch(string query, Action written)
        {
            const int fromNowOn = 1, delivered = 1;
            _told = (what, _, _) =>
            {
                if (what == delivered)
                {
                    written();
                }
                return 0;
            };
            _handle = EvtSubscribe(IntPtr.Zero, IntPtr.Zero, "System", query, IntPtr.Zero, IntPtr.Zero, _told, fromNowOn);
        }

        public bool Works => _handle != IntPtr.Zero;

        public void Dispose()
        {
            if (_handle != IntPtr.Zero)
            {
                EvtClose(_handle);
                _handle = IntPtr.Zero;
            }
            GC.KeepAlive(_told);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int Told(int what, IntPtr context, IntPtr line);

    [DllImport("wevtapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr EvtSubscribe(IntPtr session, IntPtr signal, string path, string query, IntPtr bookmark, IntPtr context, Told told, int flags);

    [DllImport("wevtapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr EvtQuery(IntPtr session, string path, string query, int flags);

    [DllImport("wevtapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EvtNext(IntPtr set, int size, [Out] IntPtr[] events, int timeout, int flags, out int returned);

    [DllImport("wevtapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EvtRender(IntPtr context, IntPtr fragment, int flags, int size, [Out] char[]? buffer, out int used, out int properties);

    [DllImport("wevtapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EvtClose(IntPtr handle);
}

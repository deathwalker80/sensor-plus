using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SensorPlus;

/// <summary>What Sensor Plus itself takes from the PC.</summary>
internal sealed class Weight
{
    private TimeSpan _cpu;
    private long _at;

    /// <summary>Share of one core since the last call, and memory in bytes. Null the first time.</summary>
    public (double Core, long Memory)? Look()
    {
        using Process me = Process.GetCurrentProcess();
        (TimeSpan before, long at) = (_cpu, _at);
        (_cpu, _at) = (me.TotalProcessorTime, Stopwatch.GetTimestamp());
        return at == 0 ? null : ((_cpu - before) / Stopwatch.GetElapsedTime(at, _at), me.PrivateMemorySize64);
    }

    /// <summary>Gives back to Windows the memory that is not in use.</summary>
    public static void Slim()
    {
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
        if (OperatingSystem.IsWindows())
        {
            SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
        }
    }

    /// <summary>
    /// On the cores and speeds that consume less, for while nobody looks at the window; and behind every other program while a game
    /// runs. Never with the fans in the hands of the program, which must not wait for its turn.
    /// </summary>
    public static void Humble(bool slow, bool behind)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        nint me = GetCurrentProcess();
        SetPriorityClass(me, behind ? 0x4000u : 0x20u);
        var state = new Throttling { Version = 1, Control = 1, State = slow ? 1u : 0u };
        SetProcessInformation(me, 4, ref state, (uint)Marshal.SizeOf<Throttling>());
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Throttling
    {
        public uint Version;
        public uint Control;
        public uint State;
    }

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(nint process, nint least, nint most);

    [DllImport("kernel32.dll")]
    private static extern bool SetPriorityClass(nint process, uint priority);

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessInformation(nint process, int what, ref Throttling state, uint size);
}

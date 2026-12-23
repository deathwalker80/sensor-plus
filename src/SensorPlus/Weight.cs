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

    /// <summary>
    /// Behind every other program, and on the cores and speeds that consume less: for while a game runs. Not with the fans in the
    /// hands of the program, which must never wait for its turn.
    /// </summary>
    public static void Humble(bool on)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        nint me = GetCurrentProcess();
        SetPriorityClass(me, on ? 0x4000u : 0x20u);
        var state = new Throttling { Version = 1, Control = 1, State = on ? 1u : 0u };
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
    private static extern bool SetPriorityClass(nint process, uint priority);

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessInformation(nint process, int what, ref Throttling state, uint size);
}

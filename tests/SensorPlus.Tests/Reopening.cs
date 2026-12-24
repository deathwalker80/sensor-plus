using System.Diagnostics;
using System.Runtime.CompilerServices;
using LibreHardwareMonitor.Hardware;

/// <summary>
/// What the program does when it finds the fan chip shut, on the library itself: a new motherboard, the rest untouched.
/// In a class of its own because the library exists only on Windows, and the other tests run everywhere.
/// </summary>
internal static class Reopening
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Run()
    {
        var c = new Computer { IsMotherboardEnabled = true, IsStorageEnabled = true, IsMemoryEnabled = true, IsCpuEnabled = true };
        c.Open();
        List<IHardware> before = c.Hardware.ToList();
        long begun = Stopwatch.GetTimestamp();
        c.IsMotherboardEnabled = false;
        bool gone = !c.Hardware.Any(Board);
        c.IsMotherboardEnabled = true;
        double ms = Stopwatch.GetElapsedTime(begun).TotalMilliseconds;
        List<IHardware> after = c.Hardware.ToList();
        bool good = before.Count(Board) == 1 && gone && after.Count(Board) == 1 && !ReferenceEquals(before.First(Board), after.First(Board))
            && after.Count == before.Count && after.Where(h => !Board(h)).All(before.Contains);
        c.Close();
        Console.WriteLine($"{(good ? "ok   " : "FAIL ")} the motherboard is opened again by itself, {after.Count - 1} other parts untouched, {ms:0} ms");
        return good ? 0 : 1;
    }

    private static bool Board(IHardware h) => h.HardwareType == HardwareType.Motherboard;
}

namespace SensorPlus.Core;

/// <summary>
/// The chip that reads the fans can be shut to programs while they run: the firmware, or another program, puts its lock back.
/// From then on every register answers 255, which looks like a reading: no fan turns, every output is at 100%, probes are at -1.
/// The library opens the lock when it starts, but for some chips (NCT6701D) it never looks at it again.
/// </summary>
public static class ShutChip
{
    /// <summary>All the sensors of one chip, as the library gives them.</summary>
    public static bool Is(IEnumerable<(SensorKind Kind, double? Value)> sensors)
    {
        List<(SensorKind Kind, double? Value)> all = sensors.ToList();
        List<double?> Of(SensorKind k) => all.Where(s => s.Kind == k).Select(s => s.Value).ToList();
        List<double?> fans = Of(SensorKind.Fan);
        List<double?> outputs = Of(SensorKind.Control);
        List<double?> probes = Of(SensorKind.Temperature);
        return fans.Count > 0 && fans.All(v => v is null or 0)
            && outputs.Count > 0 && outputs.All(v => v >= 99.9)
            && (probes.Count == 0 || probes.Contains(-1));
    }

    /// <summary>Seconds to wait before opening it again: at once the first time, then less and less often if it does not help.</summary>
    public static double Wait(int failures) => failures == 0 ? 0 : Math.Min(300, 5 * Math.Pow(2, failures - 1));
}

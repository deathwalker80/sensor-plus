namespace SensorPlus.Core;

/// <summary>What the history of the last days teaches: which fans never stop, and which probes are not probes.</summary>
public static class Habits
{
    public static readonly TimeSpan Days = TimeSpan.FromDays(3);

    /// <summary>Recorded minutes needed before judging: eight hours with the PC on.</summary>
    public const int Enough = 480;

    /// <summary>
    /// A fan that has turned for eight hours in a row without ever stopping should not stop: alarm at half of the slowest it went. A fan
    /// that stops by itself when the PC is cool never gets one. Null: nothing to propose.
    /// </summary>
    public static double? Low(IReadOnlyList<HistoryPoint> minutes)
    {
        if (minutes.Count < Enough)
        {
            return null;
        }
        double slowest = minutes.Skip(minutes.Count - Enough).Min(p => p.Min);
        return slowest < 200 ? null : Math.Floor(slowest / 2 / 50) * 50;
    }

    /// <summary>A second probe of a disk that has not moved at all, while the disk warmed up and cooled down.</summary>
    public static bool Still(IReadOnlyList<HistoryPoint> probe, IReadOnlyList<HistoryPoint> disk) =>
        probe.Count >= Enough && disk.Count >= Enough
        && probe.Max(p => p.Max) - probe.Min(p => p.Min) < 0.5
        && disk.Max(p => p.Average) - disk.Min(p => p.Average) >= 5;

    private static bool IsFan(SensorState s) => s is { Raw: { Kind: SensorKind.Fan, Class: HardwareClass.Motherboard }, Value: > 0, Config: { LowProposed: false, Hidden: false } };

    private static bool IsProbe(SensorState s) => s.Raw.Class == HardwareClass.Storage && Defaults.IsSecondary(s.Raw) && !Defaults.IsLimit(s.Raw)
        && s.Config is { StillJudged: false, Hidden: false, Pinned: false };

    /// <summary>The main temperature of the same disk.</summary>
    private static SensorState? DiskOf(SensorState probe, IReadOnlyList<SensorState> all) => all.FirstOrDefault(s => s.Raw.Name == "Temperature"
        && s.Raw.Kind == SensorKind.Temperature && s.Raw.Id.LastIndexOf('/') is > 0 and var at
        && probe.Raw.Id.StartsWith(s.Raw.Id[..(at + 1)], StringComparison.OrdinalIgnoreCase));

    /// <summary>Reads the files only if there is something left to judge. Null: nothing changes.</summary>
    public static Action<Settings>? Look(IReadOnlyList<SensorState> sensors, DateTime now, Func<IReadOnlyCollection<string>, DateTime, DateTime, Dictionary<string, List<HistoryPoint>>> read)
    {
        List<string> fans = sensors.Where(IsFan).Select(s => s.Raw.Id).ToList();
        List<(string Probe, string Disk)> probes = sensors.Where(IsProbe).Select(s => (s.Raw.Id, DiskOf(s, sensors)?.Raw.Id))
            .Where(p => p.Item2 != null).Select(p => (p.Item1, p.Item2!)).ToList();
        if (fans.Count + probes.Count == 0)
        {
            return null;
        }
        Dictionary<string, List<HistoryPoint>> past = read([.. fans.Concat(probes.SelectMany(p => new[] { p.Probe, p.Disk })).Distinct(StringComparer.OrdinalIgnoreCase)], now - Days, now);
        List<(string Id, double Low)> lows = fans.Select(f => (f, Low(past[f]))).Where(f => f.Item2 != null).Select(f => (f.f, f.Item2!.Value)).ToList();
        List<string> still = probes.Where(p => Still(past[p.Probe], past[p.Disk])).Select(p => p.Probe).ToList();
        if (lows.Count + still.Count == 0)
        {
            return null;
        }
        return s =>
        {
            foreach ((string id, double low) in lows)
            {
                SensorConfig c = s.Sensors[id];
                (c.Low, c.LowProposed) = (c.Low ?? low, true);
            }
            foreach (string id in still)
            {
                (s.Sensors[id].Hidden, s.Sensors[id].StillJudged) = (true, true);
            }
        };
    }
}

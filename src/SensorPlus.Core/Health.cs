using System.Runtime.InteropServices;

namespace SensorPlus.Core;

public enum HealthLevel
{
    Good,
    Warning,
    Alarm,
}

/// <summary>
/// One thing that is not as it should be. Code: what it is, in words a program can look for; Name: the part or the sensor.
/// </summary>
public sealed record Finding(string Code, HealthLevel Level, string Name, double? Value = null, string? Unit = null, double? Limit = null);

public sealed record HealthPart(string Name, double? Temperature, double? Load, double? Power, double? MemoryUsed = null, double? MemoryTotal = null);

public sealed record HealthMemory(double Used, double Total, double Percent);

public sealed record HealthFan(string Name, double? Rpm, bool Alarm);

public sealed record HealthDisk(string Name, string? Drive, double? Temperature, DiskHealth State, string? Reason, double? UsedPercent, double? Total, double? Life, bool Usb = false);

public sealed record HealthTemperature(string Name, double Value, AlarmState State);

public sealed record Health(
    HealthLevel State,
    IReadOnlyList<Finding> Findings,
    HealthPart? Cpu,
    HealthPart? Gpu,
    HealthMemory? Memory,
    IReadOnlyList<HealthTemperature> Temperatures,
    IReadOnlyList<HealthFan> Fans,
    IReadOnlyList<HealthDisk> Disks);

/// <summary>
/// Judges a reading. The thresholds of the user come first, through the alarms that are on; the few limits written here are for
/// what nobody set a threshold for, and count only after a minute: a processor touches its limit for a moment all day long.
/// </summary>
public sealed class HealthWatch
{
    public static readonly TimeSpan Steady = TimeSpan.FromMinutes(1);

    private readonly Dictionary<string, DateTime> _since = [];

    public Health Look(Snapshot s, IReadOnlyList<AlarmEvent> alarms, HealthMemory? memory, IReadOnlyList<Trouble>? troubles = null)
    {
        var findings = new List<Finding>();
        var seen = new HashSet<string>();
        SensorState? Of(string? id) => id == null ? null : s.Sensors.FirstOrDefault(x => x.Raw.Id == id);

        // true once it has been so for a minute
        bool Steadily(string key, bool now)
        {
            if (!now)
            {
                return false;
            }
            seen.Add(key);
            if (!_since.TryGetValue(key, out DateTime from) || from > s.Time)
            {
                _since[key] = from = s.Time;
            }
            return s.Time - from >= Steady;
        }

        void Hot(string code, SensorState? t, double warning, double alarm)
        {
            // a threshold of the user on this sensor is the one that counts
            if (t is not { Value: { } v } || t.Config.Warning != null)
            {
                return;
            }
            bool worst = Steadily(code + t.Raw.Id + "!", v >= alarm);
            if (Steadily(code + t.Raw.Id, v >= warning) || worst)
            {
                findings.Add(new Finding(code, worst ? HealthLevel.Alarm : HealthLevel.Warning, t.Name, v, t.Raw.Unit, worst ? alarm : warning));
            }
        }

        foreach (AlarmEvent a in alarms)
        {
            SensorState? now = Of(a.Id);
            findings.Add(new Finding(a.TooLow ? "too-low" : "too-high", HealthLevel.Alarm, now?.Name ?? a.Name, now?.Value ?? a.Value, a.Unit, a.Limit));
        }

        BoardSensors main = BoardSensors.For(s.Sensors);
        SensorState? cpu = Of(main.CpuTemperature);
        SensorState? gpu = Of(main.GpuTemperature);
        Hot("cpu-hot", cpu, 96, 103);
        Hot("gpu-hot", gpu, 88, 95);
        var disks = new List<HealthDisk>();
        foreach (DiskState d in s.Disks)
        {
            SensorState? Sensor(string name) => s.Sensors.FirstOrDefault(x => x.Raw.Class == HardwareClass.Storage && x.Raw.Name == name
                && x.Raw.Id.StartsWith(d.Id + "/", StringComparison.OrdinalIgnoreCase));
            SensorState? t = Sensor("Temperature");
            double? used = Sensor("Used Space")?.Value;
            double? total = Sensor("Total Space")?.Value;
            Hot("disk-hot", t, 72, 82);
            string name = (d.Drive == null ? "" : d.Drive + " ") + d.Model;
            if (d.Health is DiskHealth.Caution or DiskHealth.Bad)
            {
                findings.Add(new Finding(d.Health == DiskHealth.Bad ? "disk-bad" : "disk-caution", d.Health == DiskHealth.Bad ? HealthLevel.Alarm : HealthLevel.Warning, name));
            }
            // a tenth of a big disk is still a lot of room
            if (used is { } u && total is { } all && d.Drive != null && u >= 90 && all * (100 - u) / 100 < 50e9)
            {
                findings.Add(new Finding("disk-full", u >= 97 ? HealthLevel.Alarm : HealthLevel.Warning, name, u, "%", 90));
            }
            disks.Add(new HealthDisk(d.Model, d.Drive, t?.Value, d.Health, d.Reason, used, total, Sensor("Life")?.Value, d.Usb));
        }
        List<Trouble> week = (troubles ?? []).Where(t => t.Time > s.Time.AddDays(-7)).ToList();
        foreach (string disk in week.Where(t => t.OfDisk).Select(t => t.Name).Distinct())
        {
            findings.Add(new Finding("disk-worse", HealthLevel.Warning, disk));
        }
        if (week.Where(t => !t.OfDisk).Sum(t => t.Count) is > 0 and var errors)
        {
            findings.Add(new Finding("hardware-errors", HealthLevel.Warning, "WHEA", errors));
        }
        if (memory != null && Steadily("memory", memory.Percent >= 95))
        {
            findings.Add(new Finding("memory-full", HealthLevel.Warning, "RAM", memory.Percent, "%", 95));
        }
        if (s.Problem != null)
        {
            findings.Add(new Finding("no-readings", HealthLevel.Alarm, s.Problem));
        }
        else if (!s.DriverReady)
        {
            findings.Add(new Finding("no-driver", HealthLevel.Warning, "PawnIO"));
        }
        if (s.Shut)
        {
            findings.Add(new Finding("fans-unread", HealthLevel.Warning, "Super I/O"));
        }
        foreach (string gone in _since.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _since.Remove(gone);
        }

        HashSet<string> alarmed = alarms.Select(a => a.Id).ToHashSet();
        return new Health(
            findings.Count == 0 ? HealthLevel.Good : findings.Max(f => f.Level),
            findings.OrderByDescending(f => f.Level).ToList(),
            cpu == null && main.CpuLoad == null ? null : new HealthPart(main.CpuName, cpu?.Value, Of(main.CpuLoad)?.Value, Of(main.CpuPower)?.Value),
            gpu == null ? null : new HealthPart(main.GpuName, gpu.Value, Of(main.GpuLoad)?.Value, Of(main.GpuPower)?.Value, Of(main.VramUsed)?.Value, Of(main.VramTotal)?.Value),
            memory,
            s.Sensors.Where(x => x.Raw is { Kind: SensorKind.Temperature, Class: HardwareClass.Motherboard } && !x.Config.Hidden && x.Value != null)
                .Select(x => new HealthTemperature(x.Name, x.Value!.Value, x.Alarm)).ToList(),
            // a connector with no fan is not a fan that stands still
            s.Sensors.Where(x => x.Raw.Kind == SensorKind.Fan && !x.Config.Hidden && (x.Value > 0 || x.Max > 0 || alarmed.Contains(x.Raw.Id)))
                .Select(x => new HealthFan(x.Name, x.Value, alarmed.Contains(x.Raw.Id))).ToList(),
            disks.OrderBy(d => d.Drive ?? "~", StringComparer.Ordinal).ToList());
    }

    public static HealthMemory? Memory()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }
        var m = new Status { Length = 64 };
        return GlobalMemoryStatusEx(ref m) ? new HealthMemory(m.Total - m.Free, m.Total, 100.0 * (m.Total - m.Free) / m.Total) : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Status
    {
        public uint Length;
        public uint Load;
        public ulong Total;
        public ulong Free;
        public ulong PageTotal;
        public ulong PageFree;
        public ulong VirtualTotal;
        public ulong VirtualFree;
        public ulong Extended;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref Status status);
}

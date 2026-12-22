using LibreHardwareMonitor.Hardware;

namespace SensorPlus.Core;

/// <summary>Reads the hardware through LibreHardwareMonitor (MPL-2.0). Read only: no control is ever set from here.</summary>
public sealed class LhmSource(bool ramModules) : ISensorSource
{
    private Computer? _computer;

    public static bool DriverInstalled => LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled;

    public void Open()
    {
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMotherboardEnabled = true,
            IsStorageEnabled = true,
            IsMemoryEnabled = ramModules,
            // left off on purpose: USB fan and light controllers, network cards, power supplies
            IsControllerEnabled = false,
            IsNetworkEnabled = false,
            IsPsuEnabled = false,
        };
        _computer.Open();
    }

    public IReadOnlyList<Reading> Read()
    {
        if (_computer is not { } computer)
        {
            return [];
        }
        var list = new List<Reading>();
        var models = new Dictionary<string, int>();
        foreach (IHardware h in computer.Hardware.OrderBy(h => ClassOf(h.HardwareType)))
        {
            Collect(h, h, DiskId(h, models), list);
        }
        return list;
    }

    /// <summary>
    /// The library names a disk by its Windows number, which changes when another disk is plugged in: names, places and
    /// thresholds would land on the wrong disk. Here a disk is its model ("-2", "-3" for more of the same).
    /// </summary>
    private static string? DiskId(IHardware h, Dictionary<string, int> models)
    {
        if (h.HardwareType != HardwareType.Storage)
        {
            return null;
        }
        string own = h.Identifier.ToString();
        string family = own.TrimStart('/').Split('/')[0];
        string model = string.Join('-', new string(h.Name.ToLowerInvariant()
            .Select(c => char.IsAsciiLetterOrDigit(c) || c == '.' ? c : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        string id = "/" + family + "/" + (model.Length == 0 ? "disk" : model);
        int n = models[id] = models.GetValueOrDefault(id) + 1;
        return n == 1 ? id : id + "-" + n;
    }

    private static void Collect(IHardware h, IHardware top, string? diskId, List<Reading> list)
    {
        try
        {
            h.Update();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // one part that fails must not take the others down: its sensors keep the last value they had
            System.Diagnostics.Trace.WriteLine(h.Name + ": " + e.Message);
        }
        foreach (ISensor s in h.Sensors.OrderBy(s => s.SensorType).ThenBy(s => s.Index))
        {
            (SensorKind kind, string unit) = KindOf(s.SensorType);
            double? value = s.Value is { } v && float.IsFinite(v) ? v : null;
            string id = s.Identifier.ToString();
            string own = h.Identifier.ToString();
            if (diskId != null && id.StartsWith(own, StringComparison.Ordinal))
            {
                id = diskId + id[own.Length..];
            }
            list.Add(new Reading(id, top.Name, ClassOf(top.HardwareType), s.Name, kind, unit, value));
        }
        foreach (IHardware sub in h.SubHardware)
        {
            Collect(sub, top, null, list);
        }
    }

    private static HardwareClass ClassOf(HardwareType t) => t switch
    {
        HardwareType.Cpu => HardwareClass.Cpu,
        HardwareType.Motherboard or HardwareType.SuperIO or HardwareType.EmbeddedController => HardwareClass.Motherboard,
        HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => HardwareClass.Gpu,
        HardwareType.Storage => HardwareClass.Storage,
        HardwareType.Memory => HardwareClass.Memory,
        _ => HardwareClass.Other,
    };

    private static (SensorKind, string) KindOf(SensorType t) => t switch
    {
        SensorType.Temperature => (SensorKind.Temperature, "°C"),
        SensorType.Fan => (SensorKind.Fan, "RPM"),
        SensorType.Voltage => (SensorKind.Voltage, "V"),
        SensorType.Load => (SensorKind.Load, "%"),
        SensorType.Clock => (SensorKind.Clock, "MHz"),
        SensorType.Power => (SensorKind.Power, "W"),
        SensorType.Control => (SensorKind.Control, "%"),
        SensorType.Current => (SensorKind.Other, "A"),
        SensorType.Level or SensorType.Humidity => (SensorKind.Other, "%"),
        SensorType.Data => (SensorKind.Other, "B"),
        SensorType.Throughput => (SensorKind.Other, "B/s"),
        SensorType.Frequency => (SensorKind.Other, "Hz"),
        SensorType.Flow => (SensorKind.Other, "L/h"),
        SensorType.TimeSpan => (SensorKind.Other, "s"),
        SensorType.Timing => (SensorKind.Other, "ns"),
        SensorType.Energy => (SensorKind.Other, "mWh"),
        SensorType.Noise => (SensorKind.Other, "dBA"),
        SensorType.Conductivity => (SensorKind.Other, "µS/cm"),
        _ => (SensorKind.Other, ""),
    };

    public string Report() => _computer?.GetReport() ?? "";

    public void Dispose()
    {
        _computer?.Close();
        _computer = null;
    }
}

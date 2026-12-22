using System.Runtime.InteropServices;
using DiskInfoToolkit.Smart;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Storage;
using Microsoft.Win32.SafeHandles;

namespace SensorPlus.Core;

/// <summary>Reads the hardware through LibreHardwareMonitor (MPL-2.0). No control is ever set from here: see FanGuard.</summary>
public sealed class LhmSource(bool ramModules) : ISensorSource
{
    /// <summary>The state of a disk changes slowly, and asking it often can keep it awake.</summary>
    private static readonly TimeSpan DiskPause = TimeSpan.FromSeconds(20);

    private Computer? _computer;
    private DateTime _disksRead;
    private bool _disksNow;

    public bool DriverReady { get; private set; }

    public IReadOnlyList<DiskState> Disks { get; private set; } = [];

    /// <summary>Asked to the driver itself: installed but stopped is as good as missing.</summary>
    public static bool DriverAnswers()
    {
        using SafeFileHandle h = CreateFileW(@"\\?\GLOBALROOT\Device\PawnIO", 0xC0000000, 3, IntPtr.Zero, 3, 0x80, IntPtr.Zero);
        return !h.IsInvalid;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint how, uint flags, IntPtr template);

    public void Open()
    {
        DriverReady = DriverAnswers();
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
        _disksRead = default;
        _computer.Open();
    }

    public IReadOnlyList<Reading> Read()
    {
        if (_computer != null && !DriverReady && DriverAnswers())
        {
            // PawnIO installed while the program is open: the hardware is looked for again, no restart needed
            Dispose();
            Open();
        }
        if (_computer is not { } computer)
        {
            return [];
        }
        DateTime now = DateTime.UtcNow;
        _disksNow = now - _disksRead >= DiskPause || now < _disksRead;
        if (_disksNow)
        {
            _disksRead = now;
        }
        var list = new List<Reading>();
        var disks = new List<DiskState>();
        var models = new Dictionary<string, int>();
        foreach (IHardware h in computer.Hardware.OrderBy(h => ClassOf(h.HardwareType)))
        {
            string? diskId = DiskId(h, models);
            string? drive = h is StorageDevice d ? Letters(d) : null;
            Collect(h, h, diskId, drive, list);
            if (diskId != null)
            {
                disks.Add(State(diskId, h, drive));
            }
        }
        Disks = disks;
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

    private static string? Letters(StorageDevice d)
    {
        string all = string.Join(' ', d.Storage.Partitions.Where(p => p.DriveLetter.HasValue && char.IsAsciiLetter(p.DriveLetter.Value))
            .Select(p => char.ToUpperInvariant(p.DriveLetter!.Value) + ":").Distinct().Order());
        return all.Length == 0 ? null : all;
    }

    private static DiskState State(string id, IHardware h, string? drive)
    {
        var storage = (h as StorageDevice)?.Storage;
        DiskHealth health = storage?.HealthStatus switch
        {
            StorageHealthStatus.Good => DiskHealth.Good,
            StorageHealthStatus.Caution or StorageHealthStatus.Warning => DiskHealth.Caution,
            StorageHealthStatus.Bad => DiskHealth.Bad,
            _ => DiskHealth.Unknown,
        };
        return new DiskState(id, h.Name, drive, health, string.IsNullOrWhiteSpace(storage?.HealthStatusReason) ? null : storage.HealthStatusReason);
    }

    private void Collect(IHardware h, IHardware top, string? diskId, string? drive, List<Reading> list)
    {
        try
        {
            if (h.HardwareType != HardwareType.Storage || _disksNow)
            {
                h.Update();
            }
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
            if (!Believable(ClassOf(top.HardwareType), kind, value))
            {
                value = null;
            }
            string id = s.Identifier.ToString();
            string own = h.Identifier.ToString();
            if (diskId != null && id.StartsWith(own, StringComparison.Ordinal))
            {
                id = diskId + id[own.Length..];
            }
            list.Add(new Reading(id, top.Name, ClassOf(top.HardwareType), s.Name, kind, unit, value, drive));
        }
        foreach (IHardware sub in h.SubHardware)
        {
            Collect(sub, top, null, drive, list);
        }
    }

    /// <summary>
    /// Without the driver the library gives zeros for CPU and motherboard, which look like readings and are not. Only the
    /// load of the CPU comes from Windows. A probe that is not connected gives 0 or a fixed value far below zero (-40, -63).
    /// </summary>
    private bool Believable(HardwareClass c, SensorKind kind, double? value) =>
        c is not (HardwareClass.Cpu or HardwareClass.Motherboard)
        || ((DriverReady || (c == HardwareClass.Cpu && kind == SensorKind.Load))
            && !(kind == SensorKind.Temperature && value is (0 or < -30)));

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

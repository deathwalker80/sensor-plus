using System.Runtime.InteropServices;
using DiskInfoToolkit.Smart;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Storage;
using Microsoft.Win32.SafeHandles;

namespace SensorPlus.Core;

/// <summary>Reads the hardware through LibreHardwareMonitor (MPL-2.0). No control is ever set from here: see FanGuard.</summary>
public sealed class LhmSource(bool ramModules, string? diary = null) : ISensorSource
{
    /// <summary>One piece of hardware of the PC, with what is known of its sensors so that a reading only looks at the values.</summary>
    private sealed class Part
    {
        public required IHardware Hardware;
        public required HardwareClass Class;
        public string? DiskId;
        public string? Drive;
        public bool Module;
        public volatile bool Changed = true;
        public readonly List<ISensor> Sensors = [];
        public readonly List<Reading> Readings = [];
        public DiskState? State;
        public long Asked;
        public double Cost;
        public double Pause;

        /// <summary>The chip of the fans, when it answers nothing that is true.</summary>
        public IHardware? Shut;
    }

    private Computer? _computer;
    private List<Part> _parts = [];
    private int _failures;
    private long _triedAt;
    private int _told;

    /// <summary>The chip of the fans is shut, and opening it again has not helped so far.</summary>
    public bool Shut { get; private set; }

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
        _parts = [];
        _computer.Open();
    }

    public IReadOnlyList<PartCost> Costs => _parts.Select(p => new PartCost(p.Hardware.Name, p.Cost, p.Pause)).ToList();

    public IReadOnlyList<Reading> Read(Pace pace)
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
        Follow(computer.Hardware);
        foreach (Part p in Due(pace))
        {
            Ask(p);
        }
        Reopen(computer);
        var list = new List<Reading>(_parts.Sum(p => p.Readings.Count));
        foreach (Part p in _parts)
        {
            list.AddRange(p.Readings);
        }
        Disks = _parts.Select(p => p.State).OfType<DiskState>().ToList();
        return list;
    }

    /// <summary>
    /// A chip found shut is opened by starting the motherboard again, as at the start of the program, and read again before
    /// anything is shown: neither the zeros nor their alarms are ever seen. Nothing is written to the fans: this process never
    /// changes them, so closing the motherboard has nothing to put back.
    /// </summary>
    private void Reopen(Computer computer)
    {
        if (!_parts.Any(p => p.Shut != null))
        {
            if (_failures > 0 || Shut)
            {
                (_failures, Shut) = (0, false);
            }
            return;
        }
        long now = Environment.TickCount64;
        // at once; but if something shuts it again and again, not at every reading
        if (_triedAt != 0 && (now - _triedAt) / 1000.0 < Math.Max(10, ShutChip.Wait(_failures)))
        {
            return;
        }
        _triedAt = now;
        string name = _parts.First(p => p.Shut != null).Shut!.Name;
        computer.IsMotherboardEnabled = false;
        computer.IsMotherboardEnabled = true;
        Follow(computer.Hardware);
        foreach (Part p in _parts.Where(p => p.Asked == 0))
        {
            Ask(p);
        }
        Shut = _parts.Any(p => p.Shut != null);
        _failures = Shut ? _failures + 1 : 0;
        Tell(name + (Shut ? ": shut, opening it again did not help (" + _failures + ")" : ": found shut, opened again, readings are back"));
    }

    /// <summary>A line in a file, to know how often it happens. Not more than a few for each run.</summary>
    private void Tell(string what)
    {
        if (diary == null || _told++ >= 50)
        {
            return;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(diary)!);
            if (File.Exists(diary) && new FileInfo(diary).Length > 100_000)
            {
                File.Delete(diary);
            }
            File.AppendAllText(diary, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + "  " + what + Environment.NewLine);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // only a note
        }
    }

    /// <summary>Hardware can come and go: a USB disk.</summary>
    private void Follow(IList<IHardware> now)
    {
        if (now.Count == _parts.Count && now.All(h => _parts.Any(p => ReferenceEquals(p.Hardware, h))))
        {
            return;
        }
        var models = new Dictionary<string, int>();
        var parts = new List<Part>();
        foreach (IHardware h in now.OrderBy(h => ClassOf(h.HardwareType)))
        {
            string? diskId = DiskId(h, models);
            Part? p = _parts.FirstOrDefault(p => ReferenceEquals(p.Hardware, h));
            if (p == null)
            {
                p = new Part { Hardware = h, Class = ClassOf(h.HardwareType), Module = h.Identifier.ToString().StartsWith("/memory/dimm", StringComparison.Ordinal) };
                Listen(h, p);
            }
            if (p.DiskId != diskId)
            {
                (p.DiskId, p.Changed) = (diskId, true);
            }
            parts.Add(p);
        }
        _parts = parts;
    }

    private static void Listen(IHardware h, Part p)
    {
        h.SensorAdded += _ => p.Changed = true;
        h.SensorRemoved += _ => p.Changed = true;
        foreach (IHardware sub in h.SubHardware)
        {
            Listen(sub, p);
        }
    }

    /// <summary>The parts whose turn it is. Disks one after the other, not all in the same moment.</summary>
    private List<Part> Due(Pace pace)
    {
        long now = Environment.TickCount64;
        var due = new List<Part>();
        var disks = new List<Part>();
        foreach (Part p in _parts)
        {
            p.Pause = Cadence.Pause(p.Class, p.Module, p.Cost, pace);
            // half a reading early is on time: otherwise it would wait for the next one
            if (p.Asked == 0 || (now - p.Asked) / 1000.0 >= p.Pause - pace.Pause / 2)
            {
                (p.Class == HardwareClass.Storage && p.Asked != 0 ? disks : due).Add(p);
            }
        }
        int all = _parts.Count(p => p.Class == HardwareClass.Storage);
        due.AddRange(disks.OrderBy(p => p.Asked).Take(Math.Max(1, (int)Math.Ceiling(all * pace.Pause / Cadence.Pause(HardwareClass.Storage, false, 0, pace)))));
        return due;
    }

    private void Ask(Part p)
    {
        long begun = System.Diagnostics.Stopwatch.GetTimestamp();
        Update(p.Hardware);
        double cost = System.Diagnostics.Stopwatch.GetElapsedTime(begun).TotalMilliseconds;
        // the first time a part does more than the usual work
        p.Cost = p.Asked == 0 ? Math.Min(cost, 20) : p.Cost * .7 + cost * .3;
        p.Asked = Environment.TickCount64;
        if (p.DiskId != null)
        {
            string? drive = p.Hardware is StorageDevice d ? Letters(d) : null;
            if (drive != p.Drive)
            {
                (p.Drive, p.Changed) = (drive, true);
            }
            p.State = State(p.DiskId, p.Hardware, p.Drive);
        }
        if (p.Changed)
        {
            p.Changed = false;
            p.Sensors.Clear();
            p.Readings.Clear();
            Collect(p, p.Hardware, p.DiskId);
        }
        p.Shut = p.Class == HardwareClass.Motherboard && DriverReady ? ShutOne(p.Hardware) : null;
        for (int i = 0; i < p.Sensors.Count; i++)
        {
            double? value = !ReferenceEquals(p.Sensors[i].Hardware, p.Shut) && p.Sensors[i].Value is { } v && float.IsFinite(v) ? v : null;
            Reading r = p.Readings[i];
            if (!Believable(p.Class, r.Kind, value))
            {
                value = null;
            }
            if (r.Value != value)
            {
                p.Readings[i] = r with { Value = value };
            }
        }
    }

    private static IHardware? ShutOne(IHardware board) => board.SubHardware.FirstOrDefault(IsShut);

    internal static bool IsShut(IHardware h) =>
        h.HardwareType == HardwareType.SuperIO && ShutChip.Is(h.Sensors.Select(s => (KindOf(s.SensorType).Item1, (double?)s.Value)));

    private static void Update(IHardware h)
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
        foreach (IHardware sub in h.SubHardware)
        {
            Update(sub);
        }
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
        return new DiskState(id, h.Name, drive, health, string.IsNullOrWhiteSpace(storage?.HealthStatusReason) ? null : storage.HealthStatusReason,
            h.Identifier.ToString().StartsWith("/usb/", StringComparison.OrdinalIgnoreCase), storage == null ? null : Wear(storage));
    }

    private static DiskWear Wear(DiskInfoToolkit.Devices.StorageDevice d)
    {
        long? damage = null;
        double? spare = null;
        foreach (SmartAttributeEntry a in d.SmartAttributes ?? [])
        {
            switch (a.AttributeKey)
            {
                case "ReallocatedSectorsCount" or "ReallocatedNANDBlocks" or "PendingSectorCount" or "UncorrectableSectorCount" or "OfflineUncorrectableErrors"
                    or "MediaAndDataIntegrityErrors":
                    // some makers keep something else in the upper bytes
                    damage = (damage ?? 0) + (long)(a.RawValue & uint.MaxValue);
                    break;
                case "AvailableSpare":
                    spare = a.RawValue is <= 100 ? a.RawValue : null;
                    break;
            }
        }
        string key = string.IsNullOrWhiteSpace(d.SerialNumber) ? "" : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(d.SerialNumber)), 0, 4);
        return new DiskWear(key, d.Health is >= 0 and <= 100 ? d.Health : null, spare, damage);
    }

    private static void Collect(Part p, IHardware h, string? diskId)
    {
        string own = h.Identifier.ToString();
        foreach (ISensor s in h.Sensors.OrderBy(s => s.SensorType).ThenBy(s => s.Index))
        {
            // the library would keep the values of a whole day of each sensor in memory: here they have a file of their own
            s.ValuesTimeWindow = TimeSpan.Zero;
            (SensorKind kind, string unit) = KindOf(s.SensorType);
            string id = s.Identifier.ToString();
            if (diskId != null && id.StartsWith(own, StringComparison.Ordinal))
            {
                id = diskId + id[own.Length..];
            }
            p.Sensors.Add(s);
            p.Readings.Add(new Reading(id, p.Hardware.Name, p.Class, s.Name, kind, unit, null, p.Drive));
        }
        foreach (IHardware sub in h.SubHardware)
        {
            Collect(p, sub, null);
        }
    }

    /// <summary>
    /// Without the driver the library gives zeros for CPU and motherboard, which look like readings and are not. Only the
    /// load of the CPU comes from Windows. A probe that is not connected gives 0, -1 or a fixed value far below zero (-40, -63); a card or
    /// a disk that did not answer in time gives 0.
    /// </summary>
    private bool Believable(HardwareClass c, SensorKind kind, double? value) =>
        c is not (HardwareClass.Cpu or HardwareClass.Motherboard) ? !NoProbe(c, kind, value)
        : ((DriverReady || (c == HardwareClass.Cpu && kind == SensorKind.Load))
            && !NoProbe(c, kind, value));

    public static bool NoProbe(HardwareClass c, SensorKind kind, double? value) =>
        kind == SensorKind.Temperature && (value is (0 or < -30) || (c == HardwareClass.Motherboard && value < 0));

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
        _parts = [];
    }
}

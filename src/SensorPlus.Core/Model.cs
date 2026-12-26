namespace SensorPlus.Core;

public enum SensorKind
{
    Temperature,
    Fan,
    Voltage,
    Load,
    Clock,
    Power,
    Control,
    Other,
}

public enum HardwareClass
{
    Cpu,
    Motherboard,
    Gpu,
    Storage,
    Memory,
    Other,
}

public enum AlarmState
{
    /// <summary>No thresholds, or no reading.</summary>
    None,
    Ok,
    AboveWanted,
    Alarm,
}

/// <summary>One reading, as the hardware library gives it (no name, offset or threshold of the user in here).</summary>
public sealed record Reading(
    string Id,
    string Hardware,
    HardwareClass Class,
    string Name,
    SensorKind Kind,
    string Unit,
    double? Value,
    string? Drive = null);

/// <summary>What a disk says about its own state. Drive: its letters ("C:", "D: E:"), null when it has none.
/// Usb: behind an adapter, that may not pass on temperature and health.</summary>
public sealed record DiskState(string Id, string Model, string? Drive, DiskHealth Health, string? Reason, bool Usb = false, DiskWear? Wear = null);

public enum DiskHealth
{
    Unknown,
    Good,
    Caution,
    Bad,
}

/// <summary>What the user (or the import) decided about one sensor. Saved in the settings file.</summary>
public sealed class SensorConfig
{
    public string Id { get; set; } = "";
    public string? Alias { get; set; }
    public bool Hidden { get; set; }
    public double Offset { get; set; }
    public double? Wanted { get; set; }
    public double? Warning { get; set; }

    /// <summary>Alarm at this value or below: a pump that stops, a fan that slows down.</summary>
    public double? Low { get; set; }

    /// <summary>The low threshold of a pump or a fan was proposed once: if the user takes it away it does not come back.</summary>
    public bool LowProposed { get; set; }

    /// <summary>The thresholds of 0.1.8 were proposed once.</summary>
    public bool LimitsProposed { get; set; }

    /// <summary>Hidden once by the program, because it never moves: if the user shows it again it stays.</summary>
    public bool StillJudged { get; set; }

    /// <summary>Position (0-31) in the SpeedFan-compatible block, one numbering for each of temperatures, fans, voltages.</summary>
    public int? Slot { get; set; }

    /// <summary>Set when the user took the sensor out of the block: it is not put back by itself.</summary>
    public bool NoSlot { get; set; }

    /// <summary>The number was chosen by the user or came from SpeedFan: no automatic rule touches it.</summary>
    public bool SlotByHand { get; set; }

    public bool Pinned { get; set; }
    public int Order { get; set; }
}

/// <summary>A reading with the user's choices applied.</summary>
public sealed class SensorState
{
    public required Reading Raw { get; init; }
    public required SensorConfig Config { get; init; }
    public double? Value { get; init; }
    public double? Min { get; init; }
    public double? Max { get; init; }

    public string Name => string.IsNullOrWhiteSpace(Config.Alias) ? DefaultName : Config.Alias!;

    /// <summary>The library calls the temperatures of every disk "Temperature", "Temperature #1"...: here they take the name of the disk.</summary>
    public string DefaultName => _name ??= Names.Default(Raw) + (SameName ? " (EC)" : "");

    private string? _name;

    /// <summary>The motherboard has another sensor with this name, on its other chip.</summary>
    public bool SameName { get; init; }

    /// <summary>The alarm is about a value too low, not too high.</summary>
    public bool TooLow => Value is { } v && Config.Low is { } low && v <= low;

    public AlarmState Alarm
    {
        get
        {
            if (Value is not { } v || (Config.Wanted is null && Config.Warning is null && Config.Low is null))
            {
                return AlarmState.None;
            }
            if ((Config.Warning is { } w && v >= w) || TooLow)
            {
                return AlarmState.Alarm;
            }
            return Config.Wanted is { } d && v > d ? AlarmState.AboveWanted : AlarmState.Ok;
        }
    }
}

public static class Names
{
    /// <summary>"NVIDIA GeForce RTX 4090" -> "RTX 4090", "AMD Radeon(TM) Graphics" -> "Radeon Graphics".</summary>
    public static string ShortHardware(string hardware)
    {
        string s = hardware.Replace("(TM)", "").Replace("(R)", "");
        foreach (string maker in new[] { "NVIDIA GeForce ", "NVIDIA ", "AMD ", "Intel ", "ASUS " })
        {
            if (s.StartsWith(maker, StringComparison.OrdinalIgnoreCase))
            {
                return s[maker.Length..];
            }
        }
        return s;
    }

    /// <summary>
    /// The library calls every disk temperature "Temperature" and every graphics card "GPU Core": here they say which one.
    /// </summary>
    public static string Default(Reading r)
    {
        if (r.Class == HardwareClass.Storage
            && (r.Name == "Temperature" || r.Name.StartsWith("Temperature #", StringComparison.Ordinal)))
        {
            return (r.Drive == null ? "" : r.Drive + " ") + r.Hardware + r.Name["Temperature".Length..];
        }
        if (r.Class == HardwareClass.Gpu && r.Name.StartsWith("GPU ", StringComparison.Ordinal))
        {
            string card = ShortHardware(r.Hardware);
            return r is { Kind: SensorKind.Temperature, Name: "GPU Core" } ? card : card + r.Name[3..];
        }
        return r.Name;
    }
}

public interface ISensorSource : IDisposable
{
    /// <summary>Slow: finds the hardware. Called once, off the UI thread.</summary>
    void Open();

    IReadOnlyList<Reading> Read(Pace pace);

    /// <summary>The chip of the fans does not answer.</summary>
    bool Shut => false;

    /// <summary>What reading each part costs.</summary>
    IReadOnlyList<PartCost> Costs => [];

    /// <summary>State of the disks at the last reading.</summary>
    IReadOnlyList<DiskState> Disks { get; }

    /// <summary>False: the driver does not answer, CPU and motherboard cannot be read.</summary>
    bool DriverReady { get; }

    string Report();
}

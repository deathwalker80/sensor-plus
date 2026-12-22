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
    double? Value);

/// <summary>What the user (or the import) decided about one sensor. Saved in the settings file.</summary>
public sealed class SensorConfig
{
    public string Id { get; set; } = "";
    public string? Alias { get; set; }
    public bool Hidden { get; set; }
    public double Offset { get; set; }
    public double? Wanted { get; set; }
    public double? Warning { get; set; }

    /// <summary>Position (0-31) in the SpeedFan-compatible block, one numbering for each of temperatures, fans, voltages.</summary>
    public int? Slot { get; set; }

    /// <summary>Set when the user took the sensor out of the block: it is not put back by itself.</summary>
    public bool NoSlot { get; set; }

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

    /// <summary>The library calls the temperature of every disk "Temperature": here it takes the name of the disk.</summary>
    public string DefaultName => Raw is { Class: HardwareClass.Storage, Name: "Temperature" } ? Raw.Hardware : Raw.Name;

    public AlarmState Alarm
    {
        get
        {
            if (Value is not { } v || (Config.Wanted is null && Config.Warning is null))
            {
                return AlarmState.None;
            }
            if (Config.Warning is { } w && v >= w)
            {
                return AlarmState.Alarm;
            }
            return Config.Wanted is { } d && v > d ? AlarmState.AboveWanted : AlarmState.Ok;
        }
    }
}

public interface ISensorSource : IDisposable
{
    /// <summary>Slow: finds the hardware. Called once, off the UI thread.</summary>
    void Open();

    IReadOnlyList<Reading> Read();

    string Report();
}

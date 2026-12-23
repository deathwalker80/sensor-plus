using System.Text.Json;
using System.Text.Json.Serialization;

namespace SensorPlus.Core;

public sealed class Settings
{
    public const int MinInterval = 1;
    public const int MaxInterval = 10;

    public string? Language { get; set; }
    public int IntervalSeconds { get; set; } = 1;

    /// <summary>In 0.1.0 the usual pause was 2 seconds, disks included.</summary>
    public bool FastReadings { get; set; }
    public bool StartHidden { get; set; }
    public bool CloseToTray { get; set; } = true;
    public bool SpeedFanBlock { get; set; } = true;
    public bool PluginBlock { get; set; } = true;

    /// <summary>Asks GitHub once a day if there is a newer version.</summary>
    public bool CheckUpdates { get; set; } = true;

    /// <summary>RAM modules are read over the SMBus, shared with RGB programs: off unless asked.</summary>
    public bool RamModules { get; set; }

    public bool AlarmWindow { get; set; } = true;
    public bool AlarmSound { get; set; } = true;

    /// <summary>One line a minute for each sensor worth it, kept for this many days. 0: nothing is written.</summary>
    public int HistoryDays { get; set; } = 30;

    /// <summary>Off until the user turns it on: the fans belong to the BIOS.</summary>
    public bool FanControl { get; set; }
    public Dictionary<string, FanSetting> Fans { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public Board? Board { get; set; }

    /// <summary>The dashboard is shown by Sensor Plus itself, without Rainmeter.</summary>
    public bool Panel { get; set; }

    /// <summary>Rainmeter layout saved before the dashboard was installed.</summary>
    public string? DashboardBefore { get; set; }

    /// <summary>Rules the automatic numbers were given with.</summary>
    public int SlotRules { get; set; }

    public string? TraySensor { get; set; }

    /// <summary>The user touched the tiles, or the value near the clock: the program does not choose them any more.</summary>
    public bool PinsByHand { get; set; }
    public bool TrayByHand { get; set; }

    /// <summary>What the automatic choice was made from: when it changes, the choice is made again.</summary>
    public string? PinsBasis { get; set; }

    public Dictionary<string, SensorConfig> Sensors { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonIgnore]
    public string? LoadProblem { get; private set; }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sensor-Plus");

    public static string DefaultPath => Path.Combine(DefaultFolder, "settings.json");

    /// <summary>Unreadable file: kept aside as .bad (never overwritten in silence), defaults used.</summary>
    public static Settings Load(string path)
    {
        if (!File.Exists(path))
        {
            return new Settings { FastReadings = true };
        }
        try
        {
            Settings s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Json) ?? new Settings();
            s.Normalize();
            s.FastReadings = true;
            return s;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            var s = new Settings { LoadProblem = e.Message };
            try
            {
                File.Copy(path, path + ".bad", true);
            }
            catch (Exception c) when (c is IOException or UnauthorizedAccessException)
            {
                s.LoadProblem += " / " + c.Message;
            }
            return s;
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, path, true);
    }

    private void Normalize()
    {
        if (!FastReadings)
        {
            IntervalSeconds = IntervalSeconds == 2 ? 1 : IntervalSeconds;
        }
        IntervalSeconds = Math.Clamp(IntervalSeconds, MinInterval, MaxInterval);
        Board?.Clean();
        HistoryDays = Math.Clamp(HistoryDays, 0, 365);
        Fans = new Dictionary<string, FanSetting>(Fans ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (FanSetting f in Fans.Values)
        {
            f.Points = FanCurve.Clean(f.Points);
        }
        Sensors = new Dictionary<string, SensorConfig>(Sensors ?? [], StringComparer.OrdinalIgnoreCase);
        foreach ((string id, SensorConfig c) in Sensors)
        {
            c.Id = id;
            if (c.Slot is < 0 or >= SpeedFanLayout.Slots)
            {
                c.Slot = null;
            }
        }
    }
}

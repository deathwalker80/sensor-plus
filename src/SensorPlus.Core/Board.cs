using System.Text.Json;
using System.Text.Json.Serialization;

namespace SensorPlus.Core;

/// <summary>A monitor, in the points of the whole desktop.</summary>
public sealed record Area(int Left, int Top, int Width, int Height);

public enum PieceKind
{
    Planet,
    Gauge,
    Ring,
    Fan,
    Value,
    Bar,
    Graph,
    Network,
    Music,
    Volume,
    Clock,
    Text,
    Panel,
}

/// <summary>One piece of the dashboard. Places are points of its monitor.</summary>
public sealed class Piece
{
    /// <summary>Pieces a dashboard can have: each is a skin of its own, made ready when the dashboard is installed.</summary>
    public const int Most = 48;

    /// <summary>1 to Most: names its skin.</summary>
    public int Slot { get; set; }
    public PieceKind Kind { get; set; }
    public int X { get; set; }
    public int Y { get; set; }

    /// <summary>Percent.</summary>
    public int Scale { get; set; } = 100;

    /// <summary>For the pieces that can be stretched; 0: their own size.</summary>
    public int Width { get; set; }
    public int Height { get; set; }

    /// <summary>Id of the sensor; "ram" and "vram" for the memory in use.</summary>
    public string? Sensor { get; set; }
    public string? Second { get; set; }

    /// <summary>For a ring about a disk: "C:".</summary>
    public string? Drive { get; set; }
    public string? Label { get; set; }

    /// <summary>Scale of rings, bars and graphs; null: the usual one for that kind of sensor.</summary>
    public double? Min { get; set; }
    public double? Max { get; set; }

    /// <summary>Text on the other side, or fading panel.</summary>
    public bool Flip { get; set; }

    public Piece Copy() => (Piece)MemberwiseClone();
}

public sealed class Board
{
    public int Width { get; set; } = 1920;
    public int Height { get; set; } = 480;
    public int Left { get; set; }
    public int Top { get; set; }

    /// <summary>Height of the taskbar on this monitor: ready-made pieces stay above it.</summary>
    public int Taskbar { get; set; }
    public string Theme { get; set; } = "ice";

    /// <summary>The whole monitor it was made for; the board can take only a part of it. Null: the same as the board.</summary>
    public Area? Screen { get; set; }

    /// <summary>Ready-made dashboard it still is; null once the user has changed a piece.</summary>
    public string? Model { get; set; }

    /// <summary>For the panel of Sensor Plus: a dark background instead of the wallpaper, and in front of the other windows.</summary>
    public bool Dark { get; set; }
    public bool OnTop { get; set; }

    /// <summary>Degrees, for the theme "own".</summary>
    public double Hue { get; set; } = 205;

    /// <summary>False: the pieces can be dragged on the desktop too, and the new places come back here.</summary>
    public bool Locked { get; set; } = true;
    public List<Piece> Pieces { get; set; } = [];

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        Converters = { new JsonStringEnumConverter() },
    };

    [JsonIgnore]
    public int Floor => Height - Taskbar;

    public string Write() => JsonSerializer.Serialize(this, Json);

    /// <summary>From a file, maybe of another person: everything is brought inside its limits.</summary>
    public static Board Read(string text)
    {
        Board b = JsonSerializer.Deserialize<Board>(text, Json) ?? throw new JsonException("empty");
        b.Clean();
        return b;
    }

    public void Clean()
    {
        Width = Math.Clamp(Width, 320, 16384);
        Height = Math.Clamp(Height, 200, 16384);
        Taskbar = Math.Clamp(Taskbar, 0, Height / 4);
        Hue = double.IsFinite(Hue) ? (Hue % 360 + 360) % 360 : 205;
        Theme ??= "ice";
        Model = Model != null && BoardModels.Names.Contains(Model) ? Model : null;
        Screen = Screen is { Width: > 0, Height: > 0 } ? Screen : null;
        Pieces = (Pieces ?? []).Where(p => p != null && Enum.IsDefined(p.Kind)).Take(Piece.Most).ToList();
        var used = new HashSet<int>();
        foreach (Piece p in Pieces)
        {
            p.Scale = Math.Clamp(p.Scale == 0 ? 100 : p.Scale, 40, 300);
            p.Width = p.Width == 0 ? 0 : Math.Clamp(p.Width, 40, 4000);
            p.Height = p.Height == 0 ? 0 : Math.Clamp(p.Height, 20, 4000);
            p.X = Math.Clamp(p.X, -200, Width - 20);
            p.Y = Math.Clamp(p.Y, -200, Height - 10);
            p.Label = p.Label?.Length > 40 ? p.Label[..40] : p.Label;
            p.Min = p.Min is { } a && double.IsFinite(a) ? a : null;
            p.Max = p.Max is { } z && double.IsFinite(z) ? z : null;
            if (p.Slot is < 1 or > Piece.Most || !used.Add(p.Slot))
            {
                p.Slot = Enumerable.Range(1, Piece.Most).First(n => !used.Contains(n) && Pieces.All(o => o.Slot != n));
                used.Add(p.Slot);
            }
        }
    }

    public Board Copy() => Read(Write());

    /// <summary>Null when every place is taken.</summary>
    public Piece? Add(Piece p)
    {
        int slot = Enumerable.Range(1, Piece.Most).FirstOrDefault(n => Pieces.All(o => o.Slot != n));
        if (slot == 0)
        {
            return null;
        }
        p.Slot = slot;
        Pieces.Add(p);
        return p;
    }
}

/// <summary>Sensors a new dashboard starts from: the ones a person would choose.</summary>
public sealed class BoardSensors
{
    public string? CpuTemperature { get; init; }
    public string? CpuLoad { get; init; }
    public string? CpuPower { get; init; }
    public string? GpuTemperature { get; init; }
    public string? GpuLoad { get; init; }
    public string? GpuPower { get; init; }
    public string? Fan { get; init; }
    public string? Pump { get; init; }
    public string CpuName { get; init; } = "";
    public string GpuName { get; init; } = "";
    public string? VramUsed { get; init; }
    public string? VramTotal { get; init; }
    public IReadOnlyList<(string Drive, string Temperature)> Disks { get; init; } = [];

    /// <summary>cpu: a temperature chosen by the user, that wins over the usual one.</summary>
    public static BoardSensors For(IReadOnlyList<SensorState> all, string? cpu = null)
    {
        List<SensorState> temps = all.Where(s => s.Raw.Kind == SensorKind.Temperature && s.Value.HasValue).ToList();
        List<SensorState> fans = all.Where(s => s.Raw.Kind == SensorKind.Fan && s.Raw.Class == HardwareClass.Motherboard && s.Value > 0).ToList();
        SensorState? gpu = temps.Where(s => s.Raw.Class == HardwareClass.Gpu).OrderBy(s => Defaults.IsIntegrated(s.Raw.Hardware)).FirstOrDefault();
        string? card = gpu?.Raw.Hardware;
        string? Of(HardwareClass c, string? hardware, SensorKind kind, params string[] names) => all.FirstOrDefault(s => s.Raw.Class == c
            && (hardware == null || s.Raw.Hardware == hardware) && s.Raw.Kind == kind && names.Contains(s.Raw.Name))?.Raw.Id;
        SensorState? pump = fans.FirstOrDefault(s => Defaults.IsPump(s.Raw.Name));
        return new BoardSensors
        {
            CpuTemperature = temps.FirstOrDefault(s => s.Raw.Id == cpu)?.Raw.Id
                ?? temps.FirstOrDefault(s => s.Raw.Class == HardwareClass.Cpu && (s.Raw.Name.Contains("Tctl/Tdie") || s.Raw.Name.Contains("Package")))?.Raw.Id
                ?? temps.FirstOrDefault(s => s.Raw.Class == HardwareClass.Cpu)?.Raw.Id,
            CpuLoad = Of(HardwareClass.Cpu, null, SensorKind.Load, "CPU Total"),
            CpuPower = Of(HardwareClass.Cpu, null, SensorKind.Power, "Package", "CPU Package"),
            CpuName = Short(all.FirstOrDefault(s => s.Raw.Class == HardwareClass.Cpu)?.Raw.Hardware ?? "CPU"),
            GpuTemperature = gpu?.Raw.Id,
            GpuLoad = card == null ? null : Of(HardwareClass.Gpu, card, SensorKind.Load, "GPU Core"),
            GpuPower = card == null ? null : Of(HardwareClass.Gpu, card, SensorKind.Power, "GPU Package"),
            GpuName = Short(card ?? ""),
            VramUsed = card == null ? null : Of(HardwareClass.Gpu, card, SensorKind.Other, "GPU Memory Used"),
            VramTotal = card == null ? null : Of(HardwareClass.Gpu, card, SensorKind.Other, "GPU Memory Total"),
            Fan = fans.FirstOrDefault(s => s != pump)?.Raw.Id,
            Pump = pump?.Raw.Id,
            Disks = all.Where(s => s.Raw is { Class: HardwareClass.Storage, Kind: SensorKind.Temperature, Name: "Temperature", Drive: not null })
                .SelectMany(s => s.Raw.Drive!.Split(' ').Select(d => (d, s.Raw.Id))).OrderBy(d => d.d, StringComparer.Ordinal).ToList(),
        };
    }

    public static string Short(string hardware) =>
        System.Text.RegularExpressions.Regex.Replace(Names.ShortHardware(hardware), @"\s+(\d+-Core\s+)?Processor$", "").Trim();
}


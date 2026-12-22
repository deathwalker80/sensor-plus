using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace SensorPlus.Core;

/// <summary>Sensors shown by the dashboard. Saved, so that installing it again keeps what the user chose.</summary>
public sealed class DashboardChoice
{
    public string? CpuTemperature { get; set; }
    public string? GpuTemperature { get; set; }
    public string? Fan1 { get; set; }
    public string? Fan1Name { get; set; }
    public string? Fan2 { get; set; }
    public string? Fan2Name { get; set; }

    /// <summary>First choice from what this PC has; what the user already chose stays, if it is still there.</summary>
    public static DashboardChoice For(IReadOnlyList<SensorState> all, DashboardChoice? before, bool english)
    {
        List<SensorState> temps = all.Where(s => s.Raw.Kind == SensorKind.Temperature && s.Value.HasValue).ToList();
        List<SensorState> fans = all.Where(s => s.Raw.Kind == SensorKind.Fan && s.Raw.Class == HardwareClass.Motherboard && s.Value > 0).ToList();
        string? Keep(string? id) => all.Any(s => s.Raw.Id == id) ? id : null;
        SensorState? pump = fans.FirstOrDefault(s => Defaults.IsPump(s.Raw.Name));
        SensorState? fan = fans.FirstOrDefault(s => s != pump);
        SensorState? second = pump ?? fans.FirstOrDefault(s => s != fan);
        return new DashboardChoice
        {
            CpuTemperature = Keep(before?.CpuTemperature)
                ?? temps.FirstOrDefault(s => s.Raw.Class == HardwareClass.Cpu && (s.Raw.Name.Contains("Tctl/Tdie") || s.Raw.Name.Contains("Package")))?.Raw.Id
                ?? temps.FirstOrDefault(s => s.Raw.Class == HardwareClass.Cpu)?.Raw.Id,
            GpuTemperature = Keep(before?.GpuTemperature)
                ?? temps.Where(s => s.Raw.Class == HardwareClass.Gpu).OrderBy(s => Defaults.IsIntegrated(s.Raw.Hardware)).FirstOrDefault()?.Raw.Id,
            Fan1 = Keep(before?.Fan1) ?? fan?.Raw.Id,
            Fan1Name = before?.Fan1Name ?? (english ? "Fan" : "Ventola"),
            Fan2 = Keep(before?.Fan2) ?? second?.Raw.Id,
            Fan2Name = before?.Fan2Name ?? (pump != null ? (english ? "Pump" : "Pompa") : english ? "Fan 2" : "Ventola 2"),
        };
    }
}

/// <summary>A monitor, in the points of the whole desktop.</summary>
public sealed record Area(int Left, int Top, int Width, int Height);

/// <summary>
/// Files of the Rainmeter dashboard, from the models in dashboard.zip. In a model "{Name}" is replaced, and the lines between
/// ";&lt;part&gt;" and ";&lt;/part&gt;" stay only if the PC has that part.
/// </summary>
public static class Dashboard
{
    public const int Width = 1920;
    public const int Height = 480;
    public const string Layout = "Sensor Plus";

    /// <summary>Skin, place inside the 1920x480 area, and how far behind.</summary>
    public static readonly (string Skin, int X, int Y, int Level)[] Places =
        [("Backdrop", 1480, 0, -2), ("Planet", 657, 0, -1), ("Cooling", 1650, 0, -1), ("Network", 1650, 222, -1), ("Music", 1650, 370, -1)];

    /// <summary>Left of this the dashboard draws nothing: other skins can stay.</summary>
    private const int FirstColumn = 657;

    public static Dictionary<string, byte[]> Files(Stream models, IReadOnlyList<SensorState> all, DashboardChoice choice, bool english)
    {
        SensorState? Find(string? id) => all.FirstOrDefault(s => s.Raw.Id == id);
        SensorState cpu = Find(choice.CpuTemperature) ?? throw new InvalidOperationException(english ? "No CPU temperature chosen." : "Nessuna temperatura della CPU scelta.");
        SensorState? gpu = Find(choice.GpuTemperature);
        string Of(HardwareClass c, string? hardware, SensorKind kind, params string[] names) => all.FirstOrDefault(s => s.Raw.Class == c
            && (hardware == null || s.Raw.Hardware == hardware) && s.Raw.Kind == kind && names.Contains(s.Raw.Name))?.Raw.Id ?? "-";
        var disks = all.Where(s => s.Raw is { Class: HardwareClass.Storage, Kind: SensorKind.Temperature, Name: "Temperature", Drive: not null })
            .SelectMany(s => s.Raw.Drive!.Split(' ').Select(d => (Drive: d, s.Raw.Id))).OrderBy(d => d.Drive, StringComparer.Ordinal).Take(6).ToList();

        string card = gpu?.Raw.Hardware ?? "";
        var words = new Dictionary<string, string>
        {
            ["CpuTempSensor"] = cpu.Raw.Id,
            ["GpuTempSensor"] = gpu?.Raw.Id ?? "-",
            ["CpuLoadSensor"] = Of(HardwareClass.Cpu, null, SensorKind.Load, "CPU Total"),
            ["GpuLoadSensor"] = Of(HardwareClass.Gpu, card, SensorKind.Load, "GPU Core"),
            ["CpuPowerSensor"] = Of(HardwareClass.Cpu, null, SensorKind.Power, "Package", "CPU Package"),
            ["GpuPowerSensor"] = Of(HardwareClass.Gpu, card, SensorKind.Power, "GPU Package"),
            ["VramUsedSensor"] = Of(HardwareClass.Gpu, card, SensorKind.Other, "GPU Memory Used"),
            ["VramTotalSensor"] = Of(HardwareClass.Gpu, card, SensorKind.Other, "GPU Memory Total"),
            ["CpuName"] = Short(all.FirstOrDefault(s => s.Raw.Class == HardwareClass.Cpu)?.Raw.Hardware ?? ""),
            ["GpuName"] = Short(card),
            ["Fan1Sensor"] = choice.Fan1 ?? "-",
            ["Fan2Sensor"] = choice.Fan2 ?? "-",
            ["Fan1Name"] = Safe(choice.Fan1Name),
            ["Fan2Name"] = Safe(choice.Fan2Name),
            ["Cooling"] = english ? "COOLING" : "RAFFREDDAMENTO",
            ["Network"] = english ? "NETWORK" : "RETE",
            ["Volume"] = "VOLUME",
            ["Muted"] = english ? "muted" : "muto",
            ["Free"] = english ? "free" : "liberi",
            ["Closed"] = english ? "Sensor Plus closed" : "Sensor Plus chiuso",
            ["Alarm"] = english ? "ALARM" : "ALLARME",
        };
        var parts = new HashSet<string>();
        if (gpu != null)
        {
            parts.Add("gpu");
        }
        for (int i = 0; i < 6; i++)
        {
            bool there = i < disks.Count;
            words["Disk" + (i + 1)] = there ? disks[i].Drive : "";
            words["Letter" + (i + 1)] = there ? disks[i].Drive[..1] : "";
            words["Disk" + (i + 1) + "Temp"] = there ? disks[i].Id : "-";
            if (there)
            {
                parts.Add("disk" + (i + 1));
            }
        }
        if (Find(choice.Fan1) != null)
        {
            parts.Add("fan1");
        }
        if (Find(choice.Fan2) != null)
        {
            parts.Add("fan2");
        }

        var files = new Dictionary<string, byte[]>();
        using var zip = new ZipArchive(models, ZipArchiveMode.Read, true);
        foreach (ZipArchiveEntry e in zip.Entries.Where(e => e.Name.Length > 0))
        {
            using Stream s = e.Open();
            using var m = new MemoryStream();
            s.CopyTo(m);
            files[e.FullName] = e.Name.EndsWith(".ini", StringComparison.OrdinalIgnoreCase)
                ? Unicode(Fill(Encoding.UTF8.GetString(m.ToArray()), words, parts))
                : e.Name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase) ? Unicode(Encoding.UTF8.GetString(m.ToArray())) : m.ToArray();
        }
        if (!parts.Contains("fan1") && !parts.Contains("fan2"))
        {
            files.Remove("Cooling/Cooling.ini");
        }
        return files;
    }

    /// <summary>What Rainmeter reads without mistakes: UTF-16 with its mark, Windows line ends.</summary>
    private static byte[] Unicode(string text) => [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(text.TrimStart('\uFEFF').ReplaceLineEndings("\r\n"))];

    private static string Fill(string text, Dictionary<string, string> words, HashSet<string> parts)
    {
        var b = new StringBuilder();
        string? skipping = null;
        foreach (string line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            Match m = Regex.Match(line, "^;<(/?)([a-z0-9]+)>$");
            if (m.Success)
            {
                string part = m.Groups[2].Value;
                if (m.Groups[1].Length == 0 && skipping == null && !parts.Contains(part))
                {
                    skipping = part;
                }
                else if (m.Groups[1].Length > 0 && skipping == part)
                {
                    skipping = null;
                }
                continue;
            }
            if (skipping == null)
            {
                b.Append(Regex.Replace(line, @"\{([A-Za-z0-9]+)\}", x => words.TryGetValue(x.Groups[1].Value, out string? w) ? w
                    : throw new InvalidDataException("dashboard: " + x.Value))).Append('\n');
            }
        }
        return b.ToString();
    }

    private static string Short(string hardware) => Safe(Regex.Replace(Names.ShortHardware(hardware), @"\s+(\d+-Core\s+)?Processor$", "")).ToUpperInvariant();

    /// <summary>Characters that mean something to Rainmeter are taken out.</summary>
    private static string Safe(string? s) => Regex.Replace(s ?? "", @"[\[\]#%""$\r\n]", "").Trim();

    /// <summary>
    /// The layout: everything open now stays, except skins that begin inside the area of the dashboard, on that monitor.
    /// </summary>
    public static (string Text, IReadOnlyList<string> Closed) MakeLayout(string rainmeterIni, int left, int top, IReadOnlySet<string> skins, IReadOnlyList<Area> monitors,
        Func<string, int, string, string?>? own = null)
    {
        List<(string Name, List<string> Lines)> sections = [("", [])];
        foreach (string l in rainmeterIni.TrimStart('\uFEFF').ReplaceLineEndings("\n").Split('\n'))
        {
            if (l.StartsWith('[') && l.TrimEnd().EndsWith(']'))
            {
                sections.Add((l.Trim()[1..^1], []));
            }
            else
            {
                sections[^1].Lines.Add(l);
            }
        }
        sections.RemoveAll(s => s.Name.StartsWith("SensorPlus\\", StringComparison.OrdinalIgnoreCase) && Places.Any(p => s.Name.EndsWith("\\" + p.Skin, StringComparison.OrdinalIgnoreCase)));
        var closed = new List<string>();
        foreach ((string name, List<string> lines) in sections.Skip(1).Where(s => !s.Name.Equals("Rainmeter", StringComparison.OrdinalIgnoreCase)))
        {
            string? Get(string key) => Value(lines, key);
            // never moved by the user: the place is the one written in the skin itself
            string? Place(string key) => Get(key) ?? own?.Invoke(name, int.TryParse(Get("Active"), out int file) ? file : 0, "Default" + key);
            // held by its middle or its end, a skin begins before the place written
            int before = (Place("AnchorY") ?? "0").Trim('0', '%', 'R', 'r') == "" ? 0 : 150;
            int active = lines.FindIndex(l => l.StartsWith("Active=", StringComparison.OrdinalIgnoreCase));
            if (active < 0 || Get("Active") is null or "0" || Position(Place("WindowX"), monitors, false) is not { } x || Position(Place("WindowY"), monitors, true) is not { } y)
            {
                continue;
            }
            if (x >= left + FirstColumn - 20 && x < left + Width && y >= top - 20 && y < top + Height + before)
            {
                lines[active] = "Active=0";
                closed.Add(name);
            }
        }
        var b = new StringBuilder();
        foreach ((string name, List<string> lines) in sections)
        {
            if (name.Length > 0)
            {
                b.Append('[').Append(name).Append("]\n");
            }
            string body = string.Join('\n', lines).Trim('\n');
            b.Append(body).Append(body.Length > 0 ? "\n\n" : name.Length > 0 ? "\n" : "");
        }
        foreach ((string skin, int x, int y, int level) in Places.Where(p => skins.Contains(p.Skin)))
        {
            b.Append($"[SensorPlus\\{skin}]\nActive=1\nWindowX={left + x}\nWindowY={top + y}\nClickThrough=0\nDraggable=0\nSnapEdges=0\nKeepOnScreen=0\nAlwaysOnTop={level}\nLoadOrder=0\n\n");
        }
        return (b.ToString().TrimEnd('\n').Replace("\n", "\r\n") + "\r\n", closed);
    }

    private static string? Value(IEnumerable<string> lines, string key) =>
        lines.FirstOrDefault(l => l.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))?[(key.Length + 1)..].Trim();

    /// <summary>An option written in the skin: "file" counts its .ini files in alphabetical order, from 1, as Rainmeter does.</summary>
    private static string? InSkin(string skinsFolder, string config, int file, string key)
    {
        string folder = Path.Combine(skinsFolder, config.Replace('\\', Path.DirectorySeparatorChar));
        if (!Directory.Exists(folder))
        {
            return null;
        }
        string[] files = Directory.GetFiles(folder, "*.ini").Order(StringComparer.OrdinalIgnoreCase).ToArray();
        return file >= 1 && file <= files.Length ? Value(File.ReadLines(files[file - 1]), key) : null;
    }

    /// <summary>
    /// Rainmeter's ways to say where a skin is: "120", "50%", "20R" (from the right or the bottom), "(#SCREENAREAWIDTH#-200)", the first three with "@2" for a monitor that
    /// is not the main one. A skin at the very end is taken as just inside. Null: not understood, and the skin is left alone.
    /// </summary>
    private static int? Position(string? text, IReadOnlyList<Area> monitors, bool vertical)
    {
        if (text is ['(', .., ')'] && monitors.Count > 0)
        {
            // a sum with the size of the main monitor, as the skins that come with Rainmeter have
            string sum = Regex.Replace(text, @"#(SCREENAREA|WORKAREA)(WIDTH|HEIGHT|X|Y)#", x => (x.Groups[2].Value.ToUpperInvariant() switch
            {
                "WIDTH" => monitors[0].Width,
                "HEIGHT" => monitors[0].Height,
                "X" => monitors[0].Left,
                _ => monitors[0].Top,
            }).ToString(System.Globalization.CultureInfo.InvariantCulture), RegexOptions.IgnoreCase);
            if (!Regex.IsMatch(sum, @"^[0-9+\-*/(). ]{1,200}$"))
            {
                return null;
            }
            try
            {
                using var table = new System.Data.DataTable { Locale = System.Globalization.CultureInfo.InvariantCulture };
                double value = Convert.ToDouble(table.Compute(sum, ""), System.Globalization.CultureInfo.InvariantCulture);
                return double.IsFinite(value) ? (int)Math.Clamp(value, -1e6, 1e6) : null;
            }
            catch (Exception e) when (e is System.Data.DataException or DivideByZeroException or OverflowException or InvalidCastException)
            {
                return null;
            }
        }
        Match m = Regex.Match(text ?? "", @"^(-?\d+(?:\.\d+)?)(%?)([RB]?)(?:@(\d+))?$", RegexOptions.IgnoreCase);
        if (!m.Success)
        {
            return null;
        }
        double v = double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        int number = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : 1;
        if (m.Groups[2].Length == 0 && m.Groups[3].Length == 0 && !m.Groups[4].Success)
        {
            return (int)v;
        }
        if (number < 1 || number > monitors.Count)
        {
            return null;
        }
        Area a = monitors[number - 1];
        (int start, int size) = vertical ? (a.Top, a.Height) : (a.Left, a.Width);
        double from = m.Groups[2].Length > 0 ? size * v / 100 : v;
        return start + (int)Math.Clamp(m.Groups[3].Length > 0 ? size - from : from, 0, size - 1);
    }

    /// <summary>Writes only what changed: Rainmeter keeps the fonts it uses open, and they cannot be written over.</summary>
    public static int Write(string folder, Dictionary<string, byte[]> files)
    {
        int written = 0;
        foreach ((string name, byte[] data) in files)
        {
            string path = Path.GetFullPath(Path.Combine(folder, name));
            if (!path.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                throw new InvalidDataException(name);
            }
            if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(data))
            {
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, data);
            written++;
        }
        return written;
    }

    /// <summary>
    /// Saves the layout of now under a name of its own, writes skins and layout. Returns the name of the saved one, or null when
    /// the dashboard was already open (what was there before it is saved already), and the skins it closes.
    /// </summary>
    public static (string? Saved, IReadOnlyList<string> Closed) Install(string rainmeterData, string skinsFolder, Dictionary<string, byte[]> files,
        int left, int top, DateTime now, bool english, IReadOnlyList<Area> monitors)
    {
        string ini = Path.Combine(rainmeterData, "Rainmeter.ini");
        string text = File.ReadAllText(ini);
        string? saved = null;
        if (!Regex.IsMatch(text, @"\[SensorPlus\\Planet\]\s*Active=[1-9]", RegexOptions.IgnoreCase))
        {
            saved = (english ? "Before Sensor Plus " : "Prima di Sensor Plus ") + now.ToString("yyyy-MM-dd HH.mm", System.Globalization.CultureInfo.InvariantCulture);
            string folder = Path.Combine(rainmeterData, "Layouts", saved);
            Directory.CreateDirectory(folder);
            File.Copy(ini, Path.Combine(folder, "Rainmeter.ini"), true);
        }
        Write(Path.Combine(skinsFolder, "SensorPlus"), files);
        var skins = Places.Select(p => p.Skin).Where(s => s != "Cooling" || files.ContainsKey("Cooling/Cooling.ini")).ToHashSet();
        (string layout, IReadOnlyList<string> closed) = MakeLayout(text, left, top, skins, monitors,
            (config, file, key) => InSkin(skinsFolder, config, file, key));
        string own = Path.Combine(rainmeterData, "Layouts", Layout);
        Directory.CreateDirectory(own);
        File.WriteAllText(Path.Combine(own, "Rainmeter.ini"), layout, Encoding.Unicode);
        return (saved, closed);
    }
}

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SensorPlus.Core;

/// <summary>Reads speedfansens.cfg (the user's own configuration) and matches it to the sensors found here.</summary>
public static partial class SpeedFanImport
{
    /// <summary>Thresholds SpeedFan gives to every temperature until somebody changes them: not a choice of the user.</summary>
    private const double FactoryWanted = 40;
    private const double FactoryWarning = 50;

    public static string DefaultFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "SpeedFan", "speedfansens.cfg");

    public sealed record Entry(SensorKind Kind, int Index, string Source, string Name, bool Active, double Offset,
        double? Wanted, double? Warning);

    public sealed record Line(Entry Entry, Reading? Match);

    public sealed record Result(IReadOnlyList<Line> Lines)
    {
        public int Matched => Lines.Count(l => l.Match != null);
    }

    [GeneratedRegex(@"^xxx (Temp|Fan|Volt) (\d+) from (.+)$")]
    private static partial Regex Header();

    public static IReadOnlyList<Entry> Parse(string path)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Parse(File.ReadAllLines(path, Encoding.GetEncoding(1252)));
    }

    /// <summary>The order of the entries is the order of SpeedFan's lists: the place of each one is counted per kind.</summary>
    public static IReadOnlyList<Entry> Parse(IEnumerable<string> lines)
    {
        var entries = new List<Entry>();
        var counts = new Dictionary<SensorKind, int>();
        (SensorKind kind, string source)? open = null;
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            Match m = Header().Match(line);
            if (m.Success)
            {
                SensorKind kind = m.Groups[1].Value switch
                {
                    "Temp" => SensorKind.Temperature,
                    "Fan" => SensorKind.Fan,
                    _ => SensorKind.Voltage,
                };
                open = (kind, m.Groups[3].Value.Trim());
                values.Clear();
            }
            else if (line.StartsWith("xxx end", StringComparison.Ordinal))
            {
                if (open is { } o)
                {
                    int index = counts.GetValueOrDefault(o.kind);
                    counts[o.kind] = index + 1;
                    entries.Add(new Entry(o.kind, index, o.source, values.GetValueOrDefault("name", ""),
                        !values.GetValueOrDefault("active", "true").Equals("false", StringComparison.OrdinalIgnoreCase),
                        Number(values, "offset") ?? 0, Number(values, "wanted"), Number(values, "warning")));
                }
                open = null;
            }
            else if (open != null && line.IndexOf('=') is var eq and > 0)
            {
                values[line[..eq].Trim()] = line[(eq + 1)..].Trim();
            }
        }
        return entries;
    }

    private static double? Number(Dictionary<string, string> v, string key) =>
        v.TryGetValue(key, out string? s)
        && double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : null;

    public static Result Match(IReadOnlyList<Entry> entries, IReadOnlyList<Reading> readings)
    {
        var free = readings.Where(r => r.Kind == SensorKind.Temperature && !Defaults.IsLimit(r)).ToList();
        var lines = new List<Line>();
        foreach (Entry e in entries)
        {
            Reading? hit = e.Kind == SensorKind.Temperature ? Find(e, free) : null;
            if (hit != null)
            {
                free.Remove(hit);
            }
            lines.Add(new Line(e, hit));
        }
        return new Result(lines);
    }

    /// <summary>Only disks (by model) and the NVIDIA card can be told for sure; the rest is left to the user.</summary>
    private static Reading? Find(Entry e, List<Reading> free)
    {
        if (e.Source.StartsWith("GeForce", StringComparison.OrdinalIgnoreCase))
        {
            return free.FirstOrDefault(r => r.Class == HardwareClass.Gpu
                && r.Hardware.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) && r.Name == "GPU Core");
        }
        string source = Squeeze(e.Source.StartsWith("NVMe ", StringComparison.Ordinal) ? e.Source[5..] : e.Source);
        if (source.Length < 6)
        {
            return null;
        }
        return free.FirstOrDefault(r =>
        {
            if (r.Class != HardwareClass.Storage)
            {
                return false;
            }
            // SpeedFan writes model + serial number for SATA, and the model cut at 16 characters for NVMe
            string model = Squeeze(r.Hardware);
            return model.Length >= 6 && (source.StartsWith(model, StringComparison.Ordinal) || model.StartsWith(source, StringComparison.Ordinal));
        });
    }

    private static string Squeeze(string s) =>
        string.Concat(s.Where(char.IsLetterOrDigit)).ToUpperInvariant();

    /// <summary>
    /// Names, hidden entries, offsets, changed thresholds, and above all the numbers: a sensor keeps the number it had in
    /// SpeedFan, so skins do not have to be touched. The other sensors take the numbers left free.
    /// </summary>
    /// <param name="numbers">False: names, offsets and thresholds only, every number stays as it is now.</param>
    public static void Apply(Result result, Settings settings, IReadOnlyList<Reading> readings, bool numbers)
    {
        if (numbers)
        {
            FreeNumbers(result, settings, readings);
        }
        foreach (Line l in result.Lines)
        {
            if (l.Match is not { } r)
            {
                continue;
            }
            SensorConfig c = settings.Sensors[r.Id];
            Entry e = l.Entry;
            if (e.Name.Length > 0)
            {
                c.Alias = e.Name;
            }
            c.Hidden = !e.Active;
            c.Offset = e.Offset;
            if (e.Wanted is { } wanted && e.Warning is { } warning && (wanted != FactoryWanted || warning != FactoryWarning))
            {
                c.Wanted = wanted;
                c.Warning = warning;
            }
            if (numbers)
            {
                c.NoSlot = e.Index >= SpeedFanLayout.Slots;
                c.Slot = c.NoSlot ? null : e.Index;
                c.SlotByHand = true;
            }
        }
        Defaults.AssignSlots(settings, readings);
    }

    private static void FreeNumbers(Result result, Settings settings, IReadOnlyList<Reading> readings)
    {
        HashSet<SensorKind> kinds = result.Lines.Where(l => l.Match != null).Select(l => l.Entry.Kind).ToHashSet();
        foreach (Reading r in readings.Where(r => kinds.Contains(r.Kind)))
        {
            settings.Sensors[r.Id].Slot = null;
        }
    }

    /// <summary>What would change, tried on a copy: sensor, number now, number after. Only the ones that move.</summary>
    public static IReadOnlyList<(Reading Sensor, int Now, int? After)> Moves(Result result, Settings settings, IReadOnlyList<Reading> readings)
    {
        var copy = new Settings { SlotRules = settings.SlotRules };
        foreach ((string id, SensorConfig c) in settings.Sensors)
        {
            copy.Sensors[id] = new SensorConfig { Id = id, Slot = c.Slot, NoSlot = c.NoSlot, SlotByHand = c.SlotByHand };
        }
        Apply(result, copy, readings, true);
        return readings
            .Where(r => settings.Sensors[r.Id].Slot is { } now && copy.Sensors[r.Id].Slot != now)
            .Select(r => (r, settings.Sensors[r.Id].Slot!.Value, copy.Sensors[r.Id].Slot))
            .OrderBy(m => m.Item2).ToList();
    }
}

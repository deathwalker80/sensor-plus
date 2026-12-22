using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace SensorPlus.Core;

/// <summary>A value AIDA64 shows to other programs.</summary>
public sealed record AidaValue(string Id, string Label, SensorKind Kind, double Value);

/// <summary>What AIDA64 shares in memory, when its user allows it in the preferences.</summary>
public static class Aida
{
    public const string MapName = "AIDA64_SensorValues";

    /// <summary>Null: AIDA64 is closed, or does not share.</summary>
    public static string? Text()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }
        try
        {
            using MemoryMappedFile map = MemoryMappedFile.OpenExisting(MapName, MemoryMappedFileRights.Read);
            using MemoryMappedViewStream view = map.CreateViewStream(0, 0, MemoryMappedFileAccess.Read);
            var bytes = new byte[Math.Min(view.Length, 1 << 20)];
            int n = view.ReadAtLeast(bytes, bytes.Length, false);
            return Decode(bytes.AsSpan(0, n));
        }
        catch (Exception e) when (e is FileNotFoundException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>One byte a letter in the versions up to 7.65, two in the later ones.</summary>
    public static string Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > 1 && bytes[0] != 0 && bytes[1] == 0)
        {
            string wide = Encoding.Unicode.GetString(bytes[..(bytes.Length & ~1)]);
            int stop = wide.IndexOf('\0');
            return stop < 0 ? wide : wide[..stop];
        }
        int end = bytes.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? bytes : bytes[..end]);
    }

    /// <summary>"&lt;temp&gt;&lt;id&gt;TCPU&lt;/id&gt;&lt;label&gt;CPU&lt;/label&gt;&lt;value&gt;45&lt;/value&gt;&lt;/temp&gt;", one after the other.</summary>
    public static List<AidaValue> Parse(string text)
    {
        var l = new List<AidaValue>();
        foreach (Match m in Regex.Matches(text, @"<(sys|temp|fan|volt|pwr)><id>(.*?)</id><label>(.*?)</label><value>(.*?)</value></\1>", RegexOptions.Singleline))
        {
            string id = WebUtility.HtmlDecode(m.Groups[2].Value).Trim();
            SensorKind? kind = m.Groups[1].Value switch
            {
                "temp" => SensorKind.Temperature,
                "fan" => SensorKind.Fan,
                "volt" => SensorKind.Voltage,
                "pwr" => SensorKind.Power,
                _ => Regex.IsMatch(id, @"^S(CPU|GPU\d?)UTI$") ? SensorKind.Load : null,
            };
            string value = m.Groups[4].Value.Trim().Replace(',', '.');
            if (kind is { } k && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v))
            {
                l.Add(new AidaValue(id, WebUtility.HtmlDecode(m.Groups[3].Value).Trim(), k, v));
            }
        }
        return l;
    }
}

/// <summary>One sensor read by both programs. Ours and Theirs are averages.</summary>
public sealed record Pair(string Id, string Name, string Theirs, SensorKind Kind, string Unit, double Mine, double Other, double Swing, bool Sure)
{
    public double Gap => Other - Mine;

    /// <summary>Within what the two programs can differ by reading at different moments and rounding.</summary>
    public bool Agree => Math.Abs(Gap) <= Tolerance(Kind, Other);

    /// <summary>A gap that stays the same is worth a correction; one that comes and goes is not.</summary>
    public bool Correctable => Sure && !Agree && Kind is SensorKind.Temperature or SensorKind.Voltage && Sure && !Agree && Swing <= Math.Max(Tolerance(Kind, Other), Math.Abs(Gap) * .35);

    public static double Tolerance(SensorKind kind, double value) => kind switch
    {
        SensorKind.Temperature => 1.5,
        SensorKind.Voltage => Math.Max(.012, Math.Abs(value) * .01),
        SensorKind.Fan => Math.Max(30, Math.Abs(value) * .03),
        SensorKind.Power => Math.Max(4, Math.Abs(value) * .1),
        _ => 6,
    };
}

/// <summary>Puts side by side the readings of the two programs for a while, and finds which sensor is which.</summary>
public sealed class Comparison
{
    public const int Enough = 20;
    private const int Most = 120;
    private readonly Dictionary<string, (SensorState Last, Queue<double> Values)> _ours = [];
    private readonly Dictionary<string, (AidaValue Last, Queue<double> Values)> _theirs = [];

    public int Samples { get; private set; }

    public void Clear()
    {
        _ours.Clear();
        _theirs.Clear();
        Samples = 0;
    }

    public void Add(IReadOnlyList<SensorState> ours, IReadOnlyList<AidaValue> theirs)
    {
        Samples++;
        foreach (SensorState s in ours.Where(s => s.Value.HasValue && !Defaults.IsLimit(s.Raw)))
        {
            Queue<double> q = _ours.TryGetValue(s.Raw.Id, out var o) ? o.Values : new Queue<double>();
            q.Enqueue(s.Value!.Value);
            Trim(q);
            _ours[s.Raw.Id] = (s, q);
        }
        foreach (AidaValue a in theirs)
        {
            Queue<double> q = _theirs.TryGetValue(a.Id, out var o) ? o.Values : new Queue<double>();
            q.Enqueue(a.Value);
            Trim(q);
            _theirs[a.Id] = (a, q);
        }

        static void Trim(Queue<double> q)
        {
            if (q.Count > Most)
            {
                q.Dequeue();
            }
        }
    }

    /// <summary>Words that say which part a sensor belongs to.</summary>
    private static HashSet<string> Words(params string[] texts)
    {
        string all = string.Join(' ', texts).ToLowerInvariant().Replace("mainboard", "motherboard").Replace("scheda madre", "motherboard").Replace("hotspot", "hot spot").Replace("diode", "").Replace("utilization", "total");
        all = Regex.Replace(all, @"(?<=\d) (?=v\b)", "");
        return Regex.Matches(all, @"[a-z]{3,}|[a-z]*\d+[a-z0-9]*").Select(m => m.Value)
            .Where(w => w is not ("temperature" or "fan" or "core" or "the" or "nvidia" or "geforce" or "amd" or "asus" or "ssd" or "package" or "sensor" or "ventola" or "tdie" or "ryzen")).ToHashSet();
    }

    private static bool Fits(SensorState s, AidaValue a)
    {
        string id = a.Id.ToUpperInvariant();
        bool gpu = id.Contains("GPU");
        bool disk = id.Contains("HDD") || id.Contains("SSD");
        return s.Raw.Kind == a.Kind && (gpu ? s.Raw.Class == HardwareClass.Gpu : s.Raw.Class != HardwareClass.Gpu) && disk == (s.Raw.Class == HardwareClass.Storage)
            && (!id.Contains("CPU") || s.Raw.Class is HardwareClass.Cpu or HardwareClass.Motherboard);
    }

    public List<Pair> Pairs()
    {
        var all = new List<(double Cost, Pair Pair, string Other)>();
        foreach ((AidaValue a, Queue<double> av) in _theirs.Values)
        {
            foreach ((SensorState s, Queue<double> sv) in _ours.Values.Where(o => Fits(o.Last, a)))
            {
                double mine = sv.Average();
                double other = av.Average();
                double unit = Pair.Tolerance(a.Kind, other);
                double gap = Math.Abs(mine - other) / unit;
                // the same ups and downs: the readings are taken together
                double[] gaps = sv.TakeLast(Math.Min(sv.Count, av.Count)).Zip(av.TakeLast(Math.Min(sv.Count, av.Count)), (x, y) => y - x).ToArray();
                double middle = gaps.Average();
                double swing = Math.Sqrt(gaps.Average(g => (g - middle) * (g - middle)));
                HashSet<string> words = Words(s.Name, s.Raw.Name, s.Raw.Hardware);
                HashSet<string> labels = Words(a.Label);
                int common = labels.Count(words.Contains);
                bool sure = labels.Count > 0 && common == labels.Count;
                if (gap > 12 || (mine == 0) != (other == 0))
                {
                    continue;
                }
                double cost = gap + swing / unit * 2 - common * 2.5 + (labels.Count - common) * .8 + (s.Config.Hidden ? 4 : 0);
                all.Add((cost, new Pair(s.Raw.Id, s.Name, a.Label, a.Kind, s.Raw.Unit, mine, other, swing, sure), a.Id));
            }
        }
        var ours = new HashSet<string>();
        var theirs = new HashSet<string>();
        var found = new List<Pair>();
        foreach ((_, Pair p, string other) in all.OrderBy(x => x.Cost))
        {
            if (!ours.Contains(p.Id) && !theirs.Contains(other))
            {
                ours.Add(p.Id);
                theirs.Add(other);
                found.Add(p);
            }
        }
        return found.OrderBy(p => p.Kind).ThenByDescending(p => p.Sure).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}

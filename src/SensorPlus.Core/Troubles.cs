using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace SensorPlus.Core;

/// <summary>
/// Something of the hardware that got worse, one for each day, part and kind. Code: "whea-cpu", "whea-memory", "whea-pcie", "whea-other",
/// "disk-damage", "disk-spare", "disk-life". Name: the disk. Severe: Windows could not put it right.
/// </summary>
public sealed record Trouble(DateTime Time, string Code, string Name, double? From = null, double? To = null, int Count = 1, bool Severe = false)
{
    public bool OfDisk => Code.StartsWith("disk-", StringComparison.Ordinal);
}

/// <summary>What Windows writes when the processor, the memory or a card reports an error, also one that was corrected on the fly.</summary>
public static class HardwareErrors
{
    private const string Provider = "Provider[@Name='Microsoft-Windows-WHEA-Logger']";
    private const int Most = 500;

    /// <summary>Critical, error, warning. The other lines only say that the service has started.</summary>
    public const string Query = "*[System[" + Provider + " and (Level=1 or Level=2 or Level=3)]]";
    public const string LastMonth = "*[System[" + Provider + " and (Level=1 or Level=2 or Level=3) and TimeCreated[timediff(@SystemTime) <= 2592000000]]]";

    /// <summary>From the lines: a bad slot can write thousands of them, here they are one for each day and part.</summary>
    public static List<Trouble> Group(IEnumerable<string> newestFirst)
    {
        var found = new Dictionary<(DateTime, string, bool), Trouble>();
        foreach (string xml in newestFirst.Take(Most))
        {
            try
            {
                XElement root = XElement.Parse(xml);
                XNamespace n = root.Name.Namespace;
                XElement? system = root.Element(n + "System");
                if (!DateTime.TryParse(system?.Element(n + "TimeCreated")?.Attribute("SystemTime")?.Value, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime utc))
                {
                    continue;
                }
                DateTime time = utc.ToLocalTime();
                string code = system!.Element(n + "EventID")?.Value switch
                {
                    "16" or "17" => "whea-pcie",
                    "18" or "19" => "whea-cpu",
                    "46" or "47" => "whea-memory",
                    _ => "whea-other",
                };
                bool severe = system.Element(n + "Level")?.Value is "1" or "2";
                var key = (time.Date, code, severe);
                found[key] = found.TryGetValue(key, out Trouble? t) ? t with { Count = t.Count + 1 } : new Trouble(time, code, "", Severe: severe);
            }
            catch (XmlException)
            {
                // a line that cannot be read is skipped
            }
        }
        return found.Values.OrderByDescending(t => t.Time).ToList();
    }

    /// <summary>What the user has not been told yet: a serious one always, the corrected ones once a day.</summary>
    public static List<Trouble> Unseen(IEnumerable<Trouble> all, DateTime? seen, DateTime now) =>
        all.Where(t => t.Severe || seen == null ? t.Time > (seen ?? now.AddDays(-7)) : t.Time.Date > seen.Value.Date).ToList();
}

/// <summary>Numbers of a disk that only get worse. Damage: blocks replaced, waiting or unreadable. Key: tells apart two disks of the same model.</summary>
public sealed record DiskWear(string Key, double? Life, double? Spare, long? Damage)
{
    internal bool Known => Life != null || Spare != null || Damage != null;

    internal bool NotBetterThan(DiskWear o) => (Life ?? 0) <= (o.Life ?? 0) && (Spare ?? 0) <= (o.Spare ?? 0) && (Damage ?? 0) >= (o.Damage ?? 0);
}

/// <summary>
/// Compares each disk with itself of before. The file gets a line only when a number changes: a few lines a year.
/// "seconds since 1970;id;key;life;spare;damage;name"
/// </summary>
public sealed class DiskTrend(string folder)
{
    private static readonly double[] LifeSteps = [20, 10, 5];

    private readonly Dictionary<string, DiskWear> _settled = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DiskWear> _waiting = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Trouble> _troubles = new(StringComparer.OrdinalIgnoreCase);
    private bool _read;

    private string Path => System.IO.Path.Combine(folder, "disks.csv");

    public IReadOnlyList<Trouble> Troubles => [.. _troubles.Values];

    /// <summary>Call it about once a minute: a number counts at the second time, a disk that answers badly once is not worse. Gives what is new.</summary>
    public List<Trouble> Look(IReadOnlyList<DiskState> disks, DateTime now, bool write)
    {
        if (!_read)
        {
            _read = true;
            Load();
        }
        var fresh = new List<Trouble>();
        foreach (DiskState d in disks)
        {
            if (d.Wear is not { Known: true } wear)
            {
                continue;
            }
            string id = d.Id + ";" + wear.Key;
            DiskWear? before = _settled.GetValueOrDefault(id);
            if (wear == before)
            {
                _waiting.Remove(id);
                continue;
            }
            bool again = _waiting.TryGetValue(id, out DiskWear? last) && (wear == last || (before != null && wear.NotBetterThan(last) && last.NotBetterThan(before)));
            _waiting[id] = wear;
            if (!again)
            {
                continue;
            }
            _waiting.Remove(id);
            string name = (d.Drive == null ? "" : d.Drive + " ") + d.Model;
            fresh.AddRange(Settle(id, name, wear, now));
            if (write)
            {
                Directory.CreateDirectory(folder);
                File.AppendAllText(Path, string.Create(CultureInfo.InvariantCulture,
                    $"{new DateTimeOffset(now.ToUniversalTime()).ToUnixTimeSeconds()};{id};{wear.Life};{wear.Spare};{wear.Damage};{name.Replace('\n', ' ')}\n"));
            }
        }
        return fresh;
    }

    private List<Trouble> Settle(string id, string name, DiskWear now, DateTime time)
    {
        var fresh = new List<Trouble>();
        void Add(string code, double from, double to)
        {
            // the same disk, on the same day, for the same reason: one
            string key = id + code + time.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            bool known = _troubles.TryGetValue(key, out Trouble? t);
            _troubles[key] = known ? t! with { Time = time, To = to } : new Trouble(time, code, name, from, to);
            if (!known)
            {
                fresh.Add(_troubles[key]);
            }
        }
        if (_settled.TryGetValue(id, out DiskWear? before))
        {
            if (before.Damage is { } d0 && now.Damage is { } d1 && d1 > d0)
            {
                Add("disk-damage", d0, d1);
            }
            if (before.Spare is { } s0 && now.Spare is { } s1 && Math.Floor(s1 / 10) < Math.Floor(s0 / 10))
            {
                Add("disk-spare", s0, s1);
            }
            if (before.Life is { } l0 && now.Life is { } l1 && LifeSteps.Any(x => l0 > x && l1 <= x))
            {
                Add("disk-life", l0, l1);
            }
        }
        _settled[id] = now;
        return fresh;
    }

    private void Load()
    {
        if (!File.Exists(Path))
        {
            return;
        }
        foreach (string l in File.ReadLines(Path))
        {
            string[] p = l.Split(';', 7);
            if (p.Length == 7 && long.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out long t))
            {
                double? Of(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;
                Settle(p[1] + ";" + p[2], p[6], new DiskWear(p[2], Of(p[3]), Of(p[4]), (long?)Of(p[5])), DateTimeOffset.FromUnixTimeSeconds(t).LocalDateTime);
            }
        }
    }
}

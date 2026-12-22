using System.Globalization;
using System.Text;

namespace SensorPlus.Core;

public readonly record struct HistoryPoint(DateTime Time, double Average, double Min, double Max);

/// <summary>
/// One text file a day (UTC) with a line a minute for each sensor: "minutes since 1970;number;average;min;max". The number
/// stands for the sensor named by an earlier line "#number;id". Text on purpose: it can be read without this program.
/// </summary>
public sealed class HistoryStore(string folder)
{
    private sealed class Sum
    {
        public double Total;
        public int Count;
        public double Min = double.MaxValue;
        public double Max = double.MinValue;
    }

    private readonly Dictionary<string, Sum> _minute = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, int> _numbers = new(StringComparer.OrdinalIgnoreCase);
    private long _now = -1;
    private string _file = "";

    public string Folder => folder;

    public static bool Worth(SensorState s) => s.Config.Pinned || (!s.Config.Hidden
        && (s.Raw.Kind is SensorKind.Temperature or SensorKind.Fan
            || (s.Raw.Kind == SensorKind.Power && s.Raw.Name.Contains("Package"))
            || (s.Raw.Kind == SensorKind.Load && s.Raw.Name is "CPU Total" or "GPU Core")));

    private static long Minute(DateTime t) => new DateTimeOffset(t.ToUniversalTime()).ToUnixTimeSeconds() / 60;

    private string FileOf(long minute) => Path.Combine(folder,
        DateTimeOffset.FromUnixTimeSeconds(minute * 60).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".csv");

    /// <summary>From the reading thread only. Writes when a minute is over.</summary>
    public void Add(IReadOnlyList<SensorState> sensors, DateTime time, int days)
    {
        long minute = Minute(time);
        if (minute != _now)
        {
            Flush(days);
            _now = minute;
        }
        foreach (SensorState s in sensors)
        {
            if (s.Value is not { } v || !Worth(s))
            {
                continue;
            }
            if (!_minute.TryGetValue(s.Raw.Id, out Sum? sum))
            {
                _minute[s.Raw.Id] = sum = new Sum();
            }
            sum.Total += v;
            sum.Count++;
            sum.Min = Math.Min(sum.Min, v);
            sum.Max = Math.Max(sum.Max, v);
        }
    }

    public void Flush(int days)
    {
        if (_minute.Count == 0)
        {
            return;
        }
        string file = FileOf(_now);
        if (file != _file)
        {
            Directory.CreateDirectory(folder);
            Prune(days);
            _numbers = File.Exists(file) ? Numbers(File.ReadLines(file)).ToDictionary(x => x.Value, x => x.Key, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            _file = file;
        }
        var b = new StringBuilder();
        foreach ((string id, Sum s) in _minute)
        {
            if (!_numbers.TryGetValue(id, out int n))
            {
                _numbers[id] = n = _numbers.Count == 0 ? 0 : _numbers.Values.Max() + 1;
                b.Append(CultureInfo.InvariantCulture, $"#{n};{id}\n");
            }
            b.Append(CultureInfo.InvariantCulture, $"{_now};{n};{s.Total / s.Count:0.###};{s.Min:0.###};{s.Max:0.###}\n");
        }
        _minute.Clear();
        File.AppendAllText(file, b.ToString());
    }

    private void Prune(int days)
    {
        foreach (string f in Directory.EnumerateFiles(folder, "????-??-??.csv"))
        {
            if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime day)
                && day < DateTime.UtcNow.Date.AddDays(-days))
            {
                File.Delete(f);
            }
        }
    }

    private static Dictionary<int, string> Numbers(IEnumerable<string> lines)
    {
        var numbers = new Dictionary<int, string>();
        foreach (string l in lines)
        {
            int at = l.IndexOf(';');
            if (l.StartsWith('#') && at > 1 && int.TryParse(l.AsSpan(1, at - 1), NumberStyles.None, CultureInfo.InvariantCulture, out int n))
            {
                numbers[n] = l[(at + 1)..];
            }
        }
        return numbers;
    }

    /// <summary>The minutes from one time to another, put together so that they are about "points" at most. Any thread.</summary>
    public Dictionary<string, List<HistoryPoint>> Read(IReadOnlyCollection<string> ids, DateTime from, DateTime to, int points)
    {
        long first = Minute(from);
        long last = Minute(to);
        long step = Math.Max(1, (long)Math.Ceiling((last - first + 1) / (double)points));
        var sums = ids.ToDictionary(id => id, _ => new SortedDictionary<long, Sum>(), StringComparer.OrdinalIgnoreCase);
        for (long day = first / 1440; day <= last / 1440; day++)
        {
            string file = FileOf(day * 1440);
            if (!File.Exists(file))
            {
                continue;
            }
            var wanted = new Dictionary<int, SortedDictionary<long, Sum>>();
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } l)
            {
                if (l.StartsWith('#'))
                {
                    foreach ((int n, string id) in Numbers([l]))
                    {
                        if (sums.TryGetValue(id, out SortedDictionary<long, Sum>? s))
                        {
                            wanted[n] = s;
                        }
                    }
                    continue;
                }
                string[] p = l.Split(';');
                // a line cut by a power failure is skipped
                if (p.Length != 5 || !long.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out long minute) || minute < first || minute > last
                    || !int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                    || !wanted.TryGetValue(number, out SortedDictionary<long, Sum>? target)
                    || !Number(p[2], out double average) || !Number(p[3], out double min) || !Number(p[4], out double max))
                {
                    continue;
                }
                long bucket = first + (minute - first) / step * step;
                if (!target.TryGetValue(bucket, out Sum? sum))
                {
                    target[bucket] = sum = new Sum();
                }
                sum.Total += average;
                sum.Count++;
                sum.Min = Math.Min(sum.Min, min);
                sum.Max = Math.Max(sum.Max, max);
            }
        }
        return sums.ToDictionary(x => x.Key, x => x.Value.Select(s => new HistoryPoint(
            DateTimeOffset.FromUnixTimeSeconds(s.Key * 60).LocalDateTime, s.Value.Total / s.Value.Count, s.Value.Min, s.Value.Max)).ToList(),
            StringComparer.OrdinalIgnoreCase);
    }

    private static bool Number(string s, out double v) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    /// <summary>A line a minute, a column for each sensor, written as the spreadsheet of this PC expects it.</summary>
    public string Export(IReadOnlyList<(string Id, string Name)> sensors, DateTime from, DateTime to, CultureInfo culture)
    {
        Dictionary<string, List<HistoryPoint>> data = Read(sensors.Select(s => s.Id).ToList(), from, to, int.MaxValue);
        string sep = culture.TextInfo.ListSeparator;
        string Text(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
        var rows = new SortedDictionary<DateTime, double?[]>();
        for (int i = 0; i < sensors.Count; i++)
        {
            foreach (HistoryPoint p in data[sensors[i].Id])
            {
                if (!rows.TryGetValue(p.Time, out double?[]? row))
                {
                    rows[p.Time] = row = new double?[sensors.Count];
                }
                row[i] = p.Average;
            }
        }
        var b = new StringBuilder("\"\"" + sep + string.Join(sep, sensors.Select(s => Text(s.Name))) + "\r\n");
        foreach ((DateTime t, double?[] row) in rows)
        {
            b.Append(t.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append(sep)
                .AppendJoin(sep, row.Select(v => v?.ToString("0.##", culture) ?? "")).Append("\r\n");
        }
        return b.ToString();
    }

    private string AlarmFile => Path.Combine(folder, "alarms.csv");

    public void Write(AlarmEvent e)
    {
        Directory.CreateDirectory(folder);
        File.AppendAllText(AlarmFile, string.Create(CultureInfo.InvariantCulture,
            $"{new DateTimeOffset(e.Time.ToUniversalTime()).ToUnixTimeSeconds()};{(e.Begins ? 1 : 0)};{e.Kind};{e.Unit};{e.Value};{e.Limit};{(e.TooLow ? 1 : 0)};{e.Id};{e.Name.Replace('\n', ' ')}\n"));
    }

    /// <summary>The last alarms, newest first.</summary>
    public IReadOnlyList<AlarmEvent> Alarms(int count)
    {
        if (!File.Exists(AlarmFile))
        {
            return [];
        }
        var list = new List<AlarmEvent>();
        foreach (string l in File.ReadLines(AlarmFile).TakeLast(count).Reverse())
        {
            string[] p = l.Split(';', 9);
            if (p.Length == 9 && long.TryParse(p[0], out long t) && Enum.TryParse(p[2], out SensorKind kind) && Number(p[5], out double limit))
            {
                list.Add(new AlarmEvent(DateTimeOffset.FromUnixTimeSeconds(t).LocalDateTime, p[1] == "1", p[7], p[8], kind, p[3],
                    Number(p[4], out double v) ? v : null, limit, p[6] == "1"));
            }
        }
        return list;
    }
}

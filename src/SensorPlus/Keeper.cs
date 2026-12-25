using System.Diagnostics;
using System.Runtime.InteropServices;
using SensorPlus.Core;

namespace SensorPlus;

/// <summary>What happens at every reading even with the window closed: history, alarms, fans.</summary>
internal sealed class Keeper : IDisposable
{
    private readonly Engine _engine;
    private readonly AlarmWatch _watch = new();
    private readonly object _lock = new();
    private int _days;
    private DateTime _quietUntil = DateTime.MinValue;
    private DateTime _sounded = DateTime.MinValue;

    /// <summary>Next time the history is asked what it teaches. Not at the start, when there is already a lot to do.</summary>
    private DateTime _learn = DateTime.UtcNow + FirstLesson;

    public static TimeSpan FirstLesson { get; } = TimeSpan.FromMinutes(5);

    public HistoryStore History { get; }
    public FanControl Fans { get; }

    /// <summary>On the reading thread: alarms begun, ended or still there.</summary>
    public event Action? Alarmed;

    public string? HistoryProblem { get; private set; }

    public Keeper(Engine engine, string? folder = null)
    {
        _engine = engine;
        History = new HistoryStore(folder ?? Path.Combine(Settings.DefaultFolder, "history"));
        Fans = new FanControl(() => new ProcessStartInfo(Environment.ProcessPath!, "--fans"));
        engine.Updated += Look;
    }

    public IReadOnlyList<AlarmEvent> Active
    {
        get
        {
            lock (_lock)
            {
                return _watch.Active.ToList();
            }
        }
    }

    public bool Quiet => DateTime.Now < _quietUntil;

    public void QuietFor(TimeSpan time) => _quietUntil = DateTime.Now + time;

    private void Look(Snapshot s)
    {
        if (s.Sensors.Count == 0)
        {
            return;
        }
        (int days, bool sound, int interval, Dictionary<string, (string, List<FanPoint>)> fans) = _engine.Ask(x => (x.HistoryDays, x.AlarmSound, x.IntervalSeconds,
            x.FanControl ? x.Fans.Where(f => f.Value.Enabled && f.Value.Source != null && s.Sensors.Any(o => o.Raw.Id == f.Key && !Defaults.IsPump(o.Raw.Name)))
                .ToDictionary(f => f.Key, f => (f.Value.Source!, FanCurve.Clean(f.Value.Points)), StringComparer.OrdinalIgnoreCase) : []));
        // the fans first: nothing that goes wrong with files or windows may hold them back
        Fans.Update(s.Sensors, fans, interval);
        IReadOnlyList<AlarmEvent> events;
        bool active;
        lock (_lock)
        {
            events = _watch.Look(s.Sensors, s.Time);
            active = _watch.Active.Any();
        }
        try
        {
            _days = days;
            if (days > 0)
            {
                History.Add(s.Sensors, s.Time, days);
            }
            foreach (AlarmEvent e in events)
            {
                History.Write(e);
            }
            HistoryProblem = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            HistoryProblem = e.Message;
        }
        if (days > 0 && !s.Playing && DateTime.UtcNow >= _learn)
        {
            _learn = DateTime.UtcNow + TimeSpan.FromHours(6);
            new Thread(() => Learn(s)) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "Habits" }.Start();
        }
        if (active && sound && !Quiet && (events.Any(e => e.Begins) || DateTime.Now - _sounded > TimeSpan.FromMinutes(1)) && OperatingSystem.IsWindows())
        {
            _sounded = DateTime.Now;
            MessageBeep(0x30);
        }
        if (events.Count > 0)
        {
            Alarmed?.Invoke();
        }
    }

    private void Learn(Snapshot s)
    {
        try
        {
            if (Habits.Look(s.Sensors, s.Time, (ids, from, to) => History.Read(ids, from, to, int.MaxValue)) is { } change)
            {
                _engine.Change(change);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // files in use: at the next time
        }
    }

    [DllImport("user32.dll")]
    private static extern bool MessageBeep(uint type);

    public void Dispose()
    {
        _engine.Updated -= Look;
        Fans.Dispose();
        try
        {
            History.Flush(_days);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // the last minute is lost
        }
    }
}

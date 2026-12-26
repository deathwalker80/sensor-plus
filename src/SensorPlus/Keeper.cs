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

    private readonly Rescue _rescue = new();
    private readonly DiskTrend _disks;
    private EventLog.Watch? _errors;
    private int _errorsWritten = 1;
    private IReadOnlyList<Trouble> _hardware = [];
    private readonly List<Trouble> _untold = [];
    private DateTime _minute = DateTime.UtcNow + TimeSpan.FromSeconds(30);

    /// <summary>What got worse in the last month, newest first.</summary>
    public IReadOnlyList<Trouble> Troubles { get; private set; } = [];

    /// <summary>Something got worse since the user was last told. Never during a game.</summary>
    public event Action<IReadOnlyList<Trouble>>? Worse;

    /// <summary>The count before turning the PC off begins, or ends (null).</summary>
    public event Action<Countdown?>? Rescuing;

    public sealed record Countdown(string Pump, double Temperature, DateTime Off, string? Problem);

    /// <summary>On the reading thread: alarms begun, ended or still there.</summary>
    public event Action? Alarmed;

    /// <summary>Windows itself is closing the session: the shutdown must go on.</summary>
    public bool Closing { get; set; }

    public string? HistoryProblem { get; private set; }

    public Keeper(Engine engine, string? folder = null)
    {
        _engine = engine;
        History = new HistoryStore(folder ?? Path.Combine(Settings.DefaultFolder, "history"));
        _disks = new DiskTrend(History.Folder);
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
        Guard(s);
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
        if (DateTime.UtcNow >= _minute)
        {
            _minute = DateTime.UtcNow + TimeSpan.FromMinutes(1);
            Compare(s, days > 0);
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

    private void Guard(Snapshot s)
    {
        (bool on, int at) = _engine.Ask(x => (x.Rescue, x.RescueAt));
        RescueStep step;
        Countdown? count = null;
        lock (_rescue)
        {
            step = _rescue.Look(s, on, at);
            if (step == RescueStep.Begin)
            {
                string? problem = Power.Off(Rescue.Count, L.T($"Sensor Plus: {_rescue.Pump} ferma, CPU a {_rescue.Temperature:0} gradi. Il PC si spegne.",
                    $"Sensor Plus: {_rescue.Pump} has stopped, CPU at {_rescue.Temperature:0} degrees. The PC turns off."));
                if (OperatingSystem.IsWindows())
                {
                    MessageBeep(0x10);
                }
                count = new Countdown(_rescue.Pump, _rescue.Temperature, DateTime.Now.AddSeconds(Rescue.Count), problem);
            }
            else if (step == RescueStep.End)
            {
                Power.Cancel();
            }
        }
        if (step != RescueStep.None)
        {
            Rescuing?.Invoke(count);
        }
    }

    /// <summary>For the preview tool.</summary>
    internal void Pretend(IReadOnlyList<Trouble> troubles) => Troubles = troubles;

    /// <summary>The user wants the PC on.</summary>
    public string? StopRescue()
    {
        lock (_rescue)
        {
            _rescue.Refuse();
            return Power.Cancel();
        }
    }

    /// <summary>Once a minute: numbers already read, and the log of Windows only if it has something new.</summary>
    private void Compare(Snapshot s, bool write)
    {
        try
        {
            _untold.AddRange(_disks.Look(s.Disks, s.Time, write));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            HistoryProblem = e.Message;
        }
        if (OperatingSystem.IsWindows() && Interlocked.Exchange(ref _errorsWritten, 0) == 1)
        {
            _errors ??= new EventLog.Watch(HardwareErrors.Query, () => Interlocked.Exchange(ref _errorsWritten, 1));
            _hardware = HardwareErrors.Group(EventLog.Read(HardwareErrors.LastMonth));
        }
        Troubles = [.. _hardware.Concat(_disks.Troubles).Where(t => t.Time > s.Time.AddDays(-30)).OrderByDescending(t => t.Time)];
        if (s.Playing)
        {
            return;
        }
        DateTime? seen = _engine.Ask(x => x.TroublesSeen);
        List<Trouble> news = HardwareErrors.Unseen(_hardware, seen, s.Time);
        if (news.Count > 0)
        {
            _engine.Change(x => x.TroublesSeen = news.Max(t => t.Time));
        }
        news.AddRange(_untold);
        _untold.Clear();
        if (news.Count > 0)
        {
            Worse?.Invoke(news);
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
        _errors?.Dispose();
        lock (_rescue)
        {
            if (_rescue.Counting && !Environment.HasShutdownStarted && !Closing)
            {
                Power.Cancel();
            }
        }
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

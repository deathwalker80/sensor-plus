using System.ComponentModel;

namespace SensorPlus.Core;

public enum BlockState
{
    Off,
    Publishing,
    NameInUse,
    Failed,
}

public sealed record Snapshot(IReadOnlyList<SensorState> Sensors, DateTime Time, BlockState SpeedFan, BlockState Plugin,
    string? Problem, bool DriverReady = true)
{
    public IReadOnlyList<DiskState> Disks { get; init; } = [];

    /// <summary>Seconds to the next reading.</summary>
    public double Pause { get; init; } = 1;

    /// <summary>The chip of the fans does not answer: its sensors have no value.</summary>
    public bool Shut { get; init; }

    /// <summary>Read slowly, because a game runs.</summary>
    public bool Playing { get; init; }
}

/// <summary>Reads on its own thread, applies the user's choices, publishes the two blocks, tells who listens.</summary>
public sealed class Engine : IDisposable
{
    private sealed class Range
    {
        public double Min = double.MaxValue;
        public double Max = double.MinValue;
        public SensorState? Last;
        public double Offset;
    }

    private readonly ISensorSource _source;
    private readonly Settings _settings;
    private readonly string _settingsPath;
    private readonly Dictionary<string, Range> _ranges = new(StringComparer.OrdinalIgnoreCase);
    private readonly AutoResetEvent _wake = new(false);
    private readonly object _lock = new();
    private readonly object _hardware = new();
    private Thread? _thread;
    private volatile bool _stop;
    private SharedBlock? _speedFan;
    private SharedBlock? _plugin;
    private readonly PluginLayout.Writer _writer = new();
    private HashSet<string> _alarmed = [];
    private DateTime _watchful = DateTime.MinValue;
    private volatile bool _playing;

    /// <summary>After a value goes out of its limits the readings go back to the usual pace for this long: an alarm must not come late.</summary>
    private static readonly TimeSpan Watchful = TimeSpan.FromSeconds(60);

    /// <summary>Raised on the reading thread.</summary>
    public event Action<Snapshot>? Updated;

    public IReadOnlyList<Reading> LastReadings { get; private set; } = [];

    public Engine(ISensorSource source, Settings settings, string settingsPath)
    {
        _source = source;
        _settings = settings;
        _settingsPath = settingsPath;
    }

    public void Start()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Sensors" };
        _thread.Start();
    }

    /// <summary>Changes the settings safely from any thread, saves them and refreshes at once.</summary>
    public void Change(Action<Settings> change)
    {
        lock (_lock)
        {
            change(_settings);
            _settings.Save(_settingsPath);
        }
        _wake.Set();
    }

    /// <summary>Looks at the settings while nobody changes them.</summary>
    public T Ask<T>(Func<Settings, T> question)
    {
        lock (_lock)
        {
            return question(_settings);
        }
    }

    /// <summary>A game or another program chosen by the user runs: readings slow down, if the settings say so.</summary>
    public void Play(bool on)
    {
        if (_playing != on)
        {
            _playing = on;
            _wake.Set();
        }
    }

    public IReadOnlyList<PartCost> Costs => _source.Costs;

    private Pace Now()
    {
        bool fans = _settings.FanControl && _settings.Fans.Values.Any(f => f.Enabled);
        bool slow = _playing && _settings.GameMode && DateTime.UtcNow >= _watchful;
        return new Pace(Cadence.Between(_settings.IntervalSeconds, slow, _settings.GameSeconds, fans), fans, slow);
    }

    public void ResetRanges()
    {
        lock (_lock)
        {
            _ranges.Clear();
        }
        _wake.Set();
    }

    public string Report()
    {
        lock (_hardware)
        {
            return _source.Report();
        }
    }

    private void Run()
    {
        string? problem = null;
        try
        {
            lock (_hardware)
            {
                _source.Open();
            }
        }
        catch (Exception e)
        {
            problem = e.Message;
        }
        while (!_stop)
        {
            double pause = _settings.IntervalSeconds;
            long begun = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                pause = Tick(problem).Pause;
            }
            catch (Exception e)
            {
                Updated?.Invoke(new Snapshot([], DateTime.Now, BlockState.Failed, BlockState.Failed, e.Message));
            }
            // behind the threads of the game, unless the fans wait for this one
            Thread.CurrentThread.Priority = _playing && !_settings.FanControl ? ThreadPriority.Lowest : ThreadPriority.Normal;
            // the time of the reading itself is part of the pause: one a second is really one a second
            TimeSpan rest = TimeSpan.FromSeconds(pause) - System.Diagnostics.Stopwatch.GetElapsedTime(begun);
            _wake.WaitOne(rest > TimeSpan.FromMilliseconds(50) ? rest : TimeSpan.FromMilliseconds(50));
        }
    }

    public Snapshot Tick(string? problem = null)
    {
        IReadOnlyList<Reading> readings;
        Pace pace;
        lock (_lock)
        {
            pace = Now();
        }
        lock (_hardware)
        {
            readings = _source.Read(pace);
        }
        Snapshot snapshot;
        lock (_lock)
        {
            LastReadings = readings;
            Learn(readings);
            var states = new List<SensorState>(readings.Count);
            foreach (Reading r in readings)
            {
                states.Add(Apply(r, IsEc(r) && readings.Any(o => o.Kind == r.Kind && o.Name == r.Name && o.Hardware == r.Hardware && !IsEc(o))));
            }
            HashSet<string> alarmed = states.Where(s => s.Alarm == AlarmState.Alarm).Select(s => s.Raw.Id).ToHashSet();
            if (alarmed.Any(id => !_alarmed.Contains(id)))
            {
                _watchful = DateTime.UtcNow + Watchful;
            }
            _alarmed = alarmed;
            BlockState sf = Publish(ref _speedFan, _settings.SpeedFanBlock, SpeedFanLayout.MapName, SpeedFanLayout.Size, -1,
                () => (SpeedFanLayout.Build(states), SpeedFanLayout.Size));
            BlockState pl = Publish(ref _plugin, _settings.PluginBlock, PluginLayout.MapName, PluginLayout.Size,
                PluginLayout.SequenceAt, () => (_writer.Build(states, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), _writer.Length));
            pace = Now();
            snapshot = new Snapshot(states, DateTime.Now, sf, pl, problem, _source.DriverReady) { Disks = _source.Disks, Pause = pace.Pause, Playing = pace.Playing, Shut = _source.Shut };
        }
        Updated?.Invoke(snapshot);
        return snapshot;
    }

    private void Learn(IReadOnlyList<Reading> readings)
    {
        bool changed = false;
        int order = -1;
        foreach (Reading r in readings)
        {
            if (!_settings.Sensors.ContainsKey(r.Id))
            {
                order = order >= 0 ? order : _settings.Sensors.Values.Select(c => c.Order).DefaultIfEmpty(-1).Max() + 1;
                _settings.Sensors[r.Id] = Defaults.For(r, order++);
                changed = true;
            }
        }
        changed |= Defaults.AssignSlots(_settings, readings);
        changed |= Defaults.WatchPumps(_settings, readings);
        changed |= Defaults.AddThresholds(_settings, readings);
        // chosen again when the driver starts to answer: without it the CPU and the fans could not be proposed
        string basis = "2 " + (_source.DriverReady ? "driver" : "no driver");
        if (_settings.PinsBasis != basis && readings.Any(r => r.Value.HasValue))
        {
            IReadOnlyList<Reading> pins = Defaults.Pins(readings);
            if (!_settings.PinsByHand)
            {
                foreach (SensorConfig c in _settings.Sensors.Values)
                {
                    c.Pinned = pins.Any(r => r.Id.Equals(c.Id, StringComparison.OrdinalIgnoreCase));
                }
            }
            if (!_settings.TrayByHand)
            {
                _settings.TraySensor = pins.FirstOrDefault()?.Id;
            }
            _settings.PinsBasis = basis;
            changed = true;
        }
        if (changed)
        {
            _settings.Save(_settingsPath);
        }
    }

    /// <summary>The embedded controller of ASUS boards, beside the monitoring chip.</summary>
    private static bool IsEc(Reading r) => r.Id.StartsWith("/lpc/ec/", StringComparison.OrdinalIgnoreCase);

    private SensorState Apply(Reading r, bool sameName)
    {
        SensorConfig c = _settings.Sensors[r.Id];
        if (!_ranges.TryGetValue(r.Id, out Range? range))
        {
            _ranges[r.Id] = range = new Range();
        }
        // nothing new: the same object as before, its thresholds and name are always the ones of now
        if (range.Last is { } last && ReferenceEquals(last.Raw, r) && ReferenceEquals(last.Config, c) && range.Offset == c.Offset && last.SameName == sameName)
        {
            return last;
        }
        double? value = r.Value is { } v && double.IsFinite(v) ? v + c.Offset : null;
        if (value is { } x)
        {
            // kept without the offset, so that changing the offset does not leave false extremes behind
            range.Min = Math.Min(range.Min, x - c.Offset);
            range.Max = Math.Max(range.Max, x - c.Offset);
        }
        bool seen = range.Max >= range.Min;
        range.Offset = c.Offset;
        return range.Last = new SensorState
        {
            Raw = r,
            Config = c,
            SameName = sameName,
            Value = value,
            Min = seen ? range.Min + c.Offset : null,
            Max = seen ? range.Max + c.Offset : null,
        };
    }

    /// <summary>A name in use (SpeedFan still open) is tried again at every turn: closing SpeedFan is enough.</summary>
    private static BlockState Publish(ref SharedBlock? block, bool wanted, string name, int size, int sequenceAt, Func<(byte[] Bytes, int Length)> data)
    {
        if (!wanted)
        {
            block?.Dispose();
            block = null;
            return BlockState.Off;
        }
        if (!OperatingSystem.IsWindows())
        {
            return BlockState.Off;
        }
        try
        {
            block ??= new SharedBlock(name, size, sequenceAt);
            (byte[] bytes, int length) = data();
            block.Write(bytes, length);
            return BlockState.Publishing;
        }
        catch (SharedBlock.NameInUseException)
        {
            return BlockState.NameInUse;
        }
        catch (Win32Exception)
        {
            return BlockState.Failed;
        }
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        if (_thread is { } t && t != Thread.CurrentThread && !t.Join(TimeSpan.FromSeconds(10)))
        {
            // a reading that does not come back: the process is closing anyway, the hardware is not touched from here
            return;
        }
        _speedFan?.Dispose();
        _plugin?.Dispose();
        _source.Dispose();
    }
}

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
}

/// <summary>Reads on its own thread, applies the user's choices, publishes the two blocks, tells who listens.</summary>
public sealed class Engine : IDisposable
{
    private sealed class Range
    {
        public double Min = double.MaxValue;
        public double Max = double.MinValue;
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
            long begun = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                Tick(problem);
            }
            catch (Exception e)
            {
                Updated?.Invoke(new Snapshot([], DateTime.Now, BlockState.Failed, BlockState.Failed, e.Message));
            }
            // the time of the reading itself is part of the pause: one a second is really one a second
            TimeSpan rest = TimeSpan.FromSeconds(_settings.IntervalSeconds) - System.Diagnostics.Stopwatch.GetElapsedTime(begun);
            _wake.WaitOne(rest > TimeSpan.FromMilliseconds(50) ? rest : TimeSpan.FromMilliseconds(50));
        }
    }

    public Snapshot Tick(string? problem = null)
    {
        IReadOnlyList<Reading> readings;
        lock (_hardware)
        {
            readings = _source.Read();
        }
        Snapshot snapshot;
        lock (_lock)
        {
            LastReadings = readings;
            Learn(readings);
            HashSet<(string, SensorKind, string)> others = readings.Where(r => !IsEc(r))
                .Select(r => (r.Hardware, r.Kind, r.Name)).ToHashSet();
            List<SensorState> states = readings
                .Select(r => Apply(r, IsEc(r) && others.Contains((r.Hardware, r.Kind, r.Name)))).ToList();
            BlockState sf = Publish(ref _speedFan, _settings.SpeedFanBlock, SpeedFanLayout.MapName, SpeedFanLayout.Size, -1,
                () => SpeedFanLayout.Build(states));
            BlockState pl = Publish(ref _plugin, _settings.PluginBlock, PluginLayout.MapName, PluginLayout.Size,
                PluginLayout.SequenceAt, () => PluginLayout.Build(states, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
            snapshot = new Snapshot(states, DateTime.Now, sf, pl, problem, _source.DriverReady) { Disks = _source.Disks };
        }
        Updated?.Invoke(snapshot);
        return snapshot;
    }

    private void Learn(IReadOnlyList<Reading> readings)
    {
        bool changed = false;
        int order = _settings.Sensors.Count == 0 ? 0 : _settings.Sensors.Values.Max(c => c.Order) + 1;
        foreach (Reading r in readings)
        {
            if (!_settings.Sensors.ContainsKey(r.Id))
            {
                _settings.Sensors[r.Id] = Defaults.For(r, order++);
                changed = true;
            }
        }
        changed |= Defaults.AssignSlots(_settings, readings);
        changed |= Defaults.WatchPumps(_settings, readings);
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
        double? value = r.Value is { } v && double.IsFinite(v) ? v + c.Offset : null;
        if (value is { } x)
        {
            if (!_ranges.TryGetValue(r.Id, out Range? range))
            {
                _ranges[r.Id] = range = new Range();
            }
            // kept without the offset, so that changing the offset does not leave false extremes behind
            range.Min = Math.Min(range.Min, x - c.Offset);
            range.Max = Math.Max(range.Max, x - c.Offset);
        }
        bool seen = _ranges.TryGetValue(r.Id, out Range? known);
        return new SensorState
        {
            Raw = r,
            Config = c,
            SameName = sameName,
            Value = value,
            Min = seen ? known!.Min + c.Offset : null,
            Max = seen ? known!.Max + c.Offset : null,
        };
    }

    /// <summary>A name in use (SpeedFan still open) is tried again at every turn: closing SpeedFan is enough.</summary>
    private static BlockState Publish(ref SharedBlock? block, bool wanted, string name, int size, int sequenceAt, Func<byte[]> data)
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
            block.Write(data());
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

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
    string? Problem);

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
            try
            {
                Tick(problem);
            }
            catch (Exception e)
            {
                Updated?.Invoke(new Snapshot([], DateTime.Now, BlockState.Failed, BlockState.Failed, e.Message));
            }
            _wake.WaitOne(TimeSpan.FromSeconds(_settings.IntervalSeconds));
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
            List<SensorState> states = readings.Select(Apply).ToList();
            BlockState sf = Publish(ref _speedFan, _settings.SpeedFanBlock, SpeedFanLayout.MapName, SpeedFanLayout.Size, -1,
                () => SpeedFanLayout.Build(states));
            BlockState pl = Publish(ref _plugin, _settings.PluginBlock, PluginLayout.MapName, PluginLayout.Size,
                PluginLayout.SequenceAt, () => PluginLayout.Build(states, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
            snapshot = new Snapshot(states, DateTime.Now, sf, pl, problem);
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
        if (!_settings.PinsChosen && readings.Any(r => r.Value.HasValue))
        {
            foreach (Reading r in Defaults.Pins(readings))
            {
                _settings.Sensors[r.Id].Pinned = true;
                _settings.TraySensor ??= r.Id;
            }
            _settings.PinsChosen = true;
            changed = true;
        }
        if (changed)
        {
            _settings.Save(_settingsPath);
        }
    }

    private SensorState Apply(Reading r)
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

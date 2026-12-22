using System.Diagnostics;
using System.Globalization;

namespace SensorPlus.Core;

public enum FanState
{
    /// <summary>Every fan belongs to the BIOS.</summary>
    Off,
    Starting,
    On,

    /// <summary>The guard was killed: fans at 100% until the PC is restarted.</summary>
    Lost,
    Failed,
}

/// <summary>Works out the speeds from the temperatures and tells them to the guard (see FanGuard), which is the one that writes.</summary>
public sealed class FanControl : IDisposable
{
    private readonly Func<ProcessStartInfo> _guard;
    private readonly object _lock = new();
    private readonly Dictionary<string, FanMotion> _motion = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> _told = new(StringComparer.OrdinalIgnoreCase);
    private readonly Timer _alive;
    private Process? _process;
    private bool _ready;
    private bool _closing;
    private DateTime _last = DateTime.MinValue;
    private DateTime _retry = DateTime.MinValue;
    private double _patience = 15;

    public FanState State { get; private set; }
    public string Problem { get; private set; } = "";

    public FanControl(Func<ProcessStartInfo> guard)
    {
        _guard = guard;
        // "alive" is said only while readings keep coming: if they stop, the guard must notice
        _alive = new Timer(_ =>
        {
            lock (_lock)
            {
                if (_ready && (DateTime.UtcNow - _last).TotalSeconds < _patience)
                {
                    Tell("alive");
                }
            }
        }, null, 2000, 2000);
    }

    /// <summary>Speed asked for a fan; null when it belongs to the BIOS.</summary>
    public double? Asked(string id)
    {
        lock (_lock)
        {
            return _told.TryGetValue(id, out double p) ? p : null;
        }
    }

    /// <summary>At every reading, from the reading thread.</summary>
    public void Update(IReadOnlyList<SensorState> sensors, IReadOnlyDictionary<string, (string Source, List<FanPoint> Points)> fans, int interval)
    {
        lock (_lock)
        {
            DateTime now = DateTime.UtcNow;
            double seconds = _last == DateTime.MinValue ? 0 : (now - _last).TotalSeconds;
            _last = now;
            _patience = Math.Max(15, interval * 3);
            if (State == FanState.Lost)
            {
                return;
            }
            if (fans.Count == 0)
            {
                Stop();
                return;
            }
            if (_process == null)
            {
                if (now >= _retry)
                {
                    Start();
                }
                return;
            }
            if (!_ready)
            {
                return;
            }
            foreach (string id in _told.Keys.Where(id => !fans.ContainsKey(id)).ToList())
            {
                GiveBack(id);
            }
            foreach ((string id, (string source, List<FanPoint> points)) in fans)
            {
                if (!_motion.TryGetValue(id, out FanMotion? m))
                {
                    _motion[id] = m = new FanMotion();
                }
                double? percent = m.Step(points, sensors.FirstOrDefault(s => s.Raw.Id.Equals(source, StringComparison.OrdinalIgnoreCase))?.Value, seconds);
                if (percent is not { } p)
                {
                    GiveBack(id);
                }
                else if (!_told.TryGetValue(id, out double before) || before != p)
                {
                    _told[id] = p;
                    Tell(string.Create(CultureInfo.InvariantCulture, $"set {p:0} {id}"));
                }
            }
        }
    }

    private void GiveBack(string id)
    {
        if (_told.Remove(id))
        {
            Tell("bios " + id);
        }
    }

    private void Start()
    {
        try
        {
            ProcessStartInfo info = _guard();
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardInput = true;
            info.RedirectStandardOutput = true;
            var p = new Process { StartInfo = info, EnableRaisingEvents = true };
            p.OutputDataReceived += (_, e) => Heard(p, e.Data);
            p.Exited += (_, _) => Left(p);
            _closing = false;
            State = FanState.Starting;
            _process = p;
            p.Start();
            p.BeginOutputReadLine();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _process = null;
            (State, Problem) = (FanState.Failed, e.Message);
            _retry = DateTime.UtcNow.AddMinutes(1);
        }
    }

    private void Heard(Process p, string? line)
    {
        lock (_lock)
        {
            if (line == null || p != _process)
            {
                return;
            }
            if (line == "ready")
            {
                (_ready, State, Problem) = (true, FanState.On, "");
            }
            else if (line.StartsWith("lost ", StringComparison.Ordinal))
            {
                State = FanState.Lost;
            }
            else if (line.StartsWith("error ", StringComparison.Ordinal))
            {
                Problem = line[6..];
            }
        }
    }

    private void Left(Process p)
    {
        int code = p.ExitCode;
        lock (_lock)
        {
            if (p != _process)
            {
                return;
            }
            _process = null;
            _ready = false;
            _told.Clear();
            _motion.Clear();
            if (_closing)
            {
                State = FanState.Off;
            }
            else if (code == FanGuard.LostBefore)
            {
                State = FanState.Lost;
            }
            else if (code == FanGuard.NoPort)
            {
                State = FanState.Failed;
                _retry = DateTime.UtcNow.AddMinutes(1);
            }
            else
            {
                // silent (the PC slept) or killed: started again at once, and in the second case it will find the note of the first
                State = FanState.Starting;
                _retry = DateTime.UtcNow;
            }
        }
        p.Dispose();
    }

    private void Tell(string line)
    {
        try
        {
            _process?.StandardInput.WriteLine(line);
            _process?.StandardInput.Flush();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException)
        {
            // gone: Left() will say how
        }
    }

    private void Stop()
    {
        if (_process == null)
        {
            State = State == FanState.Lost ? State : FanState.Off;
            return;
        }
        if (_closing)
        {
            return;
        }
        _closing = true;
        _ready = false;
        _told.Clear();
        try
        {
            _process.StandardInput.Close();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException)
        {
            // already gone
        }
    }

    public void Dispose()
    {
        _alive.Dispose();
        Process? p;
        lock (_lock)
        {
            p = _process;
            Stop();
        }
        try
        {
            p?.WaitForExit(8000);
        }
        catch (InvalidOperationException)
        {
            // already disposed of
        }
    }
}

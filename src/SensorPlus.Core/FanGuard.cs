using System.Collections.Concurrent;
using System.Globalization;
using LibreHardwareMonitor.Hardware;

namespace SensorPlus.Core;

/// <summary>The fan outputs of the motherboard.</summary>
public interface IFanPort
{
    void Open();

    /// <summary>False: there is no such output.</summary>
    bool Set(string id, double percent);

    /// <summary>Back to the mode found before the first Set.</summary>
    void Restore(string id);
}

/// <summary>
/// The only part of Sensor Plus that writes to the fans. It runs in a process of its own ("Sensor-Plus.exe --fans"), started by the
/// program and spoken to through its standard input. The mode the BIOS had is known only to the process that changed it, so that
/// process must be the one that outlives the other:
/// - the program closes, crashes or is killed: its end of the pipe closes, and the fans go back to the BIOS;
/// - the program hangs: no word for some seconds, and the fans go back to the BIOS;
/// - this process is killed: the BIOS mode is lost. A note on disk says so; the next one finds it, sets those fans to 100% and leaves
///   them there. Only a restart of the PC gives them back to the BIOS.
/// Lines: "set PERCENT ID", "bios ID", "alive". Answers: "ready", "set PERCENT ID", "bios ID", "error TEXT".
/// </summary>
public sealed class FanGuard(IFanPort port, TextReader input, TextWriter output, string note, TimeSpan silence, Func<DateTime>? boot = null)
{
    public const int Restored = 0;
    public const int Silent = 4;
    public const int LostBefore = 5;
    public const int NoPort = 6;

    private readonly HashSet<string> _held = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<DateTime> _boot = boot ?? (() => DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64));

    public int Run()
    {
        try
        {
            port.Open();
        }
        catch (Exception e)
        {
            Say("error " + e.Message.ReplaceLineEndings(" "));
            return NoPort;
        }
        if (Left() is { Count: > 0 } left)
        {
            foreach (string id in left)
            {
                port.Set(id, 100);
            }
            Say("lost " + left.Count.ToString(CultureInfo.InvariantCulture));
            return LostBefore;
        }
        Say("ready");
        using var lines = new BlockingCollection<string?>();
        var reader = new Thread(() =>
        {
            try
            {
                while (input.ReadLine() is { } l)
                {
                    lines.Add(l);
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
            {
                // the same as the end of the pipe
            }
            try
            {
                lines.Add(null);
            }
            catch (Exception e) when (e is ObjectDisposedException or InvalidOperationException)
            {
                // already leaving
            }
        }) { IsBackground = true };
        reader.Start();
        try
        {
            while (true)
            {
                if (!lines.TryTake(out string? line, silence))
                {
                    return Silent;
                }
                if (line == null)
                {
                    return Restored;
                }
                Obey(line);
            }
        }
        finally
        {
            foreach (string id in _held.ToList())
            {
                Release(id);
            }
        }
    }

    private void Obey(string line)
    {
        string[] p = line.Split(' ', 3);
        try
        {
            if (p.Length == 3 && p[0] == "set" && double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double percent)
                && double.IsFinite(percent))
            {
                percent = Math.Clamp(percent, FanCurve.MinPercent, 100);
                if (_held.Add(p[2]))
                {
                    // before the first change: if this process dies right after it, the note is there
                    Note();
                }
                if (port.Set(p[2], percent))
                {
                    Say(string.Create(CultureInfo.InvariantCulture, $"set {percent:0} {p[2]}"));
                }
                else
                {
                    _held.Remove(p[2]);
                    Note();
                    Say("error " + p[2]);
                }
            }
            else if (p.Length >= 2 && p[0] == "bios")
            {
                Release(line[5..]);
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Say("error " + e.Message.ReplaceLineEndings(" "));
        }
    }

    private void Release(string id)
    {
        if (!_held.Contains(id))
        {
            return;
        }
        port.Restore(id);
        _held.Remove(id);
        Note();
        Say("bios " + id);
    }

    private void Say(string line)
    {
        try
        {
            output.WriteLine(line);
            output.Flush();
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            // nobody listens any more: the fans still have to be given back
        }
    }

    private void Note()
    {
        if (_held.Count == 0)
        {
            File.Delete(note);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(note)!);
        File.WriteAllLines(note, [_boot().ToString("O", CultureInfo.InvariantCulture), .. _held]);
    }

    /// <summary>Fans changed by an earlier process that never gave them back, since the PC was started.</summary>
    private List<string> Left()
    {
        if (!File.Exists(note))
        {
            return [];
        }
        string[] l = File.ReadAllLines(note);
        bool sameStart = l.Length > 1 && DateTime.TryParse(l[0], CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime then)
            && Math.Abs((_boot() - then).TotalMinutes) < 10;
        if (!sameStart)
        {
            File.Delete(note);
            return [];
        }
        return l.Skip(1).Where(x => x.Length > 0).ToList();
    }
}

/// <summary>The outputs through LibreHardwareMonitor: only those of the motherboard.</summary>
public sealed class LhmFanPort : IFanPort
{
    private readonly Dictionary<string, IControl> _controls = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<IHardware> _chips = [];

    public void Open()
    {
        var computer = new Computer { IsMotherboardEnabled = true };
        computer.Open();
        foreach (IHardware h in computer.Hardware.SelectMany(h => h.SubHardware.Prepend(h)))
        {
            h.Update();
            if (h.HardwareType == HardwareType.SuperIO)
            {
                _chips.Add(h);
            }
            foreach (ISensor s in h.Sensors.Where(s => s is { SensorType: SensorType.Control, Control: not null }))
            {
                _controls[s.Identifier.ToString()] = s.Control;
            }
        }
        // the computer is never closed: closing it would write the mode of every output, and this must stay in Restore's hands
    }

    public bool Set(string id, double percent)
    {
        if (!_controls.TryGetValue(id, out IControl? c))
        {
            return false;
        }
        Locked(() => c.SetSoftware((float)percent));
        return true;
    }

    public void Restore(string id)
    {
        if (_controls.TryGetValue(id, out IControl? c))
        {
            Locked(c.SetDefault);
        }
    }

    /// <summary>
    /// A write into a shut chip is lost without a word. Starting another copy of the motherboard opens it for this one too, which
    /// must stay as it is: only it knows the mode the BIOS had. The copy is not closed, and never touches the fans.
    /// </summary>
    private void Unshut()
    {
        foreach (IHardware h in _chips)
        {
            h.Update();
        }
        if (_chips.Any(LhmSource.IsShut))
        {
            new Computer { IsMotherboardEnabled = true }.Open();
        }
    }

    /// <summary>
    /// The library waits 10 ms for its turn on the bus shared with every monitoring program, then gives up without saying so.
    /// With the turn already taken here (Windows lets the same thread take it again) the write cannot be skipped.
    /// </summary>
    private void Locked(Action write)
    {
        using var bus = new Mutex(false, @"Global\Access_ISABUS.HTP.Method");
        bool mine = false;
        try
        {
            mine = bus.WaitOne(TimeSpan.FromSeconds(5));
        }
        catch (AbandonedMutexException)
        {
            mine = true;
        }
        try
        {
            Unshut();
            write();
        }
        finally
        {
            if (mine)
            {
                bus.ReleaseMutex();
            }
        }
    }
}

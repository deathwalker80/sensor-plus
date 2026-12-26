using System.Diagnostics;

namespace SensorPlus.Core;

public enum RescueStep
{
    None,

    /// <summary>The PC is to be turned off: start the count.</summary>
    Begin,

    /// <summary>The pump turns again: stop the count.</summary>
    End,
}

/// <summary>
/// The pump has stopped and the processor heats up: time to turn the PC off. Both must be so for ten seconds, the pump must have been seen
/// turning since the program was opened, and its chip must be answering: a chip that is locked says 0 for everything.
/// </summary>
public sealed class Rescue
{
    public const int Count = 60;
    public static readonly TimeSpan Steady = TimeSpan.FromSeconds(10);
    public static readonly int[] Limits = [80, 85, 90, 95, 100];

    private const double Turning = 800;

    private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
    private DateTime? _since;
    private bool _refused;

    public bool Counting { get; private set; }
    public string Pump { get; private set; } = "";
    public double Temperature { get; private set; }

    public static bool IsPump(SensorState s) => s.Raw is { Kind: SensorKind.Fan, Class: HardwareClass.Motherboard } && Defaults.IsPump(s.Raw.Name);

    public RescueStep Look(Snapshot s, bool on, double limit)
    {
        SensorState? stopped = null;
        foreach (SensorState p in s.Sensors)
        {
            if (!IsPump(p) || p.Value is not { } rpm)
            {
                continue;
            }
            if (rpm >= Turning)
            {
                _seen.Add(p.Raw.Id);
            }
            else if (rpm <= (p.Config.Low ?? 500) && _seen.Contains(p.Raw.Id) && !s.Shut && Answers(s, p))
            {
                stopped = p;
            }
        }
        if (stopped == null || !on)
        {
            bool was = Counting;
            (_since, _refused, Counting) = (null, false, false);
            return was ? RescueStep.End : RescueStep.None;
        }
        if (Counting || _refused)
        {
            return RescueStep.None;
        }
        string? cpu = BoardSensors.For(s.Sensors).CpuTemperature;
        if (s.Sensors.FirstOrDefault(x => x.Raw.Id == cpu)?.Value is not { } t || t < limit)
        {
            _since = null;
            return RescueStep.None;
        }
        _since ??= s.Time;
        if (s.Time - _since < Steady)
        {
            return RescueStep.None;
        }
        (Counting, Pump, Temperature) = (true, stopped.Name, t);
        return RescueStep.Begin;
    }

    /// <summary>The user said no: not again until the pump has turned.</summary>
    public void Refuse() => (Counting, _refused, _since) = (false, true, null);

    private static bool Answers(Snapshot s, SensorState pump)
    {
        string chip = string.Join('/', pump.Raw.Id.Split('/').Take(4)) + "/";
        return s.Sensors.Any(o => o.Raw.Kind is SensorKind.Fan or SensorKind.Voltage && o.Value > 0 && o.Raw.Id != pump.Raw.Id
            && o.Raw.Id.StartsWith(chip, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>The shutdown of Windows itself: once asked, it goes on also if this program stops.</summary>
public static class Power
{
    public static string? Off(int seconds, string why) => Run("/s", "/t", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture), "/d", "u:6:12", "/c", why);

    public static string? Cancel() => Run("/a");

    private static string? Run(params string[] args)
    {
        if (!OperatingSystem.IsWindows())
        {
            return "Windows";
        }
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (string a in args)
        {
            info.ArgumentList.Add(a);
        }
        using Process p = Process.Start(info)!;
        string error = p.StandardError.ReadToEnd();
        p.WaitForExit();
        return p.ExitCode == 0 ? null : error.Trim() + " (" + p.ExitCode + ")";
    }
}

namespace SensorPlus.Core;

public sealed class FanPoint
{
    public double Temperature { get; set; }
    public double Percent { get; set; }
}

public sealed class FanSetting
{
    public bool Enabled { get; set; }

    /// <summary>Temperature the fan follows.</summary>
    public string? Source { get; set; }
    public List<FanPoint> Points { get; set; } = FanCurve.Usual();
}

/// <summary>Speed for a temperature: straight lines between the points, never below the minimum.</summary>
public static class FanCurve
{
    /// <summary>Below this many fans stop or do not start again.</summary>
    public const double MinPercent = 25;

    /// <summary>From here up every fan goes to 100%, whatever the curve says.</summary>
    public const double FullAt = 90;

    public static List<FanPoint> Usual() =>
    [
        new() { Temperature = 40, Percent = 30 },
        new() { Temperature = 55, Percent = 40 },
        new() { Temperature = 70, Percent = 60 },
        new() { Temperature = 80, Percent = 85 },
        new() { Temperature = 88, Percent = 100 },
    ];

    /// <summary>In order, inside the limits, never slower when hotter. Something that is not a curve becomes the usual one.</summary>
    public static List<FanPoint> Clean(List<FanPoint>? points)
    {
        if (points == null || points.Count is < 2 or > 8 || points.Any(p => p == null || !double.IsFinite(p.Temperature) || !double.IsFinite(p.Percent)))
        {
            return Usual();
        }
        List<FanPoint> clean = points.Select(p => new FanPoint
        {
            Temperature = Math.Clamp(p.Temperature, 20, FullAt),
            Percent = Math.Clamp(p.Percent, MinPercent, 100),
        }).OrderBy(p => p.Temperature).ToList();
        for (int i = 1; i < clean.Count; i++)
        {
            clean[i].Percent = Math.Max(clean[i].Percent, clean[i - 1].Percent);
        }
        return clean;
    }

    public static double At(IReadOnlyList<FanPoint> points, double temperature)
    {
        if (temperature >= FullAt)
        {
            return 100;
        }
        if (temperature <= points[0].Temperature)
        {
            return Math.Max(MinPercent, points[0].Percent);
        }
        for (int i = 1; i < points.Count; i++)
        {
            FanPoint a = points[i - 1];
            FanPoint b = points[i];
            if (temperature <= b.Temperature)
            {
                double part = b.Temperature == a.Temperature ? 1 : (temperature - a.Temperature) / (b.Temperature - a.Temperature);
                return Math.Max(MinPercent, a.Percent + (b.Percent - a.Percent) * part);
            }
        }
        return points[^1].Percent;
    }
}

/// <summary>One fan along time: quick to speed up, slow to slow down, so that it does not go up and down with every reading.</summary>
public sealed class FanMotion
{
    private const double Calm = 2;
    private const double UpPerSecond = 25;
    private const double DownPerSecond = 2;
    private const int MissesAllowed = 3;

    private double? _temperature;
    private double? _percent;
    private int _misses;

    /// <summary>Null: the temperature is not known any more, and the fan goes back to the BIOS.</summary>
    public double? Step(IReadOnlyList<FanPoint> points, double? temperature, double seconds)
    {
        if (temperature is not { } t || !double.IsFinite(t))
        {
            if (++_misses >= MissesAllowed || _percent == null)
            {
                _temperature = _percent = null;
                return null;
            }
            return _percent;
        }
        _misses = 0;
        if (_temperature is not { } felt || t > felt)
        {
            _temperature = t;
        }
        else if (t < felt - Calm)
        {
            _temperature = t + Calm;
        }
        double wanted = FanCurve.At(points, _temperature!.Value);
        seconds = Math.Clamp(seconds, 0, 10);
        _percent = _percent is not { } now || t >= FanCurve.FullAt ? wanted
            : wanted > now ? Math.Min(wanted, now + UpPerSecond * seconds)
            : Math.Max(wanted, now - DownPerSecond * seconds);
        return Math.Round(_percent.Value);
    }
}

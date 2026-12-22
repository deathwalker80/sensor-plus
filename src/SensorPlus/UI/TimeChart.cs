using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using SensorPlus.Core;

namespace SensorPlus.UI;

internal sealed record Series(string Name, IBrush Brush, IReadOnlyList<HistoryPoint> Points);

/// <summary>Lines along time, with a hole where nothing was read. Under the pointer: the time and the values.</summary>
internal sealed class TimeChart : Control
{
    private IReadOnlyList<Series> _series = [];
    private DateTime _from;
    private DateTime _to = DateTime.Now;
    private Func<double, string> _label = v => v.ToString("0", CultureInfo.InvariantCulture);
    private double? _pointer;

    public TimeChart()
    {
        ClipToBounds = true;
        PointerMoved += (_, e) => Point(e.GetPosition(this).X);
        PointerExited += (_, _) => Point(null);
    }

    internal void Point(double? x)
    {
        _pointer = x;
        InvalidateVisual();
    }

    public void Set(IReadOnlyList<Series> series, DateTime from, DateTime to, Func<double, string> label)
    {
        (_series, _from, _to, _label) = (series, from, to, label);
        InvalidateVisual();
    }

    private static FormattedText Text(string s, IBrush brush, FontWeight weight = FontWeight.Normal) =>
        new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("fonts:Inter#Inter", FontStyle.Normal, weight), 11, brush);

    public override void Render(DrawingContext g)
    {
        g.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        List<HistoryPoint> all = _series.SelectMany(s => s.Points).ToList();
        if (all.Count == 0)
        {
            return;
        }
        double low = all.Min(p => p.Min);
        double high = all.Max(p => p.Max);
        double step = Round(Math.Max(high - low, Math.Max(Math.Abs(high) * 0.02, 0.05)) / 4);
        low = Math.Floor(low / step) * step;
        high = Math.Ceiling(high / step + 0.001) * step;
        var ticks = new List<(double, FormattedText)>();
        for (double v = low; v <= high + step / 2; v += step)
        {
            ticks.Add((v, Text(_label(v), Look.Dim)));
        }
        double left = ticks.Max(t => t.Item2.Width) + 10;
        double bottom = Bounds.Height - 22;
        double width = Bounds.Width - left - 8;
        const double top = 8;
        double X(DateTime t) => left + width * ((t - _from) / (_to - _from));
        double Y(double v) => bottom - (bottom - top) * (v - low) / (high - low);
        var line = new Pen(Look.Edge);
        foreach ((double v, FormattedText t) in ticks)
        {
            double y = Math.Round(Y(v)) + 0.5;
            g.DrawLine(line, new Point(left, y), new Point(left + width, y));
            g.DrawText(t, new Point(left - 8 - t.Width, y - t.Height / 2));
        }
        foreach (DateTime t in Times(width))
        {
            FormattedText text = Text(t.ToString(_to - _from > TimeSpan.FromHours(36) ? "dd/MM" : "HH:mm", CultureInfo.InvariantCulture), Look.Dim);
            double x = X(t);
            if (x - text.Width / 2 >= left - 4 && x + text.Width / 2 <= Bounds.Width)
            {
                g.DrawLine(line, new Point(Math.Round(x) + 0.5, bottom), new Point(Math.Round(x) + 0.5, bottom + 4));
                g.DrawText(text, new Point(x - text.Width / 2, bottom + 6));
            }
        }
        foreach (Series s in _series.Where(s => s.Points.Count > 0))
        {
            TimeSpan hole = Hole(s.Points);
            var geometry = new StreamGeometry();
            using (StreamGeometryContext c = geometry.Open())
            {
                for (int i = 0; i < s.Points.Count; i++)
                {
                    var p = new Point(X(s.Points[i].Time), Y(s.Points[i].Average));
                    if (i == 0 || s.Points[i].Time - s.Points[i - 1].Time > hole)
                    {
                        if (i > 0)
                        {
                            c.EndFigure(false);
                        }
                        c.BeginFigure(p, false);
                        // a point alone is still seen
                        c.LineTo(new Point(p.X + 0.5, p.Y));
                    }
                    else
                    {
                        c.LineTo(p);
                    }
                }
                c.EndFigure(false);
            }
            g.DrawGeometry(null, new Pen(s.Brush, 1.7, lineJoin: PenLineJoin.Round), geometry);
        }
        if (_pointer is { } at && at >= left && at <= left + width)
        {
            Under(g, _from + (_to - _from) * ((at - left) / width), X, Y, top, bottom);
        }
    }

    private void Under(DrawingContext g, DateTime time, Func<DateTime, double> toX, Func<double, double> toY, double top, double bottom)
    {
        var near = _series.Where(s => s.Points.Count > 0).Select(s => (Series: s, Point: s.Points.MinBy(p => Math.Abs((p.Time - time).Ticks))))
            .Where(n => Math.Abs((n.Point.Time - time).Ticks) <= Hole(n.Series.Points).Ticks).ToList();
        if (near.Count == 0)
        {
            return;
        }
        double x = toX(near[0].Point.Time);
        g.DrawLine(new Pen(Look.Dim), new Point(x, top), new Point(x, bottom));
        var texts = new List<FormattedText> { Text(near[0].Point.Time.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture), Look.Ink, FontWeight.SemiBold) };
        foreach ((Series s, HistoryPoint p) in near)
        {
            g.DrawEllipse(s.Brush, null, new Point(x, toY(p.Average)), 3.5, 3.5);
            texts.Add(Text($"{s.Name}: {_label(p.Average)}  (min {_label(p.Min)}, max {_label(p.Max)})", s.Brush));
        }
        double w = texts.Max(t => t.Width) + 20;
        double h = texts.Sum(t => t.Height + 3) + 13;
        double boxX = x + 12 + w > Bounds.Width ? Math.Max(0, x - 12 - w) : x + 12;
        g.DrawRectangle(Look.Field, new Pen(Look.Edge), new Rect(boxX, top + 4, w, h), 6, 6);
        double y = top + 12;
        foreach (FormattedText t in texts)
        {
            g.DrawText(t, new Point(boxX + 10, y));
            y += t.Height + 3;
        }
    }

    /// <summary>Longer than this between two points: the program was closed.</summary>
    private static TimeSpan Hole(IReadOnlyList<HistoryPoint> p)
    {
        if (p.Count < 3)
        {
            return TimeSpan.FromMinutes(3);
        }
        List<long> steps = p.Zip(p.Skip(1), (a, b) => (b.Time - a.Time).Ticks).Order().ToList();
        return TimeSpan.FromTicks(Math.Max(steps[steps.Count / 2] * 5 / 2, TimeSpan.FromMinutes(3).Ticks));
    }

    private IEnumerable<DateTime> Times(double width)
    {
        double most = Math.Max(2, width / 70);
        int minutes = new[] { 5, 10, 15, 30, 60, 120, 180, 360, 720, 1440, 2880, 7200, 14400 }
            .FirstOrDefault(m => (_to - _from).TotalMinutes / m <= most, 43200);
        DateTime t = _from.Date;
        while (t < _from)
        {
            t = t.AddMinutes(minutes);
        }
        for (; t <= _to; t = t.AddMinutes(minutes))
        {
            yield return t;
        }
    }

    private static double Round(double v)
    {
        double power = Math.Pow(10, Math.Floor(Math.Log10(v)));
        double n = v / power;
        return power * (n <= 1 ? 1 : n <= 2 ? 2 : n <= 5 ? 5 : 10);
    }
}

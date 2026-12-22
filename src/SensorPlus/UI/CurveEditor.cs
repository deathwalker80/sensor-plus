using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using SensorPlus.Core;

namespace SensorPlus.UI;

/// <summary>The curve of a fan, with points to drag. Saved when the point is let go.</summary>
internal sealed class CurveEditor : Control
{
    private const double Cold = 20;
    private const double Hot = 100;
    private List<FanPoint> _points = FanCurve.Usual();
    private double? _temperature;
    private int _dragged = -1;

    public event Action<List<FanPoint>>? Changed;

    public CurveEditor()
    {
        MinHeight = 170;
        ClipToBounds = true;
        PointerPressed += (_, e) => Press(e.GetPosition(this), e.Pointer);
        PointerMoved += (_, e) => Drag(e.GetPosition(this));
        PointerReleased += (_, e) =>
        {
            e.Pointer.Capture(null);
            Drop();
        };
        PointerCaptureLost += (_, _) => Drop();
    }

    public bool Dragging => _dragged >= 0;

    public void Set(List<FanPoint> points, double? temperature)
    {
        _temperature = temperature;
        if (!Dragging)
        {
            _points = points.Select(p => new FanPoint { Temperature = p.Temperature, Percent = p.Percent }).ToList();
        }
        InvalidateVisual();
    }

    private Rect Area => new(44, 10, Math.Max(10, Bounds.Width - 60), Math.Max(10, Bounds.Height - 36));

    internal Point Place(FanPoint p) => Place(p.Temperature, p.Percent);

    private Point Place(double t, double percent) =>
        new(Area.Left + Area.Width * (t - Cold) / (Hot - Cold), Area.Bottom - Area.Height * percent / 100);

    internal void Press(Point at, IPointer? pointer)
    {
        int near = Enumerable.Range(0, _points.Count).MinBy(i => Point.Distance(Place(_points[i]), at));
        if (Point.Distance(Place(_points[near]), at) < 22)
        {
            _dragged = near;
            pointer?.Capture(this);
        }
    }

    internal void Drag(Point at)
    {
        if (!Dragging)
        {
            Cursor = _points.Any(p => Point.Distance(Place(p), at) < 22) ? new Cursor(StandardCursorType.Hand) : null;
            return;
        }
        FanPoint p = _points[_dragged];
        FanPoint? before = _dragged > 0 ? _points[_dragged - 1] : null;
        FanPoint? after = _dragged < _points.Count - 1 ? _points[_dragged + 1] : null;
        double t = Cold + (at.X - Area.Left) / Area.Width * (Hot - Cold);
        double percent = (Area.Bottom - at.Y) / Area.Height * 100;
        // between its neighbours: the curve can only go up
        double coldest = before?.Temperature + 1 ?? Cold;
        double hottest = after?.Temperature - 1 ?? FanCurve.FullAt;
        p.Temperature = Math.Round(Math.Clamp(t, Math.Min(coldest, hottest), hottest));
        p.Percent = Math.Round(Math.Clamp(percent, before?.Percent ?? FanCurve.MinPercent, after?.Percent ?? 100));
        InvalidateVisual();
    }

    internal void Drop()
    {
        if (Dragging)
        {
            _dragged = -1;
            Changed?.Invoke(FanCurve.Clean(_points));
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext g)
    {
        g.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var type = new Typeface("fonts:Inter#Inter");
        FormattedText Text(string s, IBrush b) => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, type, 11, b);
        var line = new Pen(Look.Edge);
        for (int percent = 0; percent <= 100; percent += 25)
        {
            Point p = Place(Cold, percent);
            double y = Math.Round(p.Y) + 0.5;
            g.DrawLine(line, new Point(Area.Left, y), new Point(Area.Right, y));
            FormattedText t = Text(percent + "%", Look.Dim);
            g.DrawText(t, new Point(Area.Left - 8 - t.Width, y - t.Height / 2));
        }
        for (int temperature = 20; temperature <= 100; temperature += 20)
        {
            FormattedText t = Text(temperature + "°", Look.Dim);
            g.DrawText(t, new Point(Place(temperature, 0).X - t.Width / 2, Area.Bottom + 8));
        }
        var curve = new StreamGeometry();
        using (StreamGeometryContext c = curve.Open())
        {
            c.BeginFigure(Place(Cold, FanCurve.At(_points, Cold)), false);
            foreach (FanPoint p in _points)
            {
                c.LineTo(Place(p));
            }
            c.LineTo(Place(FanCurve.FullAt, _points[^1].Percent));
            c.LineTo(Place(FanCurve.FullAt, 100));
            c.LineTo(Place(Hot, 100));
            c.EndFigure(false);
        }
        g.DrawGeometry(null, new Pen(Look.Accent, 2, lineJoin: PenLineJoin.Round), curve);
        if (_temperature is { } now and >= Cold and <= Hot)
        {
            Point p = Place(now, FanCurve.At(_points, now));
            g.DrawLine(new Pen(Look.Good, 1, new DashStyle([4, 4], 0)), new Point(p.X, Area.Top), new Point(p.X, Area.Bottom));
            g.DrawEllipse(Look.Good, null, p, 4, 4);
        }
        for (int i = 0; i < _points.Count; i++)
        {
            Point p = Place(_points[i]);
            g.DrawEllipse(i == _dragged ? Look.Accent : Look.Panel, new Pen(Look.Accent, 2), p, 7, 7);
            if (i == _dragged)
            {
                FormattedText t = Text($"{_points[i].Temperature:0}°  {_points[i].Percent:0}%", Look.Ink);
                double x = Math.Clamp(p.X - t.Width / 2, Area.Left, Area.Right - t.Width);
                double y = p.Y > Area.Top + 34 ? p.Y - 30 : p.Y + 14;
                g.DrawRectangle(Look.Field, new Pen(Look.Edge), new Rect(x - 7, y - 3, t.Width + 14, t.Height + 6), 5, 5);
                g.DrawText(t, new Point(x, y));
            }
        }
    }
}

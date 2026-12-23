using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using SensorPlus.Core;

namespace SensorPlus.UI;

/// <summary>Colours of DeathWalkeR's programs and the small pieces every page is made of.</summary>
internal static class Look
{
    public static readonly IBrush Back = Brush.Parse("#14171C");
    public static readonly IBrush Panel = Brush.Parse("#1C2128");
    public static readonly IBrush Field = Brush.Parse("#242A33");
    public static readonly IBrush Edge = Brush.Parse("#373F4B");
    public static readonly Color EdgeColour = Color.Parse("#373F4B");
    public static readonly IBrush Ink = Brush.Parse("#E6E8EB");
    public static readonly IBrush Dim = Brush.Parse("#9AA4B2");
    public static readonly IBrush Accent = Brush.Parse("#2D7FF9");
    public static readonly IBrush Good = Brush.Parse("#3FB950");
    public static readonly IBrush Warn = Brush.Parse("#D29922");
    public static readonly IBrush Bad = Brush.Parse("#F85149");

    public static IBrush For(AlarmState a) => a switch
    {
        AlarmState.Ok => Good,
        AlarmState.AboveWanted => Warn,
        AlarmState.Alarm => Bad,
        _ => Edge,
    };

    public static string Kind(SensorKind k) => k switch
    {
        SensorKind.Temperature => L.T("Temperature", "Temperatures"),
        SensorKind.Fan => L.T("Ventole", "Fans"),
        SensorKind.Voltage => L.T("Tensioni", "Voltages"),
        SensorKind.Load => L.T("Carico", "Load"),
        SensorKind.Clock => L.T("Frequenze", "Clocks"),
        SensorKind.Power => L.T("Potenza", "Power"),
        SensorKind.Control => L.T("Comandi", "Controls"),
        _ => L.T("Altro", "Other"),
    };

    /// <summary>Hardware name without the maker, where the room is little.</summary>
    public static string Short(SensorState s)
    {
        string hardware = s.Raw.Hardware;
        if (s.Raw.Class == HardwareClass.Motherboard)
        {
            return L.T("Scheda madre", "Motherboard");
        }
        if (s.Raw.Class == HardwareClass.Storage && s.Raw.Name == "Temperature" && s.Name == s.DefaultName)
        {
            return L.T("Disco", "Disk");
        }
        if (s.Raw.Class == HardwareClass.Gpu && s.Name == Names.ShortHardware(hardware))
        {
            return L.T("Scheda video", "Graphics card");
        }
        return Names.ShortHardware(hardware);
    }

    public static string Number(double? v, SensorKind kind, string unit)
    {
        if (v is not { } x)
        {
            return "—";
        }
        if (unit is "B" or "B/s")
        {
            string[] steps = ["", "k", "M", "G", "T", "P"];
            int i = 0;
            while (Math.Abs(x) >= 1000 && i < steps.Length - 1)
            {
                x /= 1000;
                i++;
            }
            return x.ToString(i == 0 ? "0" : "0.0", CultureInfo.InvariantCulture) + " " + steps[i] + unit;
        }
        string format = "0" + (RainmeterText.Decimals(kind) is var d and > 0 ? "." + new string('0', d) : "");
        return (x.ToString(format, CultureInfo.InvariantCulture) + " " + unit).TrimEnd();
    }

    public static TextBlock Text(string text, string? cls = null, bool wrap = false)
    {
        var t = new TextBlock
        {
            Text = text,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
        };
        if (cls != null)
        {
            t.Classes.Add(cls);
        }
        return t;
    }

    public static Button Button(string text, Action click, string? cls = null)
    {
        var b = new Button { Content = text };
        if (cls != null)
        {
            b.Classes.Add(cls);
        }
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Line drawings of 24x24, for the page list.</summary>
    public static readonly string[] Icons =
    [
        // sensors, disks, history, fans, Rainmeter, dashboard, accuracy, settings
        "M4,17 A9,9 0 1 1 20,17 M12,14 L16,8 M12,14 m-1.4,0 a1.4,1.4 0 1 0 2.8,0 a1.4,1.4 0 1 0 -2.8,0",
        "M4,6 A8,3 0 1 1 20,6 A8,3 0 1 1 4,6 M4,6 L4,18 A8,3 0 0 0 20,18 L20,6 M4,12 A8,3 0 0 0 20,12",
        "M3,20 L21,20 M4,15 L9,9 L13,13 L20,5",
        "M12,12 C12,7 9,4 12,3 C16,3 16,8 12,12 C17,12 20,9 21,12 C21,16 16,16 12,12 C12,17 15,20 12,21 C8,21 8,16 12,12 C7,12 4,15 3,12 C3,8 8,8 12,12",
        "M12,3 C16,8 18,11 18,14.5 A6,6 0 0 1 6,14.5 C6,11 8,8 12,3 M9,15 A3,3 0 0 0 12,18",
        "M3,4 L21,4 L21,17 L3,17 Z M9,21 L15,21 M7,13 A5,5 0 0 1 17,13 M12,13 L14,10",
        "M12,3 A9,9 0 1 1 11.99,3 M12,8 A4,4 0 1 1 11.99,8 M12,1 L12,5 M12,19 L12,23 M1,12 L5,12 M19,12 L23,12",
        "M4,7 L20,7 M4,12 L20,12 M4,17 L20,17 M9,5 L9,9 M15,10 L15,14 M8,15 L8,19",
    ];

    public static Border Card(Control content) => new() { Classes = { "card" }, Child = content };

    public static StackPanel Column(double spacing, params Control[] items)
    {
        var p = new StackPanel { Spacing = spacing };
        p.Children.AddRange(items);
        return p;
    }

    public static WrapPanel Buttons(params Control[] items)
    {
        var p = new WrapPanel { ItemSpacing = 10, LineSpacing = 8 };
        p.Children.AddRange(items);
        return p;
    }

    public static T At<T>(this T c, int column, int row = 0) where T : Control
    {
        Grid.SetColumn(c, column);
        Grid.SetRow(c, row);
        return c;
    }

    public static CheckBox Check(string text, bool on, Action<bool> changed)
    {
        var c = new CheckBox { Content = Text(text, null, true), IsChecked = on };
        c.IsCheckedChanged += (_, _) => changed(c.IsChecked == true);
        return c;
    }
}

/// <summary>How much of its scale a value takes, as a small dial. Moves to the new value instead of jumping.</summary>
internal sealed class Dial : Control
{
    private readonly Avalonia.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private double _part;
    private double _shown = -1;
    private Color _colour = Color.Parse("#2D7FF9");

    public Dial() => _timer.Tick += (_, _) =>
    {
        _shown += (_part - _shown) * .22;
        if (Math.Abs(_part - _shown) < .002 || !IsEffectivelyVisible)
        {
            _shown = _part;
            _timer.Stop();
        }
        InvalidateVisual();
    };

    public void Set(double part, IBrush brush)
    {
        part = Math.Clamp(double.IsFinite(part) ? part : 0, 0, 1);
        Color colour = brush is ISolidColorBrush b ? b.Color : _colour;
        // less than a point of the arc
        if (Math.Abs(part - _part) < .008 && colour == _colour && _shown >= 0)
        {
            return;
        }
        (_part, _colour) = (part, colour);
        if (_shown < 0)
        {
            _shown = _part;
        }
        _timer.Start();
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
    }

    public override void Render(DrawingContext g)
    {
        const double from = 135, sweep = 270, thick = 5;
        double r = Math.Min(Bounds.Width, Bounds.Height) / 2 - thick;
        var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
        Arc(1, new Pen(new SolidColorBrush(Look.EdgeColour, .8), thick, lineCap: PenLineCap.Round));
        if (_shown > .004)
        {
            Arc(_shown, new Pen(new SolidColorBrush(_colour, .22), thick + 5, lineCap: PenLineCap.Round));
            Arc(_shown, new Pen(new SolidColorBrush(_colour), thick, lineCap: PenLineCap.Round));
        }

        void Arc(double part, Pen pen)
        {
            Point At(double degrees) => new(c.X + r * Math.Cos(degrees * Math.PI / 180), c.Y + r * Math.Sin(degrees * Math.PI / 180));
            var path = new StreamGeometry();
            using (StreamGeometryContext x = path.Open())
            {
                x.BeginFigure(At(from), false);
                x.ArcTo(At(from + sweep * part), new Size(r, r), 0, sweep * part > 180, SweepDirection.Clockwise);
                x.EndFigure(false);
            }
            g.DrawGeometry(null, pen, path);
        }
    }
}

/// <summary>Line of the last readings; with a scale on the left when it is large enough.</summary>
internal sealed class History : Control
{
    private IReadOnlyList<double> _points = [];
    private IBrush _brush = Look.Accent;
    private Func<double, string>? _label;

    public void Set(IReadOnlyList<double> points, IBrush brush, Func<double, string>? label = null)
    {
        _points = points;
        _brush = brush;
        _label = label;
        InvalidateVisual();
    }

    public override void Render(DrawingContext g)
    {
        if (_points.Count < 2)
        {
            return;
        }
        double min = _points.Min();
        double max = _points.Max();
        double pad = Math.Max((max - min) * 0.1, Math.Max(Math.Abs(max) * 0.01, 0.01));
        min -= pad;
        max += pad;
        double left = 0;
        if (_label != null)
        {
            var type = new Typeface("fonts:Inter#Inter");
            FormattedText Make(double v) => new(_label(v), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, type, 11, Look.Dim);
            FormattedText top = Make(max - pad);
            FormattedText low = Make(min + pad);
            left = Math.Max(top.Width, low.Width) + 8;
            g.DrawText(top, new Point(0, 0));
            g.DrawText(low, new Point(0, Bounds.Height - low.Height));
            var pen = new Pen(Look.Edge);
            foreach (double y in new[] { 0.5, Math.Round(Bounds.Height / 2) + 0.5, Bounds.Height - 0.5 })
            {
                g.DrawLine(pen, new Point(left, y), new Point(Bounds.Width, y));
            }
        }
        double width = Bounds.Width - left;
        var line = new StreamGeometry();
        using (StreamGeometryContext c = line.Open())
        {
            for (int i = 0; i < _points.Count; i++)
            {
                var p = new Point(left + width * i / (_points.Count - 1), Bounds.Height * (1 - (_points[i] - min) / (max - min)));
                if (i == 0)
                {
                    c.BeginFigure(p, false);
                }
                else
                {
                    c.LineTo(p);
                }
            }
            c.EndFigure(false);
        }
        if (_brush is ISolidColorBrush solid)
        {
            var body = new StreamGeometry();
            using (StreamGeometryContext c = body.Open())
            {
                c.BeginFigure(new Point(left, Bounds.Height), true);
                for (int i = 0; i < _points.Count; i++)
                {
                    c.LineTo(new Point(left + width * i / (_points.Count - 1), Bounds.Height * (1 - (_points[i] - min) / (max - min))));
                }
                c.LineTo(new Point(Bounds.Width, Bounds.Height));
                c.EndFigure(true);
            }
            g.DrawGeometry(new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.FromArgb(105, solid.Color.R, solid.Color.G, solid.Color.B), 0), new GradientStop(Color.FromArgb(0, solid.Color.R, solid.Color.G, solid.Color.B), 1) },
            }, null, body);
        }
        g.DrawGeometry(null, new Pen(_brush, 1.6, lineJoin: PenLineJoin.Round), line);
    }
}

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
        if (s.Raw.Class == HardwareClass.Storage && s.Name == hardware)
        {
            return L.T("Disco", "Disk");
        }
        foreach (string maker in new[] { "NVIDIA GeForce ", "NVIDIA ", "AMD ", "Intel ", "ASUS " })
        {
            if (hardware.StartsWith(maker, StringComparison.OrdinalIgnoreCase))
            {
                return hardware[maker.Length..];
            }
        }
        return hardware;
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
        g.DrawGeometry(null, new Pen(_brush, 1.6, lineJoin: PenLineJoin.Round), line);
    }
}

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SensorPlus.Core;

namespace SensorPlus.UI;

/// <summary>Icon near the clock: the value of the chosen sensor, coloured by its thresholds.</summary>
public sealed class Tray : IDisposable
{
    private readonly TrayIcon _icon;
    private readonly NativeMenuItem _open = new();
    private readonly NativeMenuItem _exit = new();
    private NativeMenuItem? _update;
    private readonly WindowIcon _plain;
    private string _shown = "";
    private long _told;

    /// <summary>The numbers already drawn: a temperature goes up and down over the same few.</summary>
    private readonly Dictionary<string, WindowIcon> _drawn = [];

    public Tray(MainWindow window, Action quit)
    {
        _plain = window.Icon!;
        _open.Click += (_, _) => window.BringUp();
        _exit.Click += (_, _) => quit();
        _icon = new TrayIcon
        {
            Icon = _plain,
            ToolTipText = "Sensor Plus",
            Menu = new NativeMenu { Items = { _open, new NativeMenuItemSeparator(), _exit } },
            IsVisible = true,
        };
        _icon.Clicked += (_, _) => window.BringUp();
        Texts();
    }

    public void Texts()
    {
        _open.Header = L.T("Apri Sensor Plus", "Open Sensor Plus");
        _exit.Header = L.T("Esci", "Exit");
    }

    /// <summary>A newer version: one more line in the menu, for who keeps the window closed.</summary>
    public void Offer(Update? update, Action install)
    {
        if (update == null || _update != null)
        {
            return;
        }
        _update = new NativeMenuItem(L.T($"Aggiorna alla {update.Version}", $"Update to {update.Version}"));
        _update.Click += (_, _) => install();
        _icon.Menu!.Items.Insert(1, _update);
    }

    public void Display(Snapshot s)
    {
        string? id = Selected?.Invoke();
        SensorState? sensor = s.Sensors.FirstOrDefault(x => x.Raw.Id == id);
        string text = sensor?.Value is { } v ? Short(v) : "";
        string key = text + sensor?.Alarm;
        if (key != _shown)
        {
            _shown = key;
            if (text.Length == 0)
            {
                _icon.Icon = _plain;
            }
            else
            {
                if (!_drawn.TryGetValue(key, out WindowIcon? icon))
                {
                    if (_drawn.Count > 200)
                    {
                        _drawn.Clear();
                    }
                    _drawn[key] = icon = Draw(text, sensor!.Alarm);
                }
                _icon.Icon = icon;
            }
        }
        // every new text is work for the taskbar of Windows too
        long now = Environment.TickCount64;
        if (_told != 0 && now - _told < 4900)
        {
            return;
        }
        _told = now;
        // Windows cuts the text at 127 characters
        var lines = new List<string>();
        int length = 0;
        foreach (SensorState p in s.Sensors.Where(x => x.Config.Pinned).OrderBy(x => x.Config.Order))
        {
            string line = p.Name + ": " + Look.Number(p.Value, p.Raw.Kind, p.Raw.Unit);
            if (length + line.Length + 1 > 126)
            {
                break;
            }
            lines.Add(line);
            length += line.Length + 1;
        }
        _icon.ToolTipText = lines.Count == 0 ? "Sensor Plus" : string.Join('\n', lines);
    }

    public Func<string?>? Selected { get; set; }

    private static string Short(double v) => Math.Abs(v) switch
    {
        < 10 => v.ToString("0.0", CultureInfo.InvariantCulture),
        < 1000 => v.ToString("0", CultureInfo.InvariantCulture),
        _ => (v / 1000).ToString("0.0", CultureInfo.InvariantCulture),
    };

    private static WindowIcon Draw(string text, AlarmState alarm)
    {
        const int side = 32;
        var bitmap = new RenderTargetBitmap(new PixelSize(side, side));
        using (DrawingContext g = bitmap.CreateDrawingContext())
        {
            IBrush brush = alarm is AlarmState.Alarm or AlarmState.AboveWanted ? Look.For(alarm) : Brushes.White;
            var type = new Typeface("fonts:Inter#Inter", FontStyle.Normal, FontWeight.Bold);
            FormattedText Make(double size) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, type, size, brush);
            FormattedText t = Make(26);
            if (t.Width > side)
            {
                t = Make(26 * side / t.Width);
            }
            g.DrawText(t, new Point((side - t.Width) / 2, (side - t.Height) / 2));
        }
        using var ms = new MemoryStream();
        bitmap.Save(ms);
        ms.Position = 0;
        return new WindowIcon(ms);
    }

    public void Dispose()
    {
        _icon.IsVisible = false;
        _icon.Dispose();
    }
}

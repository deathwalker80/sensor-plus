using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using SensorPlus.Boards;
using SensorPlus.Core;

namespace SensorPlus.UI;

/// <summary>
/// Which monitor the dashboard is for, how much of it, and with what drawing. The preview has the shape of that monitor.
/// </summary>
internal sealed class ScreenChooser
{
    /// <summary>Sizes of the small monitors on sale, for one that is not connected now.</summary>
    private static readonly (int, int)[] Usual = [(1920, 480), (1280, 480), (1280, 400), (1024, 600), (800, 480), (480, 480), (480, 800), (480, 1920), (400, 1280)];

    private readonly IReadOnlyList<Area> _monitors;
    private readonly Func<int, int> _taskbar;
    private readonly IReadOnlyList<SensorState> _sensors;
    private readonly Board? _now;
    private readonly BoardCanvas _preview = new() { Editable = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Canvas _map = new() { Height = 150, ClipToBounds = true };
    private readonly WrapPanel _models = new() { ItemSpacing = 6, LineSpacing = 6 };
    private readonly TextBox _width = new() { MaxLength = 5, Width = 74 };
    private readonly TextBox _height = new() { MaxLength = 5, Width = 74 };
    private readonly ComboBox _corner = new() { MinWidth = 130 };
    private readonly ComboBox _other = new() { MinWidth = 150 };
    private readonly TextBlock _note = Look.Text("", "dim", true);
    private readonly string? _cpu;
    private readonly IReadOnlyList<(string Sensor, string Name)> _fans;
    private int _chosen;
    private Area _screen;
    private string _model;
    private bool _dark;
    private bool _onTop;
    private bool _filling;

    /// <summary>The board as it would be.</summary>
    public Board Result { get; private set; } = new();

    public Control View { get; }

    /// <summary>What the user chose to do with it.</summary>
    public event Action<Outcome>? Done;

    public enum Outcome
    {
        Cancel,
        Edit,
        Panel,
        Rainmeter,
    }

    /// <summary>now: the dashboard there is already, if any. monitors: the main one first. taskbar: its height on a monitor.</summary>
    public ScreenChooser(Board? now, IReadOnlyList<Area> monitors, Func<int, int> taskbar, IReadOnlyList<SensorState> sensors, Func<string, IReadOnlyList<double>> past, bool demo,
        string? cpu = null, IReadOnlyList<(string Sensor, string Name)>? fans = null)
    {
        (_cpu, _fans) = (cpu, fans ?? []);
        (_now, _monitors, _taskbar, _sensors) = (now, monitors, taskbar, sensors);
        _preview.Painter.Demo = demo;
        _preview.Painter.Past = past;
        _preview.Painter.Music = Sound.Bands;
        _preview.Painter.Volume = Sound.Volume;
        if (demo)
        {
            _preview.Painter.Clock = new DateTime(2026, 12, 23, 21, 34, 0);
        }
        _preview.Values(sensors);
        _model = now == null ? "planet" : now.Model ?? "";
        (_dark, _onTop) = (now?.Dark ?? false, now?.OnTop ?? false);
        Area? mine = now == null ? null : Displays.Find(now, monitors);
        _chosen = mine != null ? monitors.ToList().IndexOf(mine) : now == null ? Displays.Suggest(monitors) : -1;
        _screen = mine ?? now?.Screen ?? (_chosen >= 0 && monitors.Count > 0 ? monitors[_chosen] : new Area(0, 0, 1920, 480));

        foreach ((string name, string title) in new[] { ("", L.T("Come adesso", "As it is now")), ("planet", L.T("Pianeta", "Planet")), ("gauges", L.T("Quadranti", "Gauges")), ("minimal", L.T("Minimale", "Minimal")), ("empty", L.T("Vuota", "Empty")) })
        {
            if (name.Length == 0 && (now == null || now.Model != null))
            {
                continue;
            }
            string model = name;
            Button b = Look.Button(title, () =>
            {
                _model = model;
                Update();
            }, "chip");
            b.Tag = name;
            _models.Children.Add(b);
        }
        _other.Items.Add(new ComboBoxItem { Content = L.T("Non collegato...", "Not connected...") });
        foreach ((int w, int h) in Usual)
        {
            _other.Items.Add(new ComboBoxItem { Content = $"{w}×{h}", Tag = (w, h) });
        }
        _other.SelectedIndex = 0;
        _other.SelectionChanged += (_, _) =>
        {
            if (!_filling && (_other.SelectedItem as ComboBoxItem)?.Tag is ValueTuple<int, int> size)
            {
                Take(-1, new Area(0, 0, size.Item1, size.Item2));
            }
        };
        foreach (string place in new[] { L.T("Al centro", "In the middle"), L.T("In alto a sinistra", "Top left"), L.T("In alto a destra", "Top right"), L.T("In basso a sinistra", "Bottom left"), L.T("In basso a destra", "Bottom right") })
        {
            _corner.Items.Add(new ComboBoxItem { Content = place });
        }
        _corner.SelectedIndex = 0;
        _corner.SelectionChanged += (_, _) => Change();
        _width.TextChanged += (_, _) => Change();
        _height.TextChanged += (_, _) => Change();

        Button identify = Look.Button(L.T("Mostra i numeri sugli schermi", "Show the numbers on the screens"), Identify, "chip");
        identify.IsVisible = monitors.Count > 1;
        TextBlock by = Look.Text("×", "dim");
        by.VerticalAlignment = VerticalAlignment.Center;
        var sizes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        sizes.Children.AddRange([_width, by, _height, Look.Button(L.T("Tutto", "All of it"), () => Take(_chosen, _screen), "chip")]);
        var choices = Look.Column(12,
            Look.Text(L.T("Su quale schermo?", "On which screen?"), "h2"),
            _map,
            Look.Buttons(identify, _other),
            Look.Column(4, Look.Text(L.T("Dimensioni della plancia, in punti", "Size of the dashboard, in points"), "dim"), Look.Buttons(sizes, _corner)),
            Look.Column(4, Look.Text(L.T("Disegno", "Drawing"), "dim"), _models),
            Look.Check(L.T("Sfondo scuro al posto di quello di Windows", "Dark background instead of the one of Windows"), _dark, on =>
            {
                _dark = on;
                Update();
            }),
            Look.Check(L.T("Davanti alle altre finestre", "In front of the other windows"), _onTop, on =>
            {
                _onTop = on;
                Update();
            }),
            _note);
        Button show = Look.Button(L.T("Mostra qui", "Show here"), () => Done?.Invoke(Outcome.Panel), "primary");
        ToolTip.SetTip(show, L.T("La disegna Sensor Plus: non serve altro", "Sensor Plus draws it: nothing else is needed"));
        var foot = Look.Buttons(show,
            Look.Button(L.T("Usa Rainmeter", "Use Rainmeter"), () => Done?.Invoke(Outcome.Rainmeter)),
            Look.Button(L.T("Solo modifica", "Only edit"), () => Done?.Invoke(Outcome.Edit)));
        if (now != null)
        {
            foot.Children.Add(Look.Button(L.T("Annulla", "Cancel"), () => Done?.Invoke(Outcome.Cancel)));
        }
        var left = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 12 };
        left.Children.Add(new ScrollViewer { Content = choices, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 14, 0), Margin = new Thickness(0, 0, -14, 0) });
        left.Children.Add(foot.At(0, 1));
        var stage = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, BorderBrush = Look.Edge, BorderThickness = new Thickness(1), Child = _preview, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("400,*"), ColumnSpacing = 12, Margin = new Thickness(16) };
        root.Children.Add(Look.Card(left));
        root.Children.Add(stage.At(1));
        View = root;
        _map.SizeChanged += (_, _) => Map();
        Fill(now is { } n && mine != null ? (n.Width, n.Height) : (_screen.Width, _screen.Height));
        Update();
    }

    /// <summary>For the preview tool: what the buttons do.</summary>
    internal void Finish(Outcome what) => Done?.Invoke(what);

    internal void Pick(int width, int height, string? model)
    {
        _model = model ?? _model;
        Take(-1, new Area(0, 0, width, height));
    }

    private void Take(int index, Area screen)
    {
        (_chosen, _screen) = (index, screen);
        // a screen for working keeps its wallpaper, a small one that is there for this looks better dark
        Fill((screen.Width, screen.Height));
        if (index >= 0)
        {
            _filling = true;
            _other.SelectedIndex = 0;
            _filling = false;
        }
        Update();
    }

    private void Fill((int W, int H) size)
    {
        _filling = true;
        (_width.Text, _height.Text) = (size.W.ToString(CultureInfo.InvariantCulture), size.H.ToString(CultureInfo.InvariantCulture));
        _filling = false;
    }

    private void Change()
    {
        if (!_filling)
        {
            Update();
        }
    }

    private void Update()
    {
        if (_chosen < 0 && int.TryParse(_width.Text, out int typedW) && int.TryParse(_height.Text, out int typedH) && typedW is >= 320 and <= 8000 && typedH is >= 200 and <= 8000)
        {
            // not connected: its size is the one written
            _screen = new Area(_screen.Left, _screen.Top, typedW, typedH);
        }
        int w = int.TryParse(_width.Text, out int a) ? Math.Clamp(a, 320, _screen.Width) : _screen.Width;
        int h = int.TryParse(_height.Text, out int b) ? Math.Clamp(b, 200, _screen.Height) : _screen.Height;
        w = Math.Min(w, Math.Max(320, _screen.Width));
        bool whole = (w, h) == (_screen.Width, _screen.Height);
        _corner.IsVisible = !whole;
        int bar = _chosen >= 0 ? _taskbar(_chosen) : 0;
        int corner = _corner.SelectedIndex;
        (int x, int y) = whole ? (0, 0) : corner switch
        {
            1 => (0, 0),
            2 => (_screen.Width - w, 0),
            3 => (0, _screen.Height - bar - h),
            4 => (_screen.Width - w, _screen.Height - bar - h),
            _ => ((_screen.Width - w) / 2, (_screen.Height - h) / 2),
        };
        // a dark background, or one in front, covers the taskbar too
        int taken = whole && !_dark && !_onTop ? bar : 0;
        var board = _now?.Copy() ?? new Board();
        if (_model.Length > 0)
        {
            string? cpu = board.Pieces.FirstOrDefault(p => p.Kind is PieceKind.Planet or PieceKind.Gauge)?.Sensor ?? _cpu;
            List<Piece> before = board.Pieces;
            board.Pieces = [];
            (board.Width, board.Height, board.Taskbar) = (w, h, taken);
            foreach (Piece p in BoardModels.Make(_model, BoardSensors.For(_sensors, cpu), L.English, w, h - taken))
            {
                if (p.Kind == PieceKind.Fan && (before.FirstOrDefault(o => o.Kind == PieceKind.Fan && o.Sensor == p.Sensor)?.Label
                    ?? _fans.FirstOrDefault(f => f.Sensor == p.Sensor).Name) is { Length: > 0 } label)
                {
                    p.Label = label;
                }
                board.Add(p);
            }
            board.Model = _model;
        }
        else
        {
            var maker = new Maker(board, _sensors, L.English);
            BoardFit.To(board, w, h, taken, p =>
            {
                Scene s = maker.Make(p);
                return (s.PixelWidth, s.PixelHeight);
            });
        }
        (board.Left, board.Top, board.Screen, board.Dark, board.OnTop) = (_screen.Left + x, _screen.Top + Math.Max(0, y), _screen, _dark, _onTop);
        Result = board;
        _preview.Show(board, _sensors);
        _preview.Background(OperatingSystem.IsWindows() && !_dark && _chosen >= 0 && !_preview.Painter.Demo ? WindowsTools.Wallpaper(_screen.Left, _screen.Top) : null);
        foreach (Button m in _models.Children.OfType<Button>())
        {
            m.Classes.Set("on", m.Tag as string == _model);
        }
        _note.Text = _chosen >= 0 ? "" : L.T("Questo schermo non è collegato: la plancia compare da sola quando lo colleghi.", "This screen is not connected: the dashboard appears by itself when you connect it.");
        _note.IsVisible = _note.Text.Length > 0;
        Map();
    }

    /// <summary>The monitors as Windows places them; the area taken by the dashboard is filled.</summary>
    private void Map()
    {
        _map.Children.Clear();
        if (_monitors.Count == 0 || _map.Bounds.Width < 10)
        {
            return;
        }
        int left = _monitors.Min(m => m.Left);
        int top = _monitors.Min(m => m.Top);
        double k = Math.Min(_map.Bounds.Width / (_monitors.Max(m => m.Left + m.Width) - left), _map.Height / (_monitors.Max(m => m.Top + m.Height) - top));
        double dx = (_map.Bounds.Width - (_monitors.Max(m => m.Left + m.Width) - left) * k) / 2;
        int suggested = Displays.Suggest(_monitors);
        for (int i = 0; i < _monitors.Count; i++)
        {
            int index = i;
            Area m = _monitors[i];
            bool on = i == _chosen;
            var inside = new Canvas { ClipToBounds = true };
            if (on)
            {
                var area = new Border { Width = Result.Width * k, Height = Result.Height * k, Background = new SolidColorBrush(Color.Parse("#2D7FF9"), .35) };
                Canvas.SetLeft(area, (Result.Left - m.Left) * k);
                Canvas.SetTop(area, (Result.Top - m.Top) * k);
                inside.Children.Add(area);
            }
            TextBlock text = Look.Text($"{i + 1}  {m.Width}×{m.Height}");
            text.FontSize = 11;
            text.HorizontalAlignment = HorizontalAlignment.Center;
            var content = new Panel();
            content.Children.Add(inside);
            content.Children.Add(new Viewbox { Child = text, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(4) });
            var box = new Border
            {
                Width = Math.Max(12, m.Width * k - 4),
                Height = Math.Max(12, m.Height * k - 4),
                CornerRadius = new CornerRadius(5),
                ClipToBounds = true,
                Background = Look.Field,
                BorderBrush = on ? Look.Accent : Look.Edge,
                BorderThickness = new Thickness(on ? 2 : 1),
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = content,
            };
            ToolTip.SetTip(box, (i == 0 ? L.T("Schermo principale", "Main screen") : L.T("Schermo ", "Screen ") + (i + 1)) + (i == suggested && _monitors.Count > 1 ? L.T(", consigliato", ", suggested") : ""));
            box.PointerPressed += (_, e) =>
            {
                e.Handled = true;
                Take(index, m);
            };
            Canvas.SetLeft(box, dx + (m.Left - left) * k + 2);
            Canvas.SetTop(box, (m.Top - top) * k + 2);
            _map.Children.Add(box);
        }
    }

    /// <summary>A large number on each monitor for three seconds, also on one inside the case.</summary>
    private void Identify()
    {
        for (int i = 0; i < _monitors.Count; i++)
        {
            Area m = _monitors[i];
            var w = new Window
            {
                SystemDecorations = SystemDecorations.None,
                ShowInTaskbar = false,
                ShowActivated = false,
                Topmost = true,
                CanResize = false,
                Background = Look.Accent,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Width = 170,
                Height = 170,
                Position = new PixelPoint(m.Left + Math.Max(0, m.Width / 2 - 85), m.Top + Math.Max(0, m.Height / 2 - 85)),
                Content = new TextBlock { Text = (i + 1).ToString(CultureInfo.InvariantCulture), FontSize = 110, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            w.Show();
            DispatcherTimer.RunOnce(w.Close, TimeSpan.FromSeconds(3));
        }
    }
}

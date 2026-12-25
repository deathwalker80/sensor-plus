using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SensorPlus.Boards;
using SensorPlus.Core;

namespace SensorPlus.UI;

/// <summary>Editor of the dashboard: what is done here is seen at once on the monitor chosen, drawn by Sensor Plus or by Rainmeter.</summary>
internal sealed class DashboardPage : IPage
{
    private const double Wide = 2.6;
    private readonly MainWindow _window;
    private readonly TextBlock _outcome = Look.Text("", null, true);
    private readonly Button _monitor;
    private readonly ContentControl _view = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly Control _editor;
    private readonly Button _show;
    private readonly Button _hide;
    private readonly Border _details = new() { Classes = { "card" } };
    private readonly Border _palette = new() { Classes = { "card" } };
    private readonly Border _stage;
    private readonly Grid _body = new() { ColumnSpacing = 12, RowSpacing = 12 };
    private readonly WrapPanel _themes = new() { ItemSpacing = 6, LineSpacing = 6 };
    private readonly Button _install;
    private readonly Button _back;
    private readonly Button _undo;
    private readonly Button _redo;
    private readonly CheckBox _unlock;
    private readonly Border _live;
    private readonly TextBlock _liveText = Look.Text("");
    private readonly Slider _hue = new() { Minimum = 0, Maximum = 359, Width = 130, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    private readonly List<string> _past = [];
    private readonly List<string> _future = [];
    private readonly DispatcherTimer _later = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private readonly HashSet<int> _changed = [];
    private readonly HashSet<int> _onDesk = [];
    private Board? _board;
    private LiveBoard? _link;
    private bool _filling;
    private bool _onRainmeter;
    private bool _onPanel;
    private bool _busy;
    private bool _unsaved;
    private bool _fixed;
    private readonly List<(string Config, int Number, bool Open)> _others = [];
    private string _signature = "";
    private DateTime _iniTime;
    private DateTime _quiet;
    private string _asked = "";
    private (TextBox X, TextBox Y)? _places;

    /// <summary>Set by the preview tool: no Rainmeter, no Windows.</summary>
    public static bool Preview { get; set; }

    public Control View { get; }
    internal BoardCanvas Canvas { get; } = new();
    internal Board? Board => _board;

    public DashboardPage(MainWindow window)
    {
        _window = window;
        Canvas.Painter.Demo = Preview;
        Canvas.Painter.Past = window.History;
        Canvas.Painter.Music = Sound.Bands;
        Canvas.Painter.Volume = Sound.Volume;
        if (Preview)
        {
            Canvas.Painter.Clock = new DateTime(2026, 12, 23, 21, 34, 0);
        }
        _outcome.IsVisible = false;
        _show = Look.Button(L.T("Mostra sullo schermo", "Show on the screen"), ShowPanel, "primary");
        ToolTip.SetTip(_show, L.T("La disegna Sensor Plus: non serve altro", "Sensor Plus draws it: nothing else is needed"));
        _hide = Look.Button(L.T("Togli dallo schermo", "Take off the screen"), HidePanel);
        _install = Look.Button(L.T("Usa Rainmeter", "Use Rainmeter"), Install);
        _monitor = Look.Button("", () => Chooser());
        ToolTip.SetTip(_monitor, L.T("Cambia schermo, dimensioni e sfondo", "Change screen, size and background"));
        _back = Look.Button(L.T("Rimetti il Rainmeter di prima", "Put the old Rainmeter back"), Back);
        ToolTip.SetTip(_back, L.T("Ricarica la disposizione di Rainmeter salvata prima della plancia", "Loads the Rainmeter layout saved before the dashboard"));
        _undo = Look.Button("↶", () => Travel(_past, _future), "icon");
        _redo = Look.Button("↷", () => Travel(_future, _past), "icon");
        ToolTip.SetTip(_undo, L.T("Annulla (Ctrl+Z)", "Undo (Ctrl+Z)"));
        ToolTip.SetTip(_redo, L.T("Ripeti (Ctrl+Y)", "Redo (Ctrl+Y)"));
        _unlock = Look.Check(L.T("Sposta anche dal desktop", "Move from the desktop too"), false, on =>
        {
            if (!_filling && _board != null)
            {
                _board.Locked = !on;
                Keep();
                if (Real)
                {
                    foreach (Piece p in _board.Pieces)
                    {
                        RainmeterLink.Send($"!Draggable {(on ? 1 : 0)} \"{Core.Dashboard.Config(p.Slot)}\"");
                    }
                }
            }
        });
        _live = new Border
        {
            CornerRadius = new CornerRadius(15),
            Background = new SolidColorBrush(Color.Parse("#3FB950"), .16),
            Padding = new Thickness(12, 5),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _liveText,
        };
        _liveText.Foreground = Look.Good;

        var models = new MenuFlyout();
        foreach ((string name, string title) in new[] { ("planet", L.T("Pianeta", "Planet")), ("gauges", L.T("Quadranti", "Gauges")), ("minimal", L.T("Minimale", "Minimal")), ("empty", L.T("Vuota", "Empty")) })
        {
            var item = new MenuItem { Header = title };
            item.Click += (_, _) => Model(name);
            models.Items.Add(item);
        }
        Button model = Look.Button(L.T("Modelli", "Templates") + "  ▾", () => { });
        model.Flyout = models;
        var files = new MenuFlyout();
        var save = new MenuItem { Header = L.T("Esporta in un file...", "Export to a file...") };
        save.Click += async (_, _) => await Export();
        var open = new MenuItem { Header = L.T("Importa da un file...", "Import from a file...") };
        open.Click += async (_, _) => await Import();
        files.Items.Add(save);
        files.Items.Add(open);
        Button file = Look.Button("File  ▾", () => { });
        file.Flyout = files;

        foreach (string t in Palette.Names)
        {
            string theme = t;
            Palette c = Palette.For(t, 205);
            var b = new Button { Classes = { "swatch" }, Tag = t, Content = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                Background = t == "own" ? Rainbow() : new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Of(c.Pale), 0), new GradientStop(Of(c.Main), .75) },
                },
            } };
            ToolTip.SetTip(b, ThemeName(t));
            b.Click += (_, _) => Theme(theme);
            _themes.Children.Add(b);
        }
        _themes.VerticalAlignment = VerticalAlignment.Center;
        _themes.Children.Add(_hue);
        _hue.PropertyChanged += (_, e) =>
        {
            if (e.Property == RangeBase.ValueProperty && !_filling && _board != null && Math.Abs(_board.Hue - _hue.Value) >= 1)
            {
                Remember("hue");
                _board.Hue = Math.Round(_hue.Value);
                All();
            }
        };

        var first = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        first.Children.AddRange([_live, _show, _hide, _install, _back, _undo, _redo, model, file, _monitor, _themes, _unlock]);
        Canvas.HorizontalAlignment = HorizontalAlignment.Center;
        Canvas.VerticalAlignment = VerticalAlignment.Center;
        _stage = new Border
        {
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            BorderBrush = Look.Edge,
            BorderThickness = new Thickness(1),
            Child = Canvas,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
        };
        Canvas.Picked += Details;
        Canvas.Crossed += Remove;
        Canvas.Asked += Menu;
        Canvas.Starting += () => Remember(null);
        Canvas.Moved += (p, end) =>
        {
            Fields(p);
            if (Real && !Changed(p))
            {
                Link.Move(_board!, p);
            }
            else if (Changed(p))
            {
                Soon(p.Slot);
            }
            if (_onPanel)
            {
                _window.Panel?.Show(_board!);
            }
            if (end)
            {
                if (_past.Count > 0 && _past[^1] == _board!.Write())
                {
                    _past.RemoveAt(_past.Count - 1);
                    Marks();
                }
                else
                {
                    Save();
                }
                Details();
            }
        };
        Canvas.KeyDown += Keys;
        _later.Tick += (_, _) => Send();

        Palettes();
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 12, Margin = new Thickness(16) };
        root.Children.Add(Look.Column(8, first, _outcome));
        root.Children.Add(_body.At(0, 1));
        _editor = root;
        _view.Content = root;
        View = _view;
        root.SizeChanged += (_, _) => Shape();
        _live.IsVisible = _back.IsVisible = _unlock.IsVisible = _hide.IsVisible = false;
        Marks();
        Details();
    }

    private static Color Of(SkiaSharp.SKColor c) => Color.FromRgb(c.Red, c.Green, c.Blue);

    private static ConicGradientBrush Rainbow()
    {
        var b = new ConicGradientBrush();
        for (int i = 0; i <= 6; i++)
        {
            b.GradientStops.Add(new GradientStop(Of(SkiaSharp.SKColor.FromHsl(i * 60 % 360, 85, 58)), i / 6.0));
        }
        return b;
    }

    private static string ThemeName(string t) => t switch
    {
        "ice" => L.T("Ghiaccio", "Ice"),
        "neon" => "Neon",
        "amber" => L.T("Ambra", "Amber"),
        "green" => L.T("Verde", "Green"),
        "red" => L.T("Rosso", "Red"),
        "mono" => L.T("Acciaio", "Steel"),
        _ => L.T("Colore a scelta", "Your own colour"),
    };

    private static string KindName(PieceKind k) => k switch
    {
        PieceKind.Planet => L.T("Pianeta", "Planet"),
        PieceKind.Gauge => L.T("Quadrante", "Gauge"),
        PieceKind.Ring => L.T("Anello", "Ring"),
        PieceKind.Fan => L.T("Ventola", "Fan"),
        PieceKind.Value => L.T("Numero", "Number"),
        PieceKind.Bar => L.T("Barra", "Bar"),
        PieceKind.Graph => L.T("Grafico", "Graph"),
        PieceKind.Network => L.T("Rete", "Network"),
        PieceKind.Music => L.T("Musica", "Music"),
        PieceKind.Volume => "Volume",
        PieceKind.Clock => L.T("Orologio", "Clock"),
        PieceKind.Text => L.T("Scritta", "Text"),
        _ => L.T("Pannello", "Panel"),
    };

    private bool Real => _onRainmeter && !Preview;

    /// <summary>Whoever asks for it is about to send something: for a while the places in Rainmeter's file can be older than these.</summary>
    private LiveBoard Link
    {
        get
        {
            _quiet = DateTime.UtcNow.AddSeconds(12);
            return Linked;
        }
    }

    private LiveBoard Linked => _link ??= new LiveBoard(WindowsTools.RainmeterData, WindowsTools.SkinsFolder(), RainmeterLink.Send);

    // --- what the page shows

    public void Display(Snapshot s)
    {
        if (s.Sensors.Count == 0)
        {
            return;
        }
        Canvas.Values(s.Sensors);
        if (_board == null)
        {
            First(s.Sensors);
            if (_board == null)
            {
                return;
            }
        }
        string signature = string.Join('\n', s.Sensors.Where(x => x.Value.HasValue).Select(x => x.Raw.Id + x.Name));
        if (signature != _signature)
        {
            _signature = signature;
            Canvas.Show(_board!, s.Sensors);
            if (!_details.IsKeyboardFocusWithin)
            {
                Details();
            }
        }
        Rainmeter();
    }

    /// <summary>Is the dashboard on the desktop now? Where were its pieces dragged to?</summary>
    private void Rainmeter()
    {
        string? saved = _window.Engine.Ask(x => x.DashboardBefore);
        bool on = false;
        if (!Preview && OperatingSystem.IsWindows() && WindowsTools.RainmeterFound())
        {
            string ini = Path.Combine(WindowsTools.RainmeterData, "Rainmeter.ini");
            try
            {
                DateTime time = File.GetLastWriteTimeUtc(ini);
                on = _onRainmeter && time == _iniTime;
                if (time != _iniTime && DateTime.UtcNow > _quiet && !Canvas.Dragging)
                {
                    _iniTime = time;
                    string text = File.ReadAllText(ini);
                    _onDesk.Clear();
                    _onDesk.UnionWith(System.Text.RegularExpressions.Regex.Matches(text, @"\[SensorPlus\\Pieces\\(\d\d)\]\s*Active=[1-9]", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                        .Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)));
                    on = _onDesk.Count > 0;
                    if (on && !_board!.Locked)
                    {
                        Follow(text);
                    }
                    Around(text);
                }
                else if (time != _iniTime)
                {
                    on = _onRainmeter;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                on = _onRainmeter;
            }
            on = on && RainmeterLink.Open;
            _back.IsVisible = on && saved != null && WindowsTools.LayoutExists(saved);
        }
        else if (Preview)
        {
            on = _onRainmeter;
        }
        _onRainmeter = on;
        _onPanel = Preview ? _onPanel : _window.Panel?.On == true;
        bool away = _onPanel && !Preview && _window.Panel?.Visible != true;
        _install.IsVisible = !on && !_fixed;
        if (_fixed && (on || _onPanel))
        {
            _fixed = false;
            Details();
        }
        _show.IsVisible = !_onPanel && !_fixed;
        string show = on ? L.T("Senza Rainmeter", "Without Rainmeter") : L.T("Mostra sullo schermo", "Show on the screen");
        if (_show.Content as string != show)
        {
            // already there through Rainmeter: the panel of Sensor Plus is only another way
            _show.Content = show;
            _show.Classes.Set("primary", !on);
        }
        _hide.IsVisible = _onPanel;
        _unlock.IsVisible = on;
        _live.IsVisible = on || _onPanel || _fixed;
        if (_onPanel && !Preview)
        {
            _back.IsVisible = saved != null && RainmeterLink.Open && WindowsTools.LayoutExists(saved);
        }
        string? problem = on ? _link?.Problem : away ? L.T("Schermo non collegato", "Screen not connected") : null;
        _liveText.Text = problem ?? "●  " + (_fixed ? L.T("Già sullo schermo", "Already on the screen") : on ? L.T("Dal vivo su Rainmeter", "Live on Rainmeter") : L.T("Dal vivo sullo schermo", "Live on the screen"));
        _liveText.Foreground = problem != null ? Look.Warn : Look.Good;
    }

    /// <summary>For the preview tool: the state with the dashboard shown.</summary>
    internal void PretendLive()
    {
        _onPanel = true;
        Rainmeter();
    }

    /// <summary>For the preview tool: a monitor of another shape, chosen as a person does.</summary>
    internal void PretendMonitor(int width, int height)
    {
        Board then = _board!.Copy();
        BoardFit.To(then, width, height, 0, p => (Canvas.SceneOf(p).PixelWidth, Canvas.SceneOf(p).PixelHeight));
        then.Screen = new Area(0, 0, width, height);
        Replace(then);
    }

    private void Follow(string ini)
    {
        bool some = false;
        foreach ((int slot, (int x, int y)) in Core.Dashboard.ReadPlaces(ini, _board!))
        {
            if (_board!.Pieces.FirstOrDefault(p => p.Slot == slot) is { } p && (p.X != x || p.Y != y))
            {
                if (!some)
                {
                    Remember(null);
                }
                (p.X, p.Y, some) = (x, y, true);
            }
        }
        if (some)
        {
            Save();
            Canvas.InvalidateVisual();
            Details();
        }
    }

    private void First(IReadOnlyList<SensorState> all)
    {
        Board? saved = _window.Engine.Ask(s => s.Board?.Copy());
        if (saved == null && Already() is { } there)
        {
            // it is on the screen already: straight to its pieces, with nothing to ask
            _fixed = true;
            _view.Content = _editor;
            Begin(there, all);
            Details();
            return;
        }
        if (saved == null)
        {
            // never done before: it asks which screen it is for
            if (_view.Content == _editor)
            {
                Chooser();
            }
            return;
        }
        Displays.Follow(saved, Monitors);
        Begin(saved, all);
    }

    /// <summary>For the preview tool: the old dashboard is on this monitor, with a skin of others.</summary>
    internal static Area? PretendFixed { get; set; }

    /// <summary>The dashboard of before the editor, when it is the one on the screen: the same drawing, made of pieces.</summary>
    private Board? Already()
    {
        Area? screen = PretendFixed;
        (string? cpu, List<(string Sensor, string Name)> fans) old = (null, []);
        if (!Preview && OperatingSystem.IsWindows() && WindowsTools.RainmeterFound() && RainmeterLink.Open)
        {
            try
            {
                screen = Core.Dashboard.Fixed(File.ReadAllText(Path.Combine(WindowsTools.RainmeterData, "Rainmeter.ini")), Monitors);
                old = screen == null ? old : WindowsTools.OldDashboard();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
        if (screen == null)
        {
            return null;
        }
        if (Preview)
        {
            _others.AddRange([(@"Ageo\Time and Date", 1, true), (@"Ageo\Time Of Day", 1, false)]);
        }
        var board = new Board { Left = screen.Left, Top = screen.Top, Width = screen.Width, Height = screen.Height, Screen = screen, Model = "planet" };
        int fans = 0;
        foreach (Piece p in BoardModels.Make("planet", BoardSensors.For(Sensors, old.cpu), L.English, screen.Width, screen.Height))
        {
            if (p.Kind == PieceKind.Fan && old.fans.ElementAtOrDefault(fans++) is { Sensor: not null } fan && Sensors.Any(x => x.Raw.Id == fan.Sensor))
            {
                // the fans it shows now, with their names
                (p.Sensor, p.Label) = (fan.Sensor, fan.Name.Length > 0 ? fan.Name : p.Label);
            }
            board.Add(p);
        }
        return board;
    }

    /// <summary>The first change to the old dashboard: its pieces take its place on the screen.</summary>
    private void TakeOver()
    {
        if (_fixed)
        {
            _fixed = false;
            Install();
        }
    }

    /// <summary>Skins of others on the same monitor, open now or closed from here.</summary>
    private void Around(string ini)
    {
        Area screen = _board!.Screen ?? new Area(_board.Left, _board.Top, _board.Width, _board.Height);
        List<(string Config, int Number)> open = Core.Dashboard.Others(ini, screen, Monitors, WindowsTools.SkinsFolder());
        List<(string Config, int Number, bool Open)> now = [.. open.Select(o => (o.Config, o.Number, true)), .. _others.Where(o => !o.Open && open.All(x => x.Config != o.Config))];
        if (!now.SequenceEqual(_others))
        {
            _others.Clear();
            _others.AddRange(now);
            if (Canvas.Chosen == null)
            {
                Details();
            }
        }
    }

    private void Turn((string Config, int Number, bool Open) skin)
    {
        if (!Preview)
        {
            string? file = Core.Dashboard.FileOf(WindowsTools.SkinsFolder(), skin.Config, skin.Number);
            _quiet = DateTime.UtcNow.AddSeconds(12);
            if (!RainmeterLink.Send(skin.Open || file == null ? $"!DeactivateConfig \"{skin.Config}\"" : $"!ActivateConfig \"{skin.Config}\" \"{file}\""))
            {
                Tell(L.T("Rainmeter è chiuso.", "Rainmeter is closed."), false);
                return;
            }
        }
        _others[_others.IndexOf(skin)] = skin with { Open = !skin.Open };
        Details();
    }

    private void Begin(Board board, IReadOnlyList<SensorState> all)
    {
        _board = board;
        _filling = true;
        _unlock.IsChecked = !_board.Locked;
        _hue.Value = _board.Hue;
        _filling = false;
        Canvas.Show(_board, all);
        Marks();
        Shape();
        Wallpaper();
    }

    private IReadOnlyList<Area> Monitors => Preview ? PreviewMonitors : BoardPanel.Monitors(_window);

    /// <summary>For the preview tool.</summary>
    internal static IReadOnlyList<Area> PreviewMonitors { get; set; } = [new(0, 0, 2560, 1440), new(2560, 360, 1920, 1080), new(320, 1440, 1920, 480)];

    private int Taskbar(int monitor)
    {
        if (Preview || monitor >= Monitors.Count)
        {
            return 0;
        }
        Area m = Monitors[monitor];
        Avalonia.Platform.Screen? s = _window.Screens.All.FirstOrDefault(x => x.Bounds.X == m.Left && x.Bounds.Y == m.Top);
        return s == null ? 0 : Math.Max(0, s.Bounds.Bottom - s.WorkingArea.Bottom);
    }

    internal ScreenChooser? Asking { get; private set; }

    /// <summary>Which screen, how large, with what drawing.</summary>
    internal ScreenChooser Chooser()
    {
        (string? cpu, List<(string Sensor, string Name)> fans) old = _board == null && OperatingSystem.IsWindows() && !Preview ? WindowsTools.OldDashboard() : (null, []);
        var c = new ScreenChooser(_board, Monitors, Taskbar, Sensors, _window.History, Preview, old.cpu, old.fans);
        c.Done += what =>
        {
            _view.Content = _editor;
            if (what == ScreenChooser.Outcome.Cancel)
            {
                return;
            }
            Board then = c.Result;
            _fixed = false;
            if (_board == null)
            {
                Begin(then, Sensors);
                Keep();
            }
            else
            {
                then.Locked = _board.Locked;
                Replace(then);
                Wallpaper();
            }
            // the old steps belong to another screen
            _past.Clear();
            _future.Clear();
            Marks();
            if (what == ScreenChooser.Outcome.Panel)
            {
                ShowPanel();
            }
            else if (what == ScreenChooser.Outcome.Rainmeter)
            {
                Install();
            }
        };
        _view.Content = c.View;
        return Asking = c;
    }

    /// <summary>Wide and low monitors: the picture takes the whole width, the rest goes under it. The others: side by side.</summary>
    private void Shape()
    {
        if (_board == null)
        {
            return;
        }
        bool wide = _board.Width / (double)_board.Height >= Wide;
        string shape = wide ? "wide" : "tall";
        if (_body.Tag as string != shape)
        {
            _body.Tag = shape;
            _body.Children.Clear();
            _body.ColumnDefinitions = new ColumnDefinitions(wide ? "300,*" : "*,300");
            _body.RowDefinitions = new RowDefinitions(wide ? "Auto,*" : "Auto,*");
            if (wide)
            {
                Grid.SetColumnSpan(_stage, 2);
                Grid.SetRowSpan(_stage, 1);
                _body.Children.Add(_stage.At(0));
                _body.Children.Add(_palette.At(0, 1));
                _body.Children.Add(_details.At(1, 1));
            }
            else
            {
                Grid.SetColumnSpan(_stage, 1);
                Grid.SetRowSpan(_stage, 2);
                _body.Children.Add(_stage.At(0));
                _body.Children.Add(_palette.At(1));
                _body.Children.Add(_details.At(1, 1));
            }
        }
        // on a low window the picture leaves room for what is under it
        _stage.MaxHeight = wide ? Math.Max(150, _body.Bounds.Height - 190) : double.PositiveInfinity;
    }

    private static readonly PieceKind[] Kinds = [PieceKind.Gauge, PieceKind.Ring, PieceKind.Value, PieceKind.Bar, PieceKind.Graph, PieceKind.Fan, PieceKind.Planet, PieceKind.Clock,
        PieceKind.Music, PieceKind.Volume, PieceKind.Network, PieceKind.Text, PieceKind.Panel];

    private void Palettes()
    {
        var chips = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        foreach (PieceKind k in Kinds)
        {
            chips.Children.Add(Chip(k));
        }
        _palette.Child = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = Look.Column(10, Look.Text(L.T("Aggiungi un pezzo", "Add a piece"), "h2"),
                Look.Text(L.T("Premi, o trascinalo dove lo vuoi.", "Press it, or drag it where you want it."), "dim", true), chips),
        };
    }

    /// <summary>Pressed, the piece goes where there is room; dragged on the picture, where the mouse is.</summary>
    private Button Chip(PieceKind k)
    {
        Point? from = null;
        Piece? made = null;
        bool dragged = false;
        Button b = null!;
        b = Look.Button("+ " + KindName(k), () =>
        {
            if (!dragged)
            {
                Add(k);
            }
            dragged = false;
        }, "chip");
        b.AddHandler(InputElement.PointerPressedEvent, (_, e) => (from, made, dragged) = (e.GetPosition(b), null, false), Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        b.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
        {
            if (from is not { } start || _board == null)
            {
                return;
            }
            Point way = e.GetPosition(b) - start;
            if (!dragged && Math.Abs(way.X) + Math.Abs(way.Y) < 8)
            {
                return;
            }
            dragged = true;
            b.Cursor = new Cursor(StandardCursorType.DragCopy);
            Point at = e.GetPosition(Canvas);
            if (made == null && new Rect(Canvas.Bounds.Size).Contains(at))
            {
                made = Drop(k, at);
                if (made != null)
                {
                    // hanging from the mouse by its middle, also where it is still half outside
                    Scene s = Canvas.SceneOf(made);
                    (int x, int y) = Canvas.OnBoard(at);
                    (made.X, made.Y) = (x - s.PixelWidth / 2, y - s.PixelHeight / 2);
                    Canvas.Grab(made, at);
                }
            }
            if (made != null)
            {
                Canvas.Drag(at, e.KeyModifiers.HasFlag(KeyModifiers.Alt));
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel | Avalonia.Interactivity.RoutingStrategies.Bubble, true);
        void End()
        {
            from = null;
            b.Cursor = Cursor.Default;
            if (made != null)
            {
                made = null;
                Canvas.Drop();
            }
        }
        b.AddHandler(InputElement.PointerReleasedEvent, (_, _) => End(), Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        b.PointerCaptureLost += (_, _) => End();
        return b;
    }

    /// <summary>A new piece with its middle at this point of the picture.</summary>
    internal Piece? Drop(PieceKind k, Point at)
    {
        (int x, int y) = Canvas.OnBoard(at);
        var p = new Piece { Kind = k };
        return Add(p, true, (x, y)) ? p : null;
    }

    /// <summary>The right button.</summary>
    private void Menu(Piece? it, Point at)
    {
        var menu = new MenuFlyout();
        MenuItem Item(string text, Action? done, IEnumerable<MenuItem>? more = null)
        {
            var i = new MenuItem { Header = text };
            if (done != null)
            {
                i.Click += (_, _) => done();
            }
            foreach (MenuItem m in more ?? [])
            {
                i.Items.Add(m);
            }
            return i;
        }
        if (it != null)
        {
            menu.Items.Add(Item(L.T("Togli", "Remove") + "  (" + L.T("Canc", "Del") + ")", () => Remove(it)));
            menu.Items.Add(Item(L.T("Duplica", "Duplicate") + "  (Ctrl+D)", () => Duplicate(it)));
            if (Looks(it).Length > 0)
            {
                menu.Items.Add(Item(L.T("Cambia aspetto", "Change its look"), null, Looks(it).Where(k => k != it.Kind).Select(k => Item(KindName(k), () => Become(it, k)))));
            }
        }
        else
        {
            menu.Items.Add(Item(L.T("Aggiungi qui", "Add here"), null, Kinds.Select(k => Item(KindName(k), () => Drop(k, at)))));
            menu.Items.Add(Item(L.T("Togli tutto", "Remove everything"), Empty));
        }
        menu.ShowAt(Canvas, true);
    }

    /// <summary>The ways to show the same sensor.</summary>
    private static PieceKind[] Looks(Piece p) => p.Kind is PieceKind.Gauge or PieceKind.Ring or PieceKind.Value or PieceKind.Bar or PieceKind.Graph && p.Sensor != null
        ? p.Sensor is "ram" or "vram" ? [PieceKind.Gauge, PieceKind.Ring, PieceKind.Value, PieceKind.Bar] : [PieceKind.Gauge, PieceKind.Ring, PieceKind.Value, PieceKind.Bar, PieceKind.Graph] : [];

    internal void Become(Piece p, PieceKind k)
    {
        Scene old = Canvas.SceneOf(p);
        (int x, int y) = (p.X + old.PixelWidth / 2, p.Y + old.PixelHeight / 2);
        Edit(p, null, n =>
        {
            (n.Kind, n.Width, n.Height, n.Drive, n.Second, n.Flip, n.Min, n.Max) = (k, 0, 0, null, null, false, null, null);
            Middle(n, new Maker(_board!, Sensors, L.English).Make(n), x, y);
        });
        Details();
    }

    private void Empty()
    {
        if (_board is { Pieces.Count: > 0 })
        {
            Remember(null);
            Board then = _board.Copy();
            then.Pieces.Clear();
            Canvas.Choose(null);
            Replace(then);
            Save();
        }
    }

    // --- changes

    private IReadOnlyList<SensorState> Sensors => _window.Last?.Sensors ?? [];

    /// <summary>Keeps the board of now, to go back to it. The same reason twice in a row counts once.</summary>
    private void Remember(string? reason)
    {
        if (_board == null || (reason != null && reason == _asked))
        {
            return;
        }
        _asked = reason ?? "";
        _past.Add(_board.Write());
        if (_past.Count > 60)
        {
            _past.RemoveAt(0);
        }
        _future.Clear();
        Marks();
    }

    private void Travel(List<string> from, List<string> to)
    {
        if (from.Count == 0 || _board == null)
        {
            return;
        }
        to.Add(_board.Write());
        Board then = Core.Board.Read(from[^1]);
        from.RemoveAt(from.Count - 1);
        _asked = "";
        // the monitor and the lock are not part of the drawing
        if ((then.Left, then.Top, then.Width, then.Height) == (_board.Left, _board.Top, _board.Width, _board.Height))
        {
            then.Locked = _board.Locked;
            Replace(then);
        }
    }

    private void Replace(Board then)
    {
        HashSet<int> gone = _board!.Pieces.Select(p => p.Slot).Except(then.Pieces.Select(p => p.Slot)).ToHashSet();
        Board old = _board;
        _board = then;
        _filling = true;
        _hue.Value = then.Hue;
        _filling = false;
        Canvas.Show(then, Sensors);
        if (Real)
        {
            foreach (int slot in gone)
            {
                Link.Remove(old, slot);
                _onDesk.Remove(slot);
            }
        }
        All();
        Shape();
        Details();
    }

    /// <summary>Every piece is drawn again, here and on the desktop.</summary>
    private void All()
    {
        foreach (Piece p in _board!.Pieces)
        {
            _changed.Add(p.Slot);
        }
        Canvas.Show(_board, Sensors);
        Keep();
        Marks();
        Later();
    }

    private void Soon(int slot)
    {
        _changed.Add(slot);
        Canvas.Show(_board!, Sensors);
        // the planet names the others when they are in alarm
        foreach (Piece p in _board!.Pieces.Where(p => p.Kind == PieceKind.Planet && p.Slot != slot && !Canvas.Dragging))
        {
            _changed.Add(p.Slot);
        }
        Later();
    }

    private void Later()
    {
        if (!_later.IsEnabled)
        {
            _later.Start();
        }
    }

    private void Send()
    {
        _later.Stop();
        if (_unsaved && _board != null)
        {
            _unsaved = false;
            Board copy = _board.Copy();
            _window.Engine.Change(s => s.Board = copy);
        }
        if (_onPanel && _board != null)
        {
            _window.Panel?.Show(_board);
        }
        if (Real && _board != null)
        {
            foreach (Piece p in _board.Pieces.Where(p => _changed.Contains(p.Slot)))
            {
                Link.Show(_board, p, Canvas.SceneOf(p), _onDesk.Add(p.Slot));
            }
        }
        _changed.Clear();
    }

    private readonly Dictionary<int, string> _sizes = [];

    /// <summary>Its size changed: a new place alone needs no new files.</summary>
    private bool Changed(Piece p)
    {
        string now = $"{p.Scale}|{p.Width}|{p.Height}";
        bool changed = _sizes.TryGetValue(p.Slot, out string? before) && before != now;
        _sizes[p.Slot] = now;
        return changed;
    }

    /// <summary>Written a moment later: a slider would write the file at every step.</summary>
    private void Save()
    {
        // changed by hand: it is not the ready-made one any more
        _board!.Model = null;
        Keep();
    }

    private void Keep()
    {
        _unsaved = true;
        Later();
        TakeOver();
    }

    private void Edit(Piece p, string? reason, Action<Piece> change)
    {
        if (_filling)
        {
            return;
        }
        // a text box tells of its first text too, a moment after being made
        Piece after = p.Copy();
        change(after);
        if (System.Text.Json.JsonSerializer.Serialize(after) == System.Text.Json.JsonSerializer.Serialize(p))
        {
            return;
        }
        Remember(reason == null ? null : reason + p.Slot);
        change(p);
        _sizes[p.Slot] = $"{p.Scale}|{p.Width}|{p.Height}";
        Soon(p.Slot);
        Save();
    }

    private void Marks()
    {
        _undo.IsEnabled = _past.Count > 0;
        _redo.IsEnabled = _future.Count > 0;
        foreach (Button b in _themes.Children.OfType<Button>())
        {
            b.Classes.Set("on", b.Tag as string == _board?.Theme);
        }
        _hue.IsVisible = _board?.Theme == "own";
        _monitor.Content = L.T("Schermo", "Screen") + (_board == null ? "" : $"  {_board.Width}×{_board.Height}");
    }

    private void Theme(string t)
    {
        if (_board != null && _board.Theme != t)
        {
            Remember(null);
            _board.Theme = t;
            All();
        }
    }

    private void Model(string name)
    {
        if (_board == null)
        {
            return;
        }
        Remember(null);
        Board then = _board.Copy();
        then.Pieces.Clear();
        // the CPU temperature and the names chosen before go on
        string? cpu = _board.Pieces.FirstOrDefault(p => p.Kind is PieceKind.Planet or PieceKind.Gauge)?.Sensor;
        foreach (Piece p in BoardModels.Make(name, BoardSensors.For(Sensors, cpu), L.English, then.Width, then.Floor))
        {
            if (p.Kind == PieceKind.Fan && _board.Pieces.FirstOrDefault(o => o.Kind == PieceKind.Fan && o.Sensor == p.Sensor)?.Label is { } label)
            {
                p.Label = label;
            }
            then.Add(p);
        }
        then.Model = name;
        Canvas.Choose(null);
        Replace(then);
    }

    private void Add(PieceKind k) => Add(new Piece { Kind = k }, true);

    /// <summary>From the list of the sensors: a number, a ring or a fan, as it suits.</summary>
    public void Add(SensorState s)
    {
        if (_board == null && _window.Last is { } last)
        {
            Display(last);
        }
        Add(s.Raw switch
        {
            { Kind: SensorKind.Fan } => new Piece { Kind = PieceKind.Fan, Sensor = s.Raw.Id },
            { Class: HardwareClass.Storage, Kind: SensorKind.Temperature, Drive: { } d } => new Piece { Kind = PieceKind.Ring, Sensor = s.Raw.Id, Drive = d.Split(' ')[0] },
            { Kind: SensorKind.Temperature or SensorKind.Load } => new Piece { Kind = PieceKind.Gauge, Sensor = s.Raw.Id },
            _ => new Piece { Kind = PieceKind.Value, Sensor = s.Raw.Id },
        }, false);
    }

    /// <summary>With its middle here, and all of it inside when it fits.</summary>
    private void Middle(Piece p, Scene s, int x, int y) => (p.X, p.Y) = (Math.Clamp(x - s.PixelWidth / 2, 0, Math.Max(0, _board!.Width - s.PixelWidth)), Math.Clamp(y - s.PixelHeight / 2, 0, Math.Max(0, _board.Height - s.PixelHeight)));

    /// <summary>At: where its middle goes; else where there is room.</summary>
    private bool Add(Piece p, bool choose, (int X, int Y)? at = null)
    {
        if (_board == null)
        {
            return false;
        }
        BoardSensors usual = BoardSensors.For(Sensors);
        if (choose)
        {
            switch (p.Kind)
            {
                case PieceKind.Planet:
                    (p.Sensor, p.Second) = (usual.CpuTemperature, usual.GpuTemperature);
                    break;
                case PieceKind.Gauge:
                    (p.Sensor, p.Second) = (usual.CpuTemperature, usual.CpuLoad);
                    break;
                case PieceKind.Ring:
                    string? free = usual.Disks.Select(d => d.Drive).FirstOrDefault(d => _board.Pieces.All(o => o.Drive != d));
                    (p.Drive, p.Sensor) = usual.Disks.FirstOrDefault(d => d.Drive == free) is { Drive: not null } disk ? (disk.Drive, disk.Temperature) : (null, usual.CpuTemperature);
                    break;
                case PieceKind.Fan:
                    p.Sensor = new[] { usual.Fan, usual.Pump }.FirstOrDefault(f => f != null && _board.Pieces.All(o => o.Sensor != f)) ?? usual.Fan;
                    break;
                case PieceKind.Bar:
                    p.Sensor = "ram";
                    break;
                case PieceKind.Value:
                case PieceKind.Graph:
                    p.Sensor = usual.CpuTemperature;
                    break;
                case PieceKind.Text:
                    p.Label = L.T("TESTO", "TEXT");
                    break;
            }
        }
        Remember(null);
        if (at is { } middle)
        {
            Scene s = new Maker(_board, Sensors, L.English).Make(p);
            Middle(p, s, middle.X, middle.Y);
        }
        else
        {
            (p.X, p.Y) = Free(p);
        }
        if (_board.Add(p) == null)
        {
            Tell(L.T($"Una plancia può avere al massimo {Piece.Most} pezzi.", $"A dashboard can have {Piece.Most} pieces at most."), false);
            return false;
        }
        Soon(p.Slot);
        Save();
        Canvas.Choose(p.Slot);
        return true;
    }

    /// <summary>First room without other pieces, else the middle.</summary>
    private (int X, int Y) Free(Piece p)
    {
        Scene s = new Maker(_board!, Sensors, L.English).Make(p);
        List<Rect> taken = _board!.Pieces.Where(o => o.Kind != PieceKind.Panel).Select(o =>
        {
            Scene x = Canvas.SceneOf(o);
            return new Rect(o.X - 8, o.Y - 8, x.PixelWidth + 16, x.PixelHeight + 16);
        }).ToList();
        for (int x = 24; x + s.PixelWidth <= _board.Width - 10; x += 20)
        {
            for (int y = Math.Max(20, _board.Floor - BoardModels.Height + 20); y + s.PixelHeight <= _board.Floor - 10; y += 20)
            {
                var r = new Rect(x, y, s.PixelWidth, s.PixelHeight);
                if (taken.All(t => !t.Intersects(r)))
                {
                    return (x, y);
                }
            }
        }
        return ((_board.Width - s.PixelWidth) / 2, (_board.Height - s.PixelHeight) / 2);
    }

    private void Remove(Piece p)
    {
        Remember(null);
        _board!.Pieces.Remove(p);
        if (Real)
        {
            Link.Remove(_board, p.Slot);
        }
        _onDesk.Remove(p.Slot);
        Canvas.Choose(null);
        Canvas.Show(_board, Sensors);
        Save();
        Details();
    }

    private void Duplicate(Piece p)
    {
        Piece copy = p.Copy();
        Remember(null);
        if (_board!.Add(copy) != null)
        {
            (copy.X, copy.Y) = (Math.Min(p.X + 24, _board.Width - 40), Math.Min(p.Y + 24, _board.Height - 40));
            Soon(copy.Slot);
            Save();
            Canvas.Choose(copy.Slot);
        }
    }

    private void Keys(object? sender, KeyEventArgs e)
    {
        bool control = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (control && e.Key is Key.Z or Key.Y && control)
        {
            if (e.Key == Key.Z)
            {
                Travel(_past, _future);
            }
            else
            {
                Travel(_future, _past);
            }
            e.Handled = true;
            return;
        }
        if (Canvas.Chosen is not { } slot || _board?.Pieces.FirstOrDefault(p => p.Slot == slot) is not { } it)
        {
            return;
        }
        int step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
        (int dx, int dy) = e.Key switch { Key.Left => (-step, 0), Key.Right => (step, 0), Key.Up => (0, -step), Key.Down => (0, step), _ => (0, 0) };
        if (dx != 0 || dy != 0)
        {
            Remember("keys" + slot);
            it.X = Math.Clamp(it.X + dx, -200, _board.Width - 20);
            it.Y = Math.Clamp(it.Y + dy, -200, _board.Height - 10);
            if (Real)
            {
                Link.Move(_board, it);
            }
            Fields(it);
            Canvas.InvalidateVisual();
            Save();
        }
        else if (e.Key == Key.Delete)
        {
            Remove(it);
        }
        else if (e.Key == Key.D && control)
        {
            Duplicate(it);
        }
        else if (e.Key == Key.Escape)
        {
            Canvas.Choose(null);
        }
        else
        {
            return;
        }
        e.Handled = true;
    }

    // --- the chosen piece

    private void Fields(Piece p)
    {
        if (_places is { } f && Canvas.Chosen == p.Slot)
        {
            _filling = true;
            (f.X.Text, f.Y.Text) = (p.X.ToString(CultureInfo.InvariantCulture), p.Y.ToString(CultureInfo.InvariantCulture));
            _filling = false;
        }
    }

    private string NameOf(Piece p)
    {
        string? about = p.Kind switch
        {
            PieceKind.Ring when p.Drive != null => p.Drive,
            PieceKind.Planet or PieceKind.Panel or PieceKind.Music or PieceKind.Clock or PieceKind.Volume or PieceKind.Network => null,
            _ => p.Label ?? (p.Sensor is "ram" or "vram" ? p.Sensor.ToUpperInvariant() : Sensors.FirstOrDefault(s => s.Raw.Id == p.Sensor)?.Name),
        };
        if (p.Kind == PieceKind.Text && !string.IsNullOrWhiteSpace(about))
        {
            return about;
        }
        return KindName(p.Kind) + (string.IsNullOrWhiteSpace(about) || about == KindName(p.Kind) ? "" : "  " + about);
    }

    /// <summary>With no piece chosen: all of them, each with what takes it off.</summary>
    private Control List()
    {
        Border Entry(string name, string button, string tip, Action press, Action? choose, int? slot, bool faint = false)
        {
            TextBlock text = Look.Text(name, faint ? "dim" : null);
            text.VerticalAlignment = VerticalAlignment.Center;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            Button b = Look.Button(button, press, "chip");
            ToolTip.SetTip(b, tip);
            Avalonia.Automation.AutomationProperties.SetName(b, tip);
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
            g.Children.Add(text);
            g.Children.Add(b.At(1));
            var row = new Border { Child = g, Width = _body.Tag as string == "tall" ? 264 : 236, Padding = new Thickness(10, 3, 3, 3), CornerRadius = new CornerRadius(8), Background = Look.Back };
            ToolTip.SetTip(text, name);
            if (choose != null)
            {
                row.Cursor = new Cursor(StandardCursorType.Hand);
                row.PointerPressed += (_, _) => choose();
                row.PointerEntered += (_, _) => Canvas.Point(slot);
                row.PointerExited += (_, _) => Canvas.Point(null);
            }
            return row;
        }
        string off = L.T("Togli", "Remove");
        var pieces = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
        foreach (Piece p in _board?.Pieces ?? [])
        {
            Piece it = p;
            string name = NameOf(p);
            pieces.Children.Add(Entry(name, off, off + " " + name, () => Remove(it), () =>
            {
                Canvas.Choose(it.Slot);
                Canvas.Focus();
            }, it.Slot));
        }
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        head.Children.Add(Look.Text(L.T("Pezzi", "Pieces") + $"  {_board?.Pieces.Count ?? 0}", "h2"));
        Button all = Look.Button(L.T("Togli tutto", "Remove everything"), Empty, "chip");
        all.IsVisible = _board is { Pieces.Count: > 0 };
        head.Children.Add(all.At(1));
        StackPanel column = Look.Column(10, head);
        if (_fixed)
        {
            TextBlock note = Look.Text(L.T("È la plancia che hai già sullo schermo. Alla prima modifica diventa a pezzi anche lì; la disposizione di adesso viene salvata.",
                "It is the dashboard you already have on the screen. At the first change it becomes made of pieces there too; the layout of now is saved."), null, true);
            note.Foreground = Look.Good;
            column.Children.Add(note);
        }
        column.Children.Add(Look.Text(L.T("Trascina per spostare, la X toglie, il tasto destro apre il menu. Ctrl+Z annulla.",
            "Drag to move, the X removes, the right button opens the menu. Ctrl+Z goes back."), "dim", true));
        column.Children.Add(pieces);
        if (_others.Count > 0)
        {
            var skins = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
            foreach ((string Config, int Number, bool Open) o in _others)
            {
                string does = o.Open ? off : L.T("Rimetti", "Put back");
                skins.Children.Add(Entry(o.Config, does, does + " " + o.Config, () => Turn(o), null, null, !o.Open));
            }
            column.Children.Add(Look.Text(L.T("Altre skin di Rainmeter su questo schermo", "Other Rainmeter skins on this screen"), "h2"));
            column.Children.Add(skins);
        }
        return new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 14, 0), Margin = new Thickness(0, 0, -14, 0), Content = column };
    }

    private void Details()
    {
        _places = null;
        if (_board?.Pieces.FirstOrDefault(p => p.Slot == Canvas.Chosen) is not { } p)
        {
            _details.Child = List();
            return;
        }
        _filling = true;
        bool narrow = _body.Tag as string == "tall";
        var rows = new WrapPanel { ItemSpacing = 12, LineSpacing = 10 };
        void Row(string label, Control c, double width)
        {
            TextBlock t = Look.Text(label, "dim");
            t.FontSize = 12;
            StackPanel cell = Look.Column(3, t, c);
            cell.Width = width;
            rows.Children.Add(cell);
        }
        ComboBox Pick(string? now, bool none, bool memory, Func<SensorState, bool> fits, Action<string?> done)
        {
            var box = new ComboBox { MaxDropDownHeight = 280 };
            if (none)
            {
                box.Items.Add(new ComboBoxItem { Content = L.T("Nessuno", "None") });
            }
            if (memory)
            {
                box.Items.Add(new ComboBoxItem { Content = L.T("RAM usata", "RAM in use"), Tag = "ram" });
                box.Items.Add(new ComboBoxItem { Content = L.T("VRAM usata", "VRAM in use"), Tag = "vram" });
            }
            foreach (SensorState x in Sensors.Where(x => x.Value.HasValue && !x.Config.Hidden && fits(x)).OrderBy(x => x.Raw.Kind))
            {
                box.Items.Add(new ComboBoxItem { Content = x.Name + "  (" + Look.Short(x) + ", " + Look.Kind(x.Raw.Kind).ToLowerInvariant() + ")", Tag = x.Raw.Id });
            }
            if (now != null && box.Items.OfType<ComboBoxItem>().All(i => i.Tag as string != now))
            {
                box.Items.Add(new ComboBoxItem { Content = Sensors.FirstOrDefault(x => x.Raw.Id == now)?.Name ?? now, Tag = now });
            }
            box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == now);
            box.SelectionChanged += (_, _) => done((box.SelectedItem as ComboBoxItem)?.Tag as string);
            return box;
        }
        TextBox Number(string? now, string? hint, Action<double?> done)
        {
            var box = new TextBox { Text = now, Watermark = hint, MaxLength = 7 };
            box.TextChanged += (_, _) =>
            {
                string t = (box.Text ?? "").Trim().Replace(',', '.');
                if (!_filling && (t.Length == 0 || double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
                {
                    done(t.Length == 0 ? null : double.Parse(t, NumberStyles.Float, CultureInfo.InvariantCulture));
                }
            };
            return box;
        }

        PieceKind k = p.Kind;
        bool sensor = k is PieceKind.Planet or PieceKind.Gauge or PieceKind.Ring or PieceKind.Fan or PieceKind.Value or PieceKind.Bar or PieceKind.Graph;
        if (k == PieceKind.Ring)
        {
            var drives = new ComboBox();
            drives.Items.Add(new ComboBoxItem { Content = L.T("Nessuno", "None") });
            foreach (string d in Sensors.Where(x => x.Raw.Drive != null).SelectMany(x => x.Raw.Drive!.Split(' ')).Append(p.Drive ?? "").Where(d => d.Length > 0).Distinct().Order(StringComparer.Ordinal))
            {
                drives.Items.Add(new ComboBoxItem { Content = d, Tag = d });
            }
            drives.SelectedItem = drives.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == p.Drive);
            drives.SelectionChanged += (_, _) => Edit(p, null, x =>
            {
                x.Drive = (drives.SelectedItem as ComboBoxItem)?.Tag as string;
                x.Sensor = BoardSensors.For(Sensors).Disks.FirstOrDefault(d => d.Drive == x.Drive).Temperature ?? x.Sensor;
            });
            Row(L.T("Spazio del disco", "Room of the disk"), drives, 130);
        }
        if (Looks(p) is { Length: > 0 } looks)
        {
            var look = new ComboBox();
            foreach (PieceKind other in looks)
            {
                look.Items.Add(new ComboBoxItem { Content = KindName(other), Tag = other });
            }
            look.SelectedIndex = Array.IndexOf(looks, k);
            look.SelectionChanged += (_, _) => Become(p, looks[look.SelectedIndex]);
            Row(L.T("Aspetto", "Look"), look, 130);
        }
        if (sensor)
        {
            bool temperature = k == PieceKind.Planet;
            Row(k == PieceKind.Planet ? L.T("Temperatura della CPU", "CPU temperature") : L.T("Sensore", "Sensor"),
                Pick(p.Sensor, false, k is PieceKind.Gauge or PieceKind.Ring or PieceKind.Value or PieceKind.Bar,
                    x => temperature ? x.Raw is { Kind: SensorKind.Temperature, Class: HardwareClass.Cpu or HardwareClass.Motherboard } : k != PieceKind.Fan || x.Raw.Kind == SensorKind.Fan,
                    v => Edit(p, null, x => (x.Sensor, x.Min, x.Max) = (v, null, null))), 250);
        }
        if (k is PieceKind.Planet or PieceKind.Gauge)
        {
            Row(k == PieceKind.Planet ? L.T("Temperatura della scheda video", "Graphics card temperature") : L.T("Secondo sensore, fuori", "Second sensor, outside"),
                Pick(p.Second, true, false, x => k != PieceKind.Planet || x.Raw is { Kind: SensorKind.Temperature, Class: HardwareClass.Gpu }, v => Edit(p, null, x => x.Second = v)), 250);
        }
        if (k is not (PieceKind.Planet or PieceKind.Panel or PieceKind.Music or PieceKind.Clock) && !(k == PieceKind.Ring && p.Drive != null) && !(k == PieceKind.Graph && p.Flip))
        {
            var name = new TextBox { Text = p.Label, MaxLength = 40, Watermark = Sensors.FirstOrDefault(x => x.Raw.Id == p.Sensor)?.Name ?? "" };
            name.TextChanged += (_, _) => Edit(p, "name", x => x.Label = string.IsNullOrWhiteSpace(name.Text) ? null : name.Text);
            Row(L.T("Scritta", "Text"), name, 160);
        }
        if (k is PieceKind.Gauge or PieceKind.Ring or PieceKind.Bar or PieceKind.Graph && p.Sensor is not (null or "ram" or "vram"))
        {
            SensorState? s = Sensors.FirstOrDefault(x => x.Raw.Id == p.Sensor);
            (double min, double max) = Maker.Range(s?.Raw.Kind ?? SensorKind.Other, s);
            string Show(double? v) => v?.ToString("0.###", CultureInfo.InvariantCulture) ?? "";
            Row(L.T("Scala da", "Scale from"), Number(Show(p.Min), Show(min), v => Edit(p, "min", x => x.Min = v)), 72);
            Row(L.T("a", "to"), Number(Show(p.Max), Show(max), v => Edit(p, "max", x => x.Max = v)), 72);
        }
        var size = new Slider { Minimum = 40, Maximum = 300, Value = p.Scale, TickFrequency = 5, IsSnapToTickEnabled = true, MinHeight = 34 };
        TextBlock percent = Look.Text(p.Scale + "%", "dim");
        size.PropertyChanged += (_, e) =>
        {
            if (e.Property == RangeBase.ValueProperty && !_filling)
            {
                percent.Text = (int)size.Value + "%";
                Edit(p, "size", x => x.Scale = (int)size.Value);
            }
        };
        var sizes = new Grid { ColumnDefinitions = new ColumnDefinitions("*,42"), ColumnSpacing = 8 };
        sizes.Children.Add(size);
        sizes.Children.Add(percent.At(1));
        Row(L.T("Grandezza", "Size"), sizes, 240);
        TextBox px = Number(p.X.ToString(CultureInfo.InvariantCulture), null, v => To(v, null));
        TextBox py = Number(p.Y.ToString(CultureInfo.InvariantCulture), null, v => To(null, v));
        void To(double? x, double? y)
        {
            if ((x == null && y == null) || Canvas.Dragging || ((x == null || (int)x == p.X) && (y == null || (int)y == p.Y)))
            {
                return;
            }
            Remember("place" + p.Slot);
            p.X = x is { } a ? (int)Math.Clamp(a, -200, _board!.Width - 20) : p.X;
            p.Y = y is { } b ? (int)Math.Clamp(b, -200, _board!.Height - 10) : p.Y;
            if (Real)
            {
                Link.Move(_board!, p);
            }
            Canvas.InvalidateVisual();
            Save();
        }
        Row("X", px, 64);
        Row("Y", py, 64);
        _places = (px, py);
        if (k is PieceKind.Ring or PieceKind.Graph or PieceKind.Panel)
        {
            Row(" ", Look.Check(k == PieceKind.Ring ? L.T("Scritte a sinistra", "Texts on the left") : k == PieceKind.Graph ? L.T("Solo la curva", "Only the curve") : L.T("Sfuma da sinistra", "Fades from the left"),
                p.Flip, on =>
                {
                    Edit(p, null, x => x.Flip = on);
                    Details();
                }), 160);
        }
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        head.Children.Add(Look.Text(KindName(k), "h2"));
        var buttons = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
        buttons.Children.Add(Look.Button(L.T("Tutti i pezzi", "All the pieces"), () => Canvas.Choose(null), "chip"));
        buttons.Children.Add(Look.Button(L.T("Duplica", "Duplicate"), () => Duplicate(p), "chip"));
        buttons.Children.Add(Look.Button(L.T("Togli", "Remove"), () => Remove(p), "chip"));
        if (narrow)
        {
            // three buttons do not fit beside the name in the narrow column
            head.RowDefinitions = new RowDefinitions("Auto,Auto");
            head.RowSpacing = 8;
            Grid.SetColumnSpan(buttons, 2);
            head.Children.Add(buttons.At(0, 1));
        }
        else
        {
            head.Children.Add(buttons.At(1));
        }
        _filling = false;
        _details.Child = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 14, 0), Margin = new Thickness(0, 0, -14, 0), Content = Look.Column(10, head, rows) };
        _sizes[p.Slot] = $"{p.Scale}|{p.Width}|{p.Height}";
    }

    // --- monitors, files, Rainmeter

    private void Wallpaper()
    {
        Canvas.Background(OperatingSystem.IsWindows() && !Preview ? WindowsTools.Wallpaper(_board!.Screen?.Left ?? _board.Left, _board.Screen?.Top ?? _board.Top) : null);
    }

    private static FilePickerFileType Kind => new("Sensor Plus") { Patterns = ["*.splus"] };

    private async Task Export()
    {
        if (_board == null || await _window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = L.T("Plancia", "Dashboard") + ".splus",
            DefaultExtension = "splus",
            FileTypeChoices = [Kind],
        }) is not { } file)
        {
            return;
        }
        try
        {
            await using Stream s = await file.OpenWriteAsync();
            s.SetLength(0);
            await using var w = new StreamWriter(s);
            await w.WriteAsync(_board.Write());
            Tell(L.T("Plancia esportata in ", "Dashboard exported to ") + file.Name + ".", true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Tell(e.Message, false);
        }
    }

    private async Task Import()
    {
        IReadOnlyList<IStorageFile> files = await _window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { FileTypeFilter = [Kind] });
        if (files.Count == 0 || _board == null)
        {
            return;
        }
        try
        {
            await using Stream s = await files[0].OpenReadAsync();
            using var r = new StreamReader(s);
            Bring(await r.ReadToEndAsync());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Tell(e is System.Text.Json.JsonException ? L.T("Questo file non è una plancia di Sensor Plus.", "This file is not a dashboard of Sensor Plus.") : e.Message, false);
        }
    }

    /// <summary>A dashboard of another PC: its sensors are changed with the same ones of this PC, where they are missing.</summary>
    internal void Bring(string text)
    {
        Board then = Core.Board.Read(text);
        Remember(null);
        var maker = new Maker(then, Sensors, L.English);
        BoardFit.To(then, _board!.Width, _board.Height, _board.Taskbar, p =>
        {
            Scene s = maker.Make(p);
            return (s.PixelWidth, s.PixelHeight);
        });
        (then.Left, then.Top, then.Screen, then.Dark, then.OnTop, then.Locked) = (_board.Left, _board.Top, _board.Screen, _board.Dark, _board.OnTop, _board.Locked);
        BoardSensors usual = BoardSensors.For(Sensors);
        int missing = 0;
        string? Mine(string? id)
        {
            if (id is null or "ram" or "vram" || Sensors.Any(s => s.Raw.Id == id))
            {
                return id;
            }
            string? same = id switch
            {
                _ when id.StartsWith("/gpu", StringComparison.Ordinal) => id.Contains("/temperature/") ? usual.GpuTemperature : id.Contains("/load/") ? usual.GpuLoad : id.Contains("/power/") ? usual.GpuPower : null,
                _ when id.Contains("cpu", StringComparison.Ordinal) || id.StartsWith("/lpc", StringComparison.Ordinal) => id.Contains("/temperature/") ? usual.CpuTemperature
                    : id.Contains("/load/") ? usual.CpuLoad : id.Contains("/power/") ? usual.CpuPower : id.Contains("/fan/") ? usual.Fan : null,
                _ => null,
            };
            missing += same == null ? 1 : 0;
            return same ?? id;
        }
        foreach (Piece p in then.Pieces)
        {
            if (p.Drive != null)
            {
                p.Sensor = usual.Disks.FirstOrDefault(d => d.Drive == p.Drive).Temperature;
                continue;
            }
            (p.Sensor, p.Second) = (Mine(p.Sensor), Mine(p.Second));
        }
        then.Clean();
        Canvas.Choose(null);
        Replace(then);
        Tell(missing == 0 ? L.T("Plancia importata.", "Dashboard imported.")
            : L.T($"Plancia importata: {missing} pezzi aspettano un sensore di questo PC.", $"Dashboard imported: {missing} pieces are waiting for a sensor of this PC."), missing == 0);
    }

    private (int, int) Size(Piece p) => (Canvas.SceneOf(p).PixelWidth, Canvas.SceneOf(p).PixelHeight);

    private void ShowPanel()
    {
        if (_board == null || Preview)
        {
            return;
        }
        string text = "";
        try
        {
            if (OperatingSystem.IsWindows() && RainmeterLink.Open && WindowsTools.RainmeterFound())
            {
                (string? saved, IReadOnlyList<string> under) = Core.Dashboard.MakeRoom(WindowsTools.RainmeterData, WindowsTools.SkinsFolder(), _board, Size, DateTime.Now, L.English, Monitors);
                foreach (string config in under)
                {
                    RainmeterLink.Send($"!DeactivateConfig \"{config}\"");
                }
                _onDesk.Clear();
                _quiet = DateTime.UtcNow.AddSeconds(12);
                _onRainmeter = false;
                if (saved != null)
                {
                    _window.Engine.Change(s => s.DashboardBefore = saved);
                    text = L.T($" Ho chiuso le skin di Rainmeter che stavano sotto; la disposizione di prima è salvata come \"{saved}\".",
                        $" The Rainmeter skins under it were closed; the layout of before is saved as \"{saved}\".");
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            text = " Rainmeter: " + e.Message;
        }
        Board copy = _board.Copy();
        _window.Engine.Change(s => (s.Board, s.Panel) = (copy, true));
        _window.Panel?.Show(_board);
        Rainmeter();
        Tell((_window.Panel?.Visible == true ? L.T("La plancia è sullo schermo: ogni modifica si vede subito. Resta finché Sensor Plus è aperto, anche vicino all'orologio.",
                "The dashboard is on the screen: every change is seen at once. It stays as long as Sensor Plus is open, near the clock too.")
            : L.T("Lo schermo scelto non è collegato: la plancia compare da sola quando lo colleghi.", "The screen chosen is not connected: the dashboard appears by itself when you connect it.")) + text, true);
    }

    private void HidePanel()
    {
        _window.Panel?.Hide();
        _onPanel = false;
        _window.Engine.Change(s => s.Panel = false);
        _outcome.IsVisible = false;
        Rainmeter();
    }

    private async void Install()
    {
        if (_window.Last is not { } last || _board == null || _busy || !OperatingSystem.IsWindows() || Preview)
        {
            return;
        }
        if (!WindowsTools.RainmeterInstalled && !RainmeterLink.Open)
        {
            Tell(L.T("Rainmeter non è installato: si installa dalla pagina Rainmeter. Per vedere la plancia non serve, basta \"Mostra sullo schermo\".",
                "Rainmeter is not installed: install it from the Rainmeter page. The dashboard does not need it, \"Show on the screen\" is enough."), false);
            return;
        }
        _busy = true;
        try
        {
            if (!RainmeterLink.Open)
            {
                Tell(L.T("Apro Rainmeter...", "Opening Rainmeter..."), true);
                await WindowsTools.StartRainmeter();
            }
            Dictionary<string, byte[]> files = Skin.Files(_board, last.Sensors, L.English);
            (string? saved, IReadOnlyList<string> closed, bool loaded) = WindowsTools.InstallDashboard(files, _board,
                Size, L.English, Monitors);
            _window.Panel?.Hide();
            Board copy = _board.Copy();
            _window.Engine.Change(s =>
            {
                s.Board = copy;
                s.Panel = false;
                s.DashboardBefore = saved ?? s.DashboardBefore;
                s.PluginBlock = true;
            });
            _onDesk.Clear();
            _onDesk.UnionWith(_board.Pieces.Select(p => p.Slot));
            for (int i = 0; i < _others.Count; i++)
            {
                // closed because under the dashboard: it can be put back from the list
                _others[i] = closed.Contains(_others[i].Config) ? _others[i] with { Open = false } : _others[i];
            }
            // the next change can come before Rainmeter writes that the pieces are open: until then they are taken as open
            _onRainmeter = loaded;
            _iniTime = default;
            _quiet = loaded ? DateTime.UtcNow.AddSeconds(12) : default;
            string text = loaded ? L.T("La plancia è sul desktop: ogni modifica si vede subito.", "The dashboard is on the desktop: every change is seen at once.")
                : L.T("Plancia pronta, ma Rainmeter è chiuso: aprilo e premi di nuovo il pulsante.", "Dashboard ready, but Rainmeter is closed: open it and press the button again.");
            if (saved != null)
            {
                text += L.T($" La disposizione di prima è salvata come \"{saved}\".", $" The layout of before is saved as \"{saved}\".");
            }
            if (closed.Count > 0)
            {
                text += L.T(" Skin chiuse perché sotto la plancia: ", " Skins closed because under the dashboard: ") + string.Join(", ", closed) + ".";
            }
            Tell(text, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or System.ComponentModel.Win32Exception)
        {
            Tell(e.Message, false);
        }
        finally
        {
            _busy = false;
        }
    }

    private void Back()
    {
        if (_onPanel)
        {
            HidePanel();
        }
        string name = _window.Engine.Ask(s => s.DashboardBefore)!;
        bool done = WindowsTools.LoadLayout(name);
        _iniTime = _quiet = default;
        Tell(done ? L.T($"Caricata la disposizione \"{name}\". La plancia resta qui, pronta da rimettere.", $"Layout \"{name}\" loaded. The dashboard stays here, ready to be put back.")
            : L.T("Rainmeter è chiuso.", "Rainmeter is closed."), done);
    }

    private void Tell(string text, bool good)
    {
        _outcome.Text = text;
        _outcome.Foreground = good ? Look.Good : Look.Bad;
        _outcome.IsVisible = true;
    }
}

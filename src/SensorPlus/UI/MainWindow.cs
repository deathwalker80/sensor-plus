using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SensorPlus.Core;

namespace SensorPlus.UI;

/// <summary>Frame of the program: header, page list on the left, state line at the bottom.</summary>
public sealed class MainWindow : Window
{
    private readonly Settings _settings;
    private readonly Dictionary<string, List<double>> _history = [];
    private readonly ContentControl _page = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly List<Button> _nav = [];
    private readonly IPage?[] _pages = new IPage?[8];
    private bool _built;
    private int _current;
    private (Border dot, TextBlock text)[] _state = [];
    private readonly Border _news = new() { BorderBrush = Look.Accent, BorderThickness = new Thickness(0, 0, 0, 1), Background = Look.Panel, Padding = new Thickness(18, 7), IsVisible = false };

    internal const int HistoryLength = 300;

    public Engine Engine { get; }
    public Updater Updater { get; }
    internal Keeper Keeper { get; }
    public bool AllowClose { get; set; }
    public Tray? Tray { get; set; }

    /// <summary>The dashboard drawn by the program itself; null in the preview tool.</summary>
    internal BoardPanel? Panel { get; set; }
    internal Games? Games { get; set; }
    internal WebLink? Web { get; set; }

    /// <summary>Called when the settings about movement or games change.</summary>
    internal Action Paced { get; set; } = () => { };

    public Snapshot? Last { get; private set; }

    /// <summary>Set by the preview tool: a line says that the values are invented.</summary>
    public bool Demo { get; }

    public event Action? ExitRequested;

    internal MainWindow(Engine engine, Settings settings, Updater updater, Keeper keeper, bool demo = false)
    {
        Keeper = keeper;
        Updater = updater;
        updater.Changed += News;
        Demo = demo;
        Engine = engine;
        _settings = settings;
        Title = "Sensor Plus";
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Sensor-Plus/Assets/SensorPlus.png")));
        Width = 1180;
        Height = 760;
        MinWidth = 900;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Closing += (_, e) =>
        {
            if (AllowClose)
            {
                return;
            }
            e.Cancel = true;
            if (_settings.CloseToTray)
            {
                Hide();
            }
            else
            {
                ExitRequested?.Invoke();
            }
        };
        Opened += (_, _) => FitToScreen();
        PropertyChanged += (_, e) =>
        {
            if ((e.Property == WindowStateProperty || e.Property == IsVisibleProperty) && Last != null)
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() => Display(Last, false));
            }
        };
    }

    /// <summary>Its content is made the first time it is opened: started near the clock, the program does without.</summary>
    public override void Show()
    {
        Ready();
        base.Show();
    }

    private void Ready()
    {
        if (!_built)
        {
            _built = true;
            Build();
        }
    }

    /// <summary>A page is made the first time it is looked at.</summary>
    internal IPage Page(int page)
    {
        Ready();
        return _pages[page] ??= page switch
        {
            0 => new SensorsPage(this, _settings),
            1 => new DisksPage(this),
            2 => new HistoryPage(this),
            3 => new FansPage(this),
            4 => new RainmeterPage(this, _settings),
            5 => new DashboardPage(this),
            6 => new AccuracyPage(this),
            _ => new SettingsPage(this, _settings),
        };
    }

    /// <summary>On a small screen, or a large scale, the window opens maximized instead of going out of it.</summary>
    private void FitToScreen()
    {
        if (Screens.ScreenFromWindow(this) is { } s
            && (Width > s.WorkingArea.Width / s.Scaling || Height + 32 > s.WorkingArea.Height / s.Scaling))
        {
            WindowState = WindowState.Maximized;
        }
    }

    public void BringUp()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        Activate();
    }

    public IReadOnlyList<double> History(string id) => _history.TryGetValue(id, out List<double>? h) ? h : [];

    public void Go(int page)
    {
        _current = page;
        for (int i = 0; i < _nav.Count; i++)
        {
            _nav[i].Classes.Set("on", i == page);
        }
        _page.Content = Page(page).View;
        if (Last != null)
        {
            Page(page).Display(Last);
        }
    }

    /// <summary>Shows a sensor in the Sensors page.</summary>
    public void Choose(string id) => ((SensorsPage)Page(0)).Select(id);

    /// <summary>Puts a sensor on the dashboard, and shows it there.</summary>
    public void AddToDashboard(SensorState s)
    {
        Go(5);
        ((DashboardPage)Page(5)).Add(s);
    }

    public void SetLanguage(bool english)
    {
        L.English = english;
        Engine.Change(s => s.Language = english ? "en" : "it");
        Tray?.Texts();
        _built = true;
        Build();
    }

    private void Build()
    {
        // the old content lets go of the page before the new one takes it
        _page.Content = null;
        if (_page.Parent is Panel old)
        {
            old.Children.Remove(_page);
        }
        _nav.Clear();
        Array.Clear(_pages);
        string[] names =
        [
            L.T("Sensori", "Sensors"),
            L.T("Dischi", "Disks"),
            L.T("Storico", "History"),
            L.T("Ventole", "Fans"),
            "Rainmeter",
            L.T("Plancia", "Dashboard"),
            L.T("Precisione", "Accuracy"),
            L.T("Impostazioni", "Settings"),
        ];

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Height = 58, Background = Look.Panel };
        var logo = new Image
        {
            Source = new Bitmap(AssetLoader.Open(new Uri("avares://Sensor-Plus/Assets/SensorPlus.png"))),
            Width = 34,
            Height = 34,
            Margin = new Thickness(18, 0, 12, 0),
        };
        RenderOptions.SetBitmapInterpolationMode(logo, BitmapInterpolationMode.HighQuality);
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(Look.Text("Sensor Plus", "h1"));
        TextBlock by = Look.Text("by DeathWalkeR   " + AppInfo.Version, "dim");
        by.Margin = new Thickness(0, 4, 0, 0);
        title.Children.Add(by);
        Button it = Look.Button("ITA", () => SetLanguage(false), "chip");
        Button en = Look.Button("ENG", () => SetLanguage(true), "chip");
        it.Classes.Set("on", !L.English);
        en.Classes.Set("on", L.English);
        var languages = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
        languages.Children.Add(it);
        languages.Children.Add(en);
        header.Children.Add(logo);
        header.Children.Add(title.At(1));
        header.Children.Add(languages.At(2));

        var list = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        for (int i = 0; i < names.Length; i++)
        {
            int page = i;
            Button b = Look.Button(names[i], () => Go(page), "nav");
            var icon = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(Look.Icons[i]), StrokeThickness = 1.7, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round, Width = 24, Height = 24 };
            icon.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, new Avalonia.Data.Binding("Foreground") { Source = b });
            var entry = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 11 };
            entry.Children.Add(new Viewbox { Width = 19, Height = 19, Child = icon });
            entry.Children.Add(Look.Text(names[i]));
            b.Content = entry;
            _nav.Add(b);
            list.Children.Add(b);
        }
        var side = new Border { Background = Look.Panel, BorderBrush = Look.Edge, BorderThickness = new Thickness(0, 0, 1, 0), Width = 164, Child = list };

        _state = Enumerable.Range(0, 3).Select(_ => (
            new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(5), Background = Look.Edge },
            Look.Text("", "dim"))).ToArray();
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0) };
        foreach ((Border dot, TextBlock text) in _state)
        {
            text.Margin = new Thickness(0, 0, 18, 0);
            text.FontSize = 12;
            line.Children.Add(dot);
            line.Children.Add(text);
        }
        if (Demo)
        {
            TextBlock demo = Look.Text(L.T("ANTEPRIMA: valori dimostrativi", "PREVIEW: demo values"));
            demo.Foreground = Look.Warn;
            demo.FontSize = 12;
            line.Children.Add(demo);
        }
        var foot = new Border { Background = Look.Panel, BorderBrush = Look.Edge, BorderThickness = new Thickness(0, 1, 0, 0), Height = 34, Child = line };

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        body.Children.Add(side);
        body.Children.Add(_page.At(1));
        (_news.Parent as Panel)?.Children.Remove(_news);
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto") };
        root.Children.Add(new Border { Child = header, BorderBrush = Look.Edge, BorderThickness = new Thickness(0, 0, 0, 1) });
        root.Children.Add(_news.At(0, 1));
        root.Children.Add(body.At(0, 2));
        root.Children.Add(foot.At(0, 3));
        Content = root;
        News();
        Go(_current);
        if (Last != null)
        {
            State(Last);
        }
    }

    /// <summary>Line under the header when there is a newer version: it stays out of the way of who is working.</summary>
    private void News()
    {
        _news.IsVisible = Updater.Found != null;
        if (Updater.Found is not { } update)
        {
            return;
        }
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 14 };
        TextBlock text = Look.Text(Updater.Message.Length > 0 ? Updater.Message
            : L.T($"È uscita Sensor Plus {update.Version}.", $"Sensor Plus {update.Version} is out."), null, true);
        text.Foreground = Updater.Problem ? Look.Warn : Look.Ink;
        g.Children.Add(text);
        g.Children.Add(Look.Buttons(
            Look.Button(L.T("Aggiorna", "Update"), Updater.Install, "primary"),
            Look.Button(L.T("Leggi le novità", "What is new"), () => Updater.OpenPage(update.Page))).At(1));
        _news.Child = g;
    }

    public void Display(Snapshot s) => Display(s, true);

    private void Display(Snapshot s, bool isNew)
    {
        Last = s;
        foreach (SensorState x in isNew ? s.Sensors : [])
        {
            if (x.Value is not { } v)
            {
                continue;
            }
            if (!_history.TryGetValue(x.Raw.Id, out List<double>? h))
            {
                _history[x.Raw.Id] = h = [];
            }
            h.Add(v);
            if (h.Count > HistoryLength)
            {
                h.RemoveAt(0);
            }
        }
        // nobody is looking: the page is brought up to date when the window comes back
        if (!IsVisible || WindowState == WindowState.Minimized)
        {
            return;
        }
        State(s);
        Page(_current).Display(s);
    }

    private void State(Snapshot s)
    {
        int n = s.Sensors.Count(x => x.Value.HasValue);
        Put(0, s.Problem != null ? Look.Bad : n > 0 && !s.Shut ? Look.Good : Look.Warn,
            s.Problem ?? L.T($"{n} sensori letti", $"{n} sensors read")
                + (s.Playing ? L.T($", ogni {s.Pause:0} secondi durante il gioco", $", every {s.Pause:0} seconds while a game runs") : "")
                + (s.Shut ? L.T(", il chip delle ventole non risponde: riprovo", ", the fan chip does not answer: trying again") : ""));
        Put(1, Colour(s.SpeedFan), "SpeedFan: " + Words(s.SpeedFan, true));
        Put(2, Colour(s.Plugin), "Plugin: " + Words(s.Plugin, false));

        void Put(int i, IBrush colour, string text)
        {
            _state[i].dot.Background = colour;
            _state[i].text.Text = text;
        }
    }

    internal static IBrush Colour(BlockState b) => b switch
    {
        BlockState.Publishing => Look.Good,
        BlockState.Off => Look.Edge,
        BlockState.NameInUse => Look.Warn,
        _ => Look.Bad,
    };

    internal static string Words(BlockState b, bool speedFan) => b switch
    {
        BlockState.Publishing => L.T("dati pubblicati", "data published"),
        BlockState.Off => L.T("spento", "off"),
        BlockState.NameInUse => speedFan
            ? L.T("chiudi SpeedFan per pubblicare i dati", "close SpeedFan to publish the data")
            : L.T("nome già usato da un altro programma", "name already used by another program"),
        _ => L.T("errore di Windows", "Windows error"),
    };
}

internal interface IPage
{
    Control View { get; }

    /// <summary>New values: whatever is being typed or scrolled is left alone.</summary>
    void Display(Snapshot s);
}

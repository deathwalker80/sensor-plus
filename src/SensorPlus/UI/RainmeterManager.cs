using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using SensorPlus.Boards;
using SensorPlus.Core;

namespace SensorPlus.UI;

/// <summary>Rainmeter from here: installed, opened, its skins and its layouts. All of it is optional.</summary>
internal sealed class RainmeterManager
{
    private static readonly int[] Levels = [2, 1, 0, -1, -2];

    private readonly TextBlock _state = Look.Text("", null, true);
    private readonly TextBlock _outcome = Look.Text("", null, true);
    private readonly Button _install;
    private readonly Button _open;
    private readonly Button _refresh;
    private readonly Button _close;
    private readonly CheckBox _start;
    private readonly StackPanel _whenThere;
    private readonly ComboBox _layouts = new() { MinWidth = 200, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _name = new() { MaxLength = 60 };
    private readonly TextBox _search = new();
    private readonly StackPanel _list = new() { Spacing = 1 };
    private readonly Border _details = new();
    private readonly Border _right;
    private readonly Dictionary<string, List<(CheckBox Box, int Number)>> _rows = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Border> _lines = new(StringComparer.OrdinalIgnoreCase);
    private List<SkinFile> _files = [];
    private Dictionary<string, SkinState> _states = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _iniTime;
    private DateTime _quiet;
    private SkinFile? _chosen;
    private bool _filling;
    private bool _busy;
    private bool _read;

    /// <summary>For the preview tool: a folder with skins and settings in place of the ones of Windows.</summary>
    internal static string? Pretend { get; set; }

    public Control View { get; }

    /// <summary>To the page where the dashboard is changed piece by piece.</summary>
    public event Action? Edit;

    /// <summary>Rainmeter was just installed, or found.</summary>
    public event Action? Changed;

    public RainmeterManager()
    {
        _outcome.IsVisible = false;
        _install = Look.Button(L.T("Installa Rainmeter", "Install Rainmeter"), Install, "primary");
        _open = Look.Button(L.T("Apri Rainmeter", "Open Rainmeter"), Open, "primary");
        _refresh = Look.Button(L.T("Ricarica tutto", "Refresh all"), () =>
        {
            Send("!RefreshApp");
            _read = false;
        });
        _close = Look.Button(L.T("Chiudi Rainmeter", "Close Rainmeter"), () => Send("!Quit"));
        _start = Look.Check(L.T("Avvia Rainmeter con Windows", "Start Rainmeter with Windows"), OperatingSystem.IsWindows() && Pretend == null && WindowsTools.RainmeterStartsWithWindows(), on =>
        {
            if (!_filling)
            {
                Try(() => WindowsTools.SetRainmeterStart(on));
            }
        });
        _name.Watermark = L.T("Nome della disposizione", "Name of the layout");
        _search.Watermark = L.T("Cerca una skin", "Search a skin");
        _search.TextChanged += (_, _) => Filter();
        var save = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        save.Children.Add(_name);
        save.Children.Add(Look.Button(L.T("Salva com'è adesso", "Save as it is now"), SaveLayout).At(1));
        var load = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        load.Children.Add(_layouts);
        load.Children.Add(Look.Button(L.T("Carica", "Load"), LoadLayout).At(1));
        _whenThere = Look.Column(12, _start,
            Look.Column(8, Look.Text(L.T("La plancia di Sensor Plus", "The dashboard of Sensor Plus"), "h2"),
                Look.Text(L.T("Aggiungi, togli e sposta ogni suo pezzo nella pagina Plancia.", "Add, remove and move each of its pieces in the Dashboard page."), "dim", true),
                Look.Buttons(Look.Button(L.T("Modifica la plancia", "Change the dashboard"), () => Edit?.Invoke(), "primary"))),
            Look.Column(8, Look.Text(L.T("Disposizioni", "Layouts"), "h2"),
                Look.Text(L.T("Quali skin sono aperte e dove. Se ne possono tenere più d'una.", "Which skins are open and where. You can keep more than one."), "dim", true), load, save));
        StackPanel left = Look.Column(12,
            Look.Text(L.T("Rainmeter su questo PC", "Rainmeter on this PC"), "h2"), _state,
            Look.Buttons(_install, _open, _refresh, _close), _outcome, _whenThere);

        var g = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), RowSpacing = 10 };
        g.Children.Add(Look.Text("Skin", "h2"));
        g.Children.Add(_search.At(0, 1));
        g.Children.Add(new ScrollViewer { Content = _list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 14, 0), Margin = new Thickness(0, 0, -14, 0) }.At(0, 2));
        g.Children.Add(_details.At(0, 3));
        _right = Look.Card(g);
        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("2*,3*"), ColumnSpacing = 12 };
        root.Children.Add(Look.Card(new ScrollViewer { Content = left, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }));
        root.Children.Add(_right.At(1));
        View = root;
        Display();
    }

    private static string Data => Pretend ?? WindowsTools.RainmeterData;

    private static string Skins => Pretend != null ? Path.Combine(Pretend, "Skins") : WindowsTools.SkinsFolder();

    private static bool Installed => Pretend != null || (OperatingSystem.IsWindows() && WindowsTools.RainmeterInstalled);

    private static bool Running => Pretend != null || RainmeterLink.Open;

    public void Display()
    {
        bool there = Installed;
        bool running = there && Running;
        _install.IsVisible = !there && !_busy;
        _open.IsVisible = there && !running && !_busy;
        _refresh.IsVisible = _close.IsVisible = running;
        _whenThere.IsVisible = _right.IsVisible = there;
        if (!_busy)
        {
            _state.Text = !there ? L.T("Non è installato, e non serve: la plancia di Sensor Plus funziona da sola. Installalo se vuoi usare anche le skin fatte da altri. È un programma gratuito e a sorgente aperto, di altri autori: lo scarico dal suo progetto su GitHub e controllo che il file sia quello.",
                    "It is not installed, and it is not needed: the dashboard of Sensor Plus works by itself. Install it to use skins made by others too. It is a free, open source program by other authors: it is downloaded from its project on GitHub, and the file is checked.")
                : (Pretend != null ? "5.0" : WindowsTools.RainmeterVersion()) is { } v ? L.T($"Versione {v}, ", $"Version {v}, ") + (running ? L.T("aperto.", "open.") : L.T("chiuso.", "closed.")) : "";
            _state.Foreground = there ? Look.Ink : Look.Dim;
        }
        if (there)
        {
            Read();
        }
    }

    private void Read()
    {
        try
        {
            if (!_read)
            {
                _read = true;
                _files = RainmeterSkins.List(Skins);
                _iniTime = default;
                Build();
            }
            string ini = Path.Combine(Data, "Rainmeter.ini");
            if (!File.Exists(ini))
            {
                return;
            }
            DateTime time = File.GetLastWriteTimeUtc(ini);
            // Rainmeter 5 writes some seconds later: until then what was done here is what counts
            if (time == _iniTime || DateTime.UtcNow < _quiet)
            {
                return;
            }
            _iniTime = time;
            _states = RainmeterSkins.States(File.ReadAllText(ini));
            Marks();
            Layouts();
            if (!_details.IsKeyboardFocusWithin && !_details.IsPointerOver)
            {
                Details();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Rainmeter is writing it: next time
        }
    }

    private void Layouts()
    {
        List<string> names = RainmeterSkins.Layouts(Data);
        if (!names.SequenceEqual(_layouts.Items.OfType<string>()) && !_layouts.IsDropDownOpen)
        {
            string? now = _layouts.SelectedItem as string;
            _layouts.Items.Clear();
            names.ForEach(n => _layouts.Items.Add(n));
            _layouts.SelectedItem = now ?? names.FirstOrDefault();
        }
    }

    // --- skins

    private void Build()
    {
        _list.Children.Clear();
        _rows.Clear();
        _lines.Clear();
        foreach (SkinFile f in _files)
        {
            var box = new CheckBox { MinHeight = 28, Padding = new Thickness(0) };
            Avalonia.Automation.AutomationProperties.SetName(box, f.Config + "\\" + f.File);
            box.IsCheckedChanged += (_, _) =>
            {
                if (!_filling)
                {
                    Turn(f, box.IsChecked == true);
                }
            };
            if (!_rows.TryGetValue(f.Config, out List<(CheckBox, int)>? same))
            {
                _rows[f.Config] = same = [];
            }
            same.Add((box, f.Number));
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("30,3*,2*"), ColumnSpacing = 6 };
            g.Children.Add(box);
            g.Children.Add(Look.Text(f.Config).At(1));
            g.Children.Add(Look.Text(f.File, "dim").At(2));
            var line = new Border { Child = g, Padding = new Thickness(8, 1), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand) };
            ToolTip.SetTip(line, f.Config + "\\" + f.File);
            line.PointerPressed += (_, _) => Choose(f);
            _lines[Key(f)] = line;
            _list.Children.Add(line);
        }
        if (_files.Count == 0)
        {
            _list.Children.Add(Look.Text(L.T("Nessuna skin nella cartella di Rainmeter.", "No skin in Rainmeter's folder."), "dim"));
        }
        Filter();
    }

    private static string Key(SkinFile f) => f.Config + "|" + f.File;

    private void Filter()
    {
        string text = (_search.Text ?? "").Trim();
        foreach (SkinFile f in _files)
        {
            _lines[Key(f)].IsVisible = text.Length == 0 || (f.Config + "\\" + f.File).Contains(text, StringComparison.CurrentCultureIgnoreCase);
        }
    }

    private void Marks()
    {
        _filling = true;
        foreach ((string config, List<(CheckBox Box, int Number)> boxes) in _rows)
        {
            int active = _states.GetValueOrDefault(config)?.Active ?? 0;
            foreach ((CheckBox box, int number) in boxes)
            {
                box.IsChecked = number == active;
            }
        }
        _filling = false;
    }

    private SkinState State(string config) => _states.GetValueOrDefault(config) ?? new SkinState(0, 0, 255, true, false);

    private void Turn(SkinFile f, bool on)
    {
        if (!Running)
        {
            Tell(L.T("Rainmeter è chiuso: aprilo per cambiare le skin.", "Rainmeter is closed: open it to change the skins."), false);
            Marks();
            return;
        }
        Send(on ? $"!ActivateConfig \"{f.Config}\" \"{f.File}\"" : $"!DeactivateConfig \"{f.Config}\"");
        _states[f.Config] = State(f.Config) with { Active = on ? f.Number : 0 };
        Marks();
        Choose(f);
    }

    /// <summary>For the preview tool.</summary>
    internal void Choose(string config) => Choose(_files.First(f => f.Config == config));

    private void Choose(SkinFile f)
    {
        _chosen = f;
        foreach ((string key, Border line) in _lines)
        {
            line.Background = key == Key(f) ? new SolidColorBrush(Color.Parse("#2D7FF9"), .22) : Brushes.Transparent;
        }
        Details();
    }

    private void Details()
    {
        _details.IsVisible = _chosen != null;
        if (_chosen is not { } f)
        {
            return;
        }
        SkinState s = State(f.Config);
        bool on = s.Active == f.Number;
        void Change(string command, SkinState now)
        {
            Send($"!{command} \"{f.Config}\"");
            _states[f.Config] = now;
        }
        var level = new ComboBox { MinWidth = 190 };
        foreach (string name in new[] { L.T("Sempre davanti", "Always in front"), L.T("Davanti", "In front"), L.T("Normale", "Normal"), L.T("Dietro le finestre", "Behind the windows"), L.T("Sul desktop", "On the desktop") })
        {
            level.Items.Add(new ComboBoxItem { Content = name });
        }
        level.SelectedIndex = Math.Max(0, Array.IndexOf(Levels, s.Level));
        level.SelectionChanged += (_, _) => Change("ZPos " + Levels[level.SelectedIndex], State(f.Config) with { Level = Levels[level.SelectedIndex] });
        var alpha = new Slider { Minimum = 10, Maximum = 100, Value = Math.Round(s.Alpha / 2.55), Width = 150, MinHeight = 34 };
        alpha.PropertyChanged += (_, e) =>
        {
            if (e.Property == RangeBase.ValueProperty)
            {
                int v = (int)Math.Round(alpha.Value * 2.55);
                Change("SetTransparency " + v.ToString(CultureInfo.InvariantCulture), State(f.Config) with { Alpha = v });
            }
        };
        StackPanel Cell(string label, Control c)
        {
            TextBlock t = Look.Text(label, "dim");
            t.FontSize = 12;
            return Look.Column(3, t, c);
        }
        var options = new WrapPanel { ItemSpacing = 16, LineSpacing = 8, IsEnabled = on };
        options.Children.Add(Cell(L.T("Livello", "Level"), level));
        options.Children.Add(Cell(L.T("Opacità", "Opacity"), alpha));
        options.Children.Add(Look.Check(L.T("Si trascina", "Can be dragged"), s.Draggable, v => Change("Draggable " + (v ? 1 : 0), State(f.Config) with { Draggable = v })));
        options.Children.Add(Look.Check(L.T("I clic passano attraverso", "Clicks go through"), s.ClickThrough, v => Change("ClickThrough " + (v ? 1 : 0), State(f.Config) with { ClickThrough = v })));
        TextBlock title = Look.Text(f.Config + "\\" + f.File, "h2");
        _details.Child = new Border
        {
            BorderBrush = Look.Edge,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 12, 0, 0),
            Child = Look.Column(10, title, options, Look.Buttons(
                Look.Button(L.T("Ricarica", "Refresh"), () => Send($"!Refresh \"{f.Config}\""), "chip"),
                Look.Button(L.T("Modifica il file", "Edit the file"), () => Send($"!EditSkin \"{f.Config}\" \"{f.File}\""), "chip"),
                Look.Button(L.T("Apri la cartella", "Open the folder"), () => Try(() => WindowsTools.OpenFolder(Path.Combine(Skins, f.Config))), "chip"))),
        };
    }

    // --- the program and its layouts

    private void Send(string command)
    {
        _quiet = DateTime.UtcNow.AddSeconds(12);
        if (Pretend == null && !RainmeterLink.Send(command))
        {
            Tell(L.T("Rainmeter è chiuso.", "Rainmeter is closed."), false);
        }
    }

    private async void Install()
    {
        if (_busy)
        {
            return;
        }
        _busy = true;
        Display();
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Sensor-Plus/" + AppInfo.Version);
            await WindowsTools.InstallRainmeter(http, p => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                _state.Text = p < 0 ? L.T("Installo Rainmeter...", "Installing Rainmeter...") : L.T($"Scarico Rainmeter: {p}%", $"Downloading Rainmeter: {p}%")));
            _state.Text = L.T("Apro Rainmeter...", "Opening Rainmeter...");
            bool open = await WindowsTools.StartRainmeter();
            if (open)
            {
                WindowsTools.InstallPlugin();
            }
            Tell(open ? L.T("Rainmeter è installato e legge già i sensori di Sensor Plus.", "Rainmeter is installed and already reads the sensors of Sensor Plus.")
                : L.T("Rainmeter è installato: aprilo dal menu Start.", "Rainmeter is installed: open it from the Start menu."), true);
            _filling = true;
            _start.IsChecked = WindowsTools.RainmeterStartsWithWindows();
            _filling = false;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException or IOException or UnauthorizedAccessException
            or InvalidOperationException or InvalidDataException or System.ComponentModel.Win32Exception)
        {
            Tell(L.T("Installazione non riuscita: ", "Installation failed: ") + e.Message, false);
        }
        _busy = false;
        _read = false;
        Display();
        Changed?.Invoke();
    }

    private async void Open()
    {
        if (_busy)
        {
            return;
        }
        _busy = true;
        Display();
        try
        {
            if (!await WindowsTools.StartRainmeter())
            {
                Tell(L.T("Rainmeter non si è aperto.", "Rainmeter did not open."), false);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Tell(e.Message, false);
        }
        _busy = false;
        Display();
    }

    private void LoadLayout()
    {
        if (_layouts.SelectedItem is string name)
        {
            Send($"!LoadLayout \"{name}\"");
            // it is read again as soon as it has been loaded
            _quiet = DateTime.UtcNow.AddSeconds(1);
            _iniTime = default;
        }
    }

    private async void SaveLayout()
    {
        if (RainmeterSkins.LayoutName(_name.Text) is not { } name || _busy)
        {
            return;
        }
        string folder = Path.Combine(Data, "Layouts", name);
        if (Directory.Exists(folder))
        {
            Tell(L.T("C'è già una disposizione con questo nome.", "There is already a layout with this name."), false);
            return;
        }
        // changes made a moment ago are not in Rainmeter's file yet
        TimeSpan rest = _quiet - DateTime.UtcNow;
        if (rest > TimeSpan.Zero && Pretend == null)
        {
            Tell(L.T("Aspetto che Rainmeter scriva le ultime modifiche...", "Waiting for Rainmeter to write the last changes..."), true);
            await Task.Delay(rest);
        }
        Try(() =>
        {
            Directory.CreateDirectory(folder);
            File.Copy(Path.Combine(Data, "Rainmeter.ini"), Path.Combine(folder, "Rainmeter.ini"));
            _name.Text = "";
            Layouts();
            Tell(L.T($"Disposizione \"{name}\" salvata.", $"Layout \"{name}\" saved."), true);
        });
    }

    private void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException)
        {
            Tell(e.Message, false);
        }
    }

    private void Tell(string text, bool good)
    {
        _outcome.Text = text;
        _outcome.Foreground = good ? Look.Good : Look.Bad;
        _outcome.IsVisible = true;
    }
}

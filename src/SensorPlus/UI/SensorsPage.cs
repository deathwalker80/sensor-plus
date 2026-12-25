using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using SensorPlus.Core;

namespace SensorPlus.UI;

/// <summary>One line of the list: a hardware title or a sensor. The object stays, only its texts change.</summary>
public sealed class Row : INotifyPropertyChanged
{
    public string Id { get; init; } = "";
    public bool Title { get; init; }
    /// <summary>A title of parts that cannot be read without the driver.</summary>
    public bool NoDriver { get; init; }
    public string Name { get; init; } = "";
    public string Place { get; init; } = "";
    public double Opacity { get; init; } = 1;
    public string Value { get; private set; } = "";
    public string Min { get; private set; } = "";
    public string Max { get; private set; } = "";
    public IBrush Dot { get; private set; } = Look.Edge;

    private SensorState? _last;
    private AlarmState _alarm;

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Update(SensorState s)
    {
        if (ReferenceEquals(s, _last) && s.Alarm == _alarm)
        {
            return;
        }
        (_last, _alarm) = (s, s.Alarm);
        Value = Look.Number(s.Value, s.Raw.Kind, s.Raw.Unit);
        Min = Look.Number(s.Min, s.Raw.Kind, s.Raw.Unit);
        Max = Look.Number(s.Max, s.Raw.Kind, s.Raw.Unit);
        Dot = Look.For(s.Alarm);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}

internal sealed class SensorsPage : IPage
{
    private const string Columns = "26,*,96,88,88,44";

    /// <summary>Under this width the tiles leave their dial out: the number needs the room.</summary>
    private const double Roomy = 970;

    private readonly MainWindow _window;
    private readonly Settings _settings;
    private readonly ListBox _list = new();
    private readonly UniformGrid _tiles = new() { Rows = 1, ColumnSpacing = 10 };
    private readonly Border _details = new() { Classes = { "card" }, Width = 318 };
    private readonly Dictionary<SensorKind, Button> _chips = [];
    private readonly Button _all;
    private readonly TextBlock _wait;
    private readonly Border _driver;
    private readonly Dictionary<string, (TextBlock value, TextBlock name, History line, Dial dial)> _tile = [];
    private Dictionary<string, Row> _rows = [];
    private int _signature;
    private string _tileSignature = "";
    private SensorKind? _filter = SensorKind.Temperature;
    private bool _showHidden;
    private string? _selected;
    private bool _filling;
    private bool _low;
    private string _detailsOf = "";
    private TextBlock? _heading;

    // what the details panel refreshes at every reading
    private TextBlock? _bigValue;
    private TextBlock? _range;
    private History? _chart;

    public Control View { get; }

    public SensorsPage(MainWindow window, Settings settings)
    {
        _window = window;
        _settings = settings;
        var chips = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        _all = Look.Button(L.T("Tutti", "All"), () => Filter(null), "chip");
        foreach (SensorKind k in Enum.GetValues<SensorKind>())
        {
            SensorKind kind = k;
            Button b = Look.Button(Look.Kind(k), () => Filter(kind), "chip");
            _chips[k] = b;
            chips.Children.Add(b);
        }
        chips.Children.Add(_all);

        CheckBox hidden = Look.Check(L.T("Nascosti", "Hidden"), false, on =>
        {
            _showHidden = on;
            Refresh();
        });
        Button reset = Look.Button(L.T("Azzera min/max", "Reset min/max"), _window.Engine.ResetRanges, "chip");
        var options = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, VerticalAlignment = VerticalAlignment.Top };
        options.Children.Add(hidden);
        options.Children.Add(reset);
        var tools = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 14 };
        tools.Children.Add(chips);
        tools.Children.Add(options.At(1));

        var head = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns), Margin = new Thickness(12, 0, 12, 6) };
        string[] titles = ["", L.T("Sensore", "Sensor"), L.T("Valore", "Value"), "Min", "Max", "N."];
        for (int i = 1; i < titles.Length; i++)
        {
            TextBlock t = Look.Text(titles[i], "dim");
            t.FontSize = 12;
            t.HorizontalAlignment = i == 1 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            head.Children.Add(t.At(i));
        }
        ToolTip.SetTip(head.Children[^1], L.T("Numero del sensore per le skin SpeedFan", "Number of the sensor for SpeedFan skins"));

        _list.ItemTemplate = new FuncDataTemplate<Row>((_, _) => Line(), false);
        _list.SelectionChanged += (_, _) =>
        {
            if (!_filling && _list.SelectedItem is Row { Title: false } r)
            {
                _selected = r.Id;
                Details();
            }
        };
        _wait = Look.Text(L.T("Cerco i sensori...", "Looking for sensors..."), "dim", true);
        _wait.HorizontalAlignment = HorizontalAlignment.Center;
        _wait.TextAlignment = TextAlignment.Center;
        _wait.Margin = new Thickness(20);
        var stack = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        stack.Children.Add(head);
        stack.Children.Add(_list.At(0, 1));
        stack.Children.Add(_wait.At(0, 1));
        var card = new Border { Classes = { "card" }, Padding = new Thickness(6, 12, 6, 6), Child = stack };

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        body.Children.Add(card);
        body.Children.Add(_details.At(1));
        var warning = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 14 };
        warning.Children.Add(Look.Text(L.T("Il driver PawnIO non risponde: CPU, scheda madre, ventole e tensioni non si leggono.",
            "The PawnIO driver does not answer: CPU, motherboard, fans and voltages cannot be read."), null, true));
        warning.Children.Add(Look.Button(L.T("Installa PawnIO", "Install PawnIO"), WindowsTools.InstallDriver, "primary").At(1));
        _driver = new Border { Classes = { "card" }, Padding = new Thickness(16, 8, 10, 8), BorderBrush = Look.Warn, Child = warning, IsVisible = false };
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 12, Margin = new Thickness(16) };
        root.Children.Add(Look.Column(12, _driver, _tiles));
        root.Children.Add(tools.At(0, 1));
        root.Children.Add(body.At(0, 2));
        // on a low window the tiles give their chart up to leave room to the list
        root.SizeChanged += (_, e) =>
        {
            foreach ((TextBlock value, TextBlock name, History line, Dial dial) t in _tile.Values)
            {
                t.dial.IsVisible = e.NewSize.Width >= Roomy;
            }
            bool low = e.NewSize.Height < 540;
            if (low != _low)
            {
                _low = low;
                foreach ((TextBlock value, TextBlock name, History line, Dial dial) t in _tile.Values)
                {
                    t.line.IsVisible = !low;
                }
            }
        };
        View = root;
        Marks();
        Details();
    }

    /// <summary>The text inside takes the data of its line: the control is reused for other lines while scrolling.</summary>
    private static Control Line()
    {
        var dot = new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(5) };
        dot.Bind(Border.BackgroundProperty, new Binding(nameof(Row.Dot)));
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns), Height = 30, Margin = new Thickness(12, 0) };
        g.Children.Add(dot);
        (string path, int column)[] cells =
            [(nameof(Row.Name), 1), (nameof(Row.Value), 2), (nameof(Row.Min), 3), (nameof(Row.Max), 4), (nameof(Row.Place), 5)];
        foreach ((string path, int column) in cells)
        {
            TextBlock t = Look.Text("", column > 2 ? "dim" : null);
            t.HorizontalAlignment = column == 1 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            t.FontFeatures = [FontFeature.Parse("tnum")];
            if (column == 2)
            {
                t.FontWeight = FontWeight.SemiBold;
            }
            t.Bind(TextBlock.TextProperty, new Binding(path));
            g.Children.Add(t.At(column));
        }
        g.Bind(Visual.OpacityProperty, new Binding(nameof(Row.Opacity)));
        g.Bind(Visual.IsVisibleProperty, new Binding("!" + nameof(Row.Title)));

        TextBlock title = Look.Text("", "h2");
        title.Foreground = Look.Accent;
        title.Margin = new Thickness(12, 10, 12, 5);
        title.HorizontalAlignment = HorizontalAlignment.Left;
        title.Bind(TextBlock.TextProperty, new Binding(nameof(Row.Name)));
        title.Bind(Visual.IsVisibleProperty, new Binding(nameof(Row.Title)));
        var both = new Panel();
        both.Children.Add(g);
        both.Children.Add(title);
        // the reason of the dashes, where the dashes are
        TextBlock why = Look.Text(L.T("manca il driver PawnIO", "the PawnIO driver is missing"));
        why.FontSize = 12;
        why.Foreground = Look.Warn;
        var missing = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 5, 12, 2) };
        missing.Children.Add(why);
        missing.Children.Add(Look.Button(L.T("Installa", "Install"), WindowsTools.InstallDriver, "chip"));
        missing.Bind(Visual.IsVisibleProperty, new Binding(nameof(Row.NoDriver)));
        both.Children.Add(missing);
        return both;
    }

    private void Filter(SensorKind? kind)
    {
        _filter = kind;
        Marks();
        Refresh();
    }

    private void Marks()
    {
        _all.Classes.Set("on", _filter == null);
        foreach ((SensorKind k, Button b) in _chips)
        {
            b.Classes.Set("on", _filter == k);
        }
    }

    private void Refresh()
    {
        if (_window.Last != null)
        {
            Display(_window.Last);
        }
    }

    public void Display(Snapshot s)
    {
        _driver.IsVisible = !s.DriverReady;
        Tiles(s);
        List<SensorState> shown = s.Sensors
            .Where(x => (_filter == null || x.Raw.Kind == _filter) && (_showHidden || !x.Config.Hidden))
            .ToList();
        _wait.IsVisible = shown.Count == 0;
        if (s.Sensors.Count > 0)
        {
            _wait.Text = L.T("Nessun sensore di questo tipo.", "No sensor of this kind.");
        }
        var mark = new HashCode();
        mark.Add(s.DriverReady);
        foreach (SensorState x in shown)
        {
            mark.Add((x.Raw.Id, x.Name, x.Config.Hidden, x.Config.Slot, x.Config.Order));
        }
        int signature = mark.ToHashCode();
        if (signature != _signature)
        {
            _signature = signature;
            Fill(shown, s.DriverReady);
        }
        foreach (SensorState x in shown)
        {
            _rows[x.Raw.Id].Update(x);
        }
        if (_selected != null && s.Sensors.FirstOrDefault(x => x.Raw.Id == _selected) is { } chosen)
        {
            // changed from elsewhere (import, another sensor's number): rebuilt, but never under who is typing
            if (_bigValue == null || (Mark(chosen) != _detailsOf && !_details.IsKeyboardFocusWithin))
            {
                Details();
            }
            Live(chosen);
        }
    }

    private void Fill(List<SensorState> shown, bool driver)
    {
        var items = new List<Row>();
        _rows = [];
        // hardware in the order it was found, so that two equal names still make one title each time they follow
        foreach (IGrouping<string, SensorState> g in shown.GroupBy(x => x.Raw.Hardware))
        {
            items.Add(new Row { Title = true, Name = g.Key, NoDriver = !driver && g.First().Raw.Class is HardwareClass.Cpu or HardwareClass.Motherboard && g.Any(x => x.Value == null) });
            foreach (SensorState x in g.OrderBy(x => x.Raw.Kind).ThenBy(x => x.Config.Order))
            {
                var row = new Row
                {
                    Id = x.Raw.Id,
                    Name = x.Name,
                    Place = x.Config.Slot?.ToString(CultureInfo.InvariantCulture) ?? "",
                    Opacity = x.Config.Hidden ? 0.5 : 1,
                };
                items.Add(row);
                _rows[x.Raw.Id] = row;
            }
        }
        Vector? at = (_list.Scroll as ScrollViewer)?.Offset;
        _filling = true;
        _list.ItemsSource = items;
        _list.SelectedItem = items.FirstOrDefault(r => !r.Title && r.Id == _selected);
        _filling = false;
        if (at is { } offset && _list.Scroll is ScrollViewer v)
        {
            v.Offset = offset;
        }
    }

    private void Tiles(Snapshot s)
    {
        List<SensorState> pins = s.Sensors.Where(x => x.Config.Pinned).OrderBy(x => x.Raw.Class == HardwareClass.Cpu ? 0 : x.Raw.Class == HardwareClass.Gpu ? 1 : x.Raw.Kind == SensorKind.Fan ? 2 : 3)
            .ThenBy(x => x.Config.Order).Take(6).ToList();
        string signature = string.Join('\n', pins.Select(x => x.Raw.Id + x.Name));
        if (signature != _tileSignature)
        {
            _tileSignature = signature;
            _tiles.Children.Clear();
            _tile.Clear();
            foreach (SensorState x in pins)
            {
                TextBlock name = Look.Text(x.Name);
                name.FontSize = 12;
                TextBlock hardware = Look.Text(Look.Short(x), "dim");
                hardware.FontSize = 11;
                TextBlock value = Look.Text("");
                value.FontSize = 18;
                value.FontWeight = FontWeight.SemiBold;
                value.FontFeatures = [FontFeature.Parse("tnum")];
                var dial = new Dial { Width = 30, Height = 30, VerticalAlignment = VerticalAlignment.Center, IsVisible = View == null || View.Bounds.Width is 0 or >= Roomy };
                var line = new History { Height = 30, IsVisible = !_low };
                var middle = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(12, 0, 8, 2) };
                middle.Children.Add(value);
                middle.Children.Add(dial.At(1));
                StackPanel titles = Look.Column(1, name, hardware);
                titles.Margin = new Thickness(12, 10, 10, 0);
                StackPanel content = Look.Column(3, titles, middle, line);
                content.Margin = new Thickness(0, 0, 0, _low ? 8 : 0);
                var card = new Border { Classes = { "card" }, Padding = new Thickness(0), ClipToBounds = true, Child = content, Cursor = new Cursor(StandardCursorType.Hand) };
                string id = x.Raw.Id;
                ToolTip.SetTip(card, x.Name + "\n" + x.Raw.Hardware);
                card.PointerPressed += (_, _) => Select(id);
                _tiles.Children.Add(card);
                _tile[id] = (value, name, line, dial);
            }
        }
        foreach (SensorState x in pins)
        {
            (TextBlock value, _, History line, Dial dial) = _tile[x.Raw.Id];
            value.Text = Look.Number(x.Value, x.Raw.Kind, x.Raw.Unit);
            (double min, double max) = Boards.Maker.Range(x.Raw.Kind, x);
            dial.Set(((x.Value ?? min) - min) / (max - min), x.Alarm is AlarmState.None or AlarmState.Ok ? Look.Accent : Look.For(x.Alarm));
            line.Set(_window.History(x.Raw.Id), x.Alarm is AlarmState.None or AlarmState.Ok ? Look.Accent : Look.For(x.Alarm));
        }
    }

    public void Select(string id)
    {
        _selected = id;
        SensorState? s = Find(id);
        if (s != null && _filter != null && _filter != s.Raw.Kind)
        {
            _filter = s.Raw.Kind;
            Marks();
        }
        Refresh();
        _filling = true;
        _list.SelectedItem = _rows.GetValueOrDefault(id);
        _filling = false;
        if (_list.SelectedItem != null)
        {
            _list.ScrollIntoView(_list.SelectedItem);
        }
        Details();
    }

    private SensorState? Find(string? id) => _window.Last?.Sensors.FirstOrDefault(x => x.Raw.Id == id);

    private string Mark(SensorState s) =>
        string.Join('|', s.Raw.Id, s.Config.Alias, s.Config.Wanted, s.Config.Warning, s.Config.Low, s.Config.Offset, s.Config.Slot,
            s.Config.Pinned, s.Config.Hidden, _settings.TraySensor == s.Raw.Id);

    private void Live(SensorState s)
    {
        _heading!.Text = s.Name;
        _bigValue!.Text = Look.Number(s.Value, s.Raw.Kind, s.Raw.Unit);
        _bigValue.Foreground = s.Alarm is AlarmState.Alarm or AlarmState.AboveWanted ? Look.For(s.Alarm) : Look.Ink;
        _range!.Text = "Min " + Look.Number(s.Min, s.Raw.Kind, s.Raw.Unit) + "    Max " + Look.Number(s.Max, s.Raw.Kind, s.Raw.Unit);
        _chart!.Set(_window.History(s.Raw.Id), Look.Accent, v => Look.Number(v, s.Raw.Kind, s.Raw.Unit));
    }

    private void Details()
    {
        _bigValue = null;
        if (Find(_selected) is not { } s)
        {
            TextBlock hint = Look.Text(L.T("Scegli un sensore per vederne il grafico e cambiarne nome, soglie e numero.",
                "Choose a sensor to see its chart and change its name, thresholds and number."), "dim", true);
            hint.TextAlignment = TextAlignment.Center;
            _details.Child = hint;
            return;
        }
        string id = s.Raw.Id;
        SensorConfig c = s.Config;
        _bigValue = Look.Text("");
        _bigValue.FontSize = 26;
        _bigValue.FontWeight = FontWeight.SemiBold;
        _range = Look.Text("", "dim");
        _range.FontSize = 12;
        _chart = new History { Height = 88, Margin = new Thickness(0, 4, 0, 6) };

        void Set(Action<SensorConfig> change) => _window.Engine.Change(x => change(x.Sensors[id]));

        TextBox name = Box(c.Alias ?? "", text => Set(x => x.Alias = text.Length == 0 ? null : text));
        name.Watermark = s.DefaultName;
        name.MaxLength = PluginLayout.NameChars - 1;

        var numbers = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 8 };
        if (s.Raw.Kind == SensorKind.Fan)
        {
            numbers.Children.Add(Labelled(L.T("Allarme sotto", "Alarm below"), NumberBox(c.Low, v => Set(x => (x.Low, x.LowProposed) = (v, true)))));
        }
        else
        {
            numbers.Children.Add(Labelled(L.T("Desiderato", "Wanted"), NumberBox(c.Wanted, v => Set(x => x.Wanted = v))));
        }
        numbers.Children.Add(Labelled(s.Raw.Kind == SensorKind.Fan ? L.T("Allarme sopra", "Alarm above") : L.T("Allarme", "Alarm"), NumberBox(c.Warning, v => Set(x => x.Warning = v))).At(1));
        numbers.Children.Add(Labelled(L.T("Correzione", "Offset"), NumberBox(c.Offset == 0 ? null : c.Offset, v => Set(x => x.Offset = v ?? 0))).At(2));

        _heading = Look.Text(s.Name, "h2");
        _detailsOf = Mark(s);
        TextBlock hardware = Look.Text(s.Raw.Hardware, "dim");
        hardware.FontSize = 12;
        StackPanel column = Look.Column(8, Look.Column(1, _heading, hardware), Look.Column(0, _bigValue, _range), _chart,
            Labelled(L.T("Nome", "Name"), name), numbers);

        if (SpeedFanLayout.HasSlots(s.Raw.Kind))
        {
            column.Children.Add(Labelled(L.T("Numero per le skin SpeedFan", "Number for SpeedFan skins"), PlaceBox(s)));
        }
        column.Children.Add(Look.Column(0,
            Look.Check(L.T("In evidenza (massimo 6)", "Pinned (up to 6)"), c.Pinned, on => _window.Engine.Change(x => (x.Sensors[id].Pinned, x.PinsByHand) = (on, true))),
            Look.Check(L.T("Valore vicino all'orologio", "Value near the clock"), _settings.TraySensor == id,
                on => _window.Engine.Change(x =>
                {
                    x.TraySensor = on ? id : x.TraySensor == id ? null : x.TraySensor;
                    x.TrayByHand = true;
                })),
            Look.Check(L.T("Nascosto dall'elenco", "Hidden from the list"), c.Hidden, on => Set(x => x.Hidden = on))));

        Button up = Look.Button(L.T("Sposta su", "Move up"), () => Move(id, -1));
        Button down = Look.Button(L.T("Sposta giù", "Move down"), () => Move(id, 1));
        Button copy = Look.Button(L.T("Copia per Rainmeter", "Copy for Rainmeter"), () => { }, "primary");
        copy.Click += async (_, _) =>
        {
            if (Find(id) is { } now && TopLevel.GetTopLevel(copy)?.Clipboard is { } board)
            {
                await board.SetTextAsync(RainmeterText.PluginMeasure(now));
                copy.Content = L.T("Copiato", "Copied");
            }
        };
        copy.HorizontalAlignment = HorizontalAlignment.Stretch;
        up.HorizontalAlignment = HorizontalAlignment.Stretch;
        down.HorizontalAlignment = HorizontalAlignment.Stretch;
        var move = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8 };
        move.Children.Add(up);
        move.Children.Add(down.At(1));
        Button board = Look.Button(L.T("Metti sulla plancia", "Put on the dashboard"), () =>
        {
            if (Find(id) is { } now)
            {
                _window.AddToDashboard(now);
            }
        }, "primary");
        board.HorizontalAlignment = HorizontalAlignment.Stretch;
        copy.Classes.Remove("primary");
        column.Children.Add(board);
        column.Children.Add(copy);
        column.Children.Add(move);
        _details.Child = new ScrollViewer { Content = column, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 12, 0), Margin = new Thickness(0, 0, -12, 0) };
        Live(s);
    }

    private void Move(string id, int step)
    {
        if (Find(id) is not { } me)
        {
            return;
        }
        List<SensorConfig> same = _window.Last!.Sensors
            .Where(x => x.Raw.Hardware == me.Raw.Hardware && x.Raw.Kind == me.Raw.Kind && (_showHidden || !x.Config.Hidden))
            .Select(x => x.Config).OrderBy(x => x.Order).ToList();
        int i = same.FindIndex(x => x.Id == id);
        int j = i + step;
        if (i >= 0 && j >= 0 && j < same.Count)
        {
            _window.Engine.Change(_ => (same[i].Order, same[j].Order) = (same[j].Order, same[i].Order));
        }
    }

    private ComboBox PlaceBox(SensorState s)
    {
        Dictionary<int, string> taken = _window.Last!.Sensors
            .Where(x => x.Raw.Kind == s.Raw.Kind && x.Config.Slot.HasValue && x.Raw.Id != s.Raw.Id)
            .GroupBy(x => x.Config.Slot!.Value).ToDictionary(g => g.Key, g => g.First().Name);
        var box = new ComboBox { MaxDropDownHeight = 260 };
        box.Items.Add(L.T("Nessuno", "None"));
        for (int i = 0; i < SpeedFanLayout.Slots; i++)
        {
            box.Items.Add(taken.TryGetValue(i, out string? who) ? $"{i}   ({L.T("ora", "now")}: {who})" : i.ToString(CultureInfo.InvariantCulture));
        }
        box.SelectedIndex = (s.Config.Slot ?? -1) + 1;
        box.SelectionChanged += (_, _) =>
        {
            int? place = box.SelectedIndex <= 0 ? null : box.SelectedIndex - 1;
            HashSet<string> kind = _window.Last!.Sensors.Where(x => x.Raw.Kind == s.Raw.Kind).Select(x => x.Raw.Id).ToHashSet();
            _window.Engine.Change(x =>
            {
                SensorConfig me = x.Sensors[s.Raw.Id];
                // a number has one sensor: whoever had it takes the one left here
                if (place != null && x.Sensors.Values.FirstOrDefault(o => o != me && o.Slot == place && kind.Contains(o.Id)) is { } other)
                {
                    other.Slot = me.Slot;
                    other.NoSlot = me.Slot == null;
                    other.SlotByHand = true;
                }
                me.Slot = place;
                me.NoSlot = place == null;
                me.SlotByHand = true;
            });
        };
        return box;
    }

    private static StackPanel Labelled(string label, Control c)
    {
        TextBlock t = Look.Text(label, "dim");
        t.FontSize = 12;
        return Look.Column(3, t, c);
    }

    /// <summary>Saved with Enter or on leaving the box, never while typing.</summary>
    private static TextBox Box(string text, Action<string> done)
    {
        var box = new TextBox { Text = text };
        string saved = text;
        void Save()
        {
            string now = (box.Text ?? "").Trim();
            if (now != saved)
            {
                saved = now;
                done(now);
            }
        }
        box.LostFocus += (_, _) => Save();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Save();
            }
        };
        return box;
    }

    private static TextBox NumberBox(double? value, Action<double?> done)
    {
        TextBox box = null!;
        box = Box(value?.ToString("0.###", CultureInfo.InvariantCulture) ?? "", text =>
        {
            if (text.Length == 0)
            {
                box.BorderBrush = Look.Edge;
                done(null);
            }
            else if (double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v))
            {
                box.BorderBrush = Look.Edge;
                done(v);
            }
            else
            {
                box.BorderBrush = Look.Bad;
            }
        });
        return box;
    }
}

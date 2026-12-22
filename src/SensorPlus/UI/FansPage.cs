using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using SensorPlus.Core;

namespace SensorPlus.UI;

/// <summary>Fan outputs of the motherboard. Everything belongs to the BIOS until the user says otherwise, one fan at a time.</summary>
internal sealed class FansPage : IPage
{
    private sealed record Line(Border Card, TextBlock Speed, TextBlock State);

    private readonly MainWindow _window;
    private readonly StackPanel _list = new() { Spacing = 8, Margin = new Thickness(0, 0, 12, 0) };
    private readonly Border _details = new() { Classes = { "card" } };
    private readonly TextBlock _state = Look.Text("", null, true);
    private readonly Dictionary<string, Line> _lines = [];
    private readonly CurveEditor _curve = new();
    private readonly Decorator _inside = new() { Margin = new Thickness(0, 0, 12, 0) };
    private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0, 0, -12, 0) };
    private readonly CheckBox _master;
    private string _signature = "";
    private string? _selected;
    private bool _asking;
    private string _detailsOf = "";

    public Control View { get; }

    internal CurveEditor Curve => _curve;

    public FansPage(MainWindow window)
    {
        _window = window;
        _master = Look.Check(L.T("Sensor Plus comanda le ventole scelte qui sotto", "Sensor Plus drives the fans chosen below"),
            window.Engine.Ask(s => s.FanControl), on => _window.Engine.Change(s => s.FanControl = on));
        StackPanel top = Look.Column(4, _master, _state,
            Look.Text(L.T("Se il programma si chiude o si blocca, le ventole tornano al BIOS da sole. Da 90 gradi in su vanno al 100%, e mai sotto il 25%. Chiudi gli altri programmi che comandano le ventole, come Armoury Crate.",
                "If the program closes or hangs, the fans go back to the BIOS by themselves. From 90 degrees up they go to 100%, and never below 25%. Close other programs that drive the fans, such as Armoury Crate."), "dim", true));
        _curve.Changed += points =>
        {
            if (_selected is { } id)
            {
                Set(id, f => f.Points = points);
            }
        };
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("296,*"), RowDefinitions = new RowDefinitions("Auto,*"), ColumnSpacing = 12, RowSpacing = 12, Margin = new Thickness(16) };
        Border head = Look.Card(top);
        Grid.SetColumnSpan(head, 2);
        g.Children.Add(head);
        g.Children.Add(new ScrollViewer { Content = _list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }.At(0, 1));
        // the curve takes the room there is, and on a low window the panel scrolls instead of squeezing it
        _scroll.SizeChanged += (_, e) => _inside.MinHeight = Math.Max(0, e.NewSize.Height);
        _scroll.Content = _inside;
        _details.Child = _scroll;
        g.Children.Add(_details.At(1, 1));
        View = g;
    }

    private void Set(string id, Action<FanSetting> change) => _window.Engine.Change(s =>
    {
        if (!s.Fans.TryGetValue(id, out FanSetting? f))
        {
            s.Fans[id] = f = new FanSetting();
        }
        change(f);
    });

    private static SensorState? Speed(Snapshot s, string control) => s.Sensors.FirstOrDefault(x => x.Raw.Id == control.Replace("/control/", "/fan/"));

    /// <summary>The name the user gave to the fan is worth for its output too.</summary>
    private static string Name(Snapshot s, SensorState control) =>
        control.Config.Alias ?? (Speed(s, control.Raw.Id)?.Config.Alias is { Length: > 0 } alias ? alias : control.Name);

    public void Display(Snapshot s)
    {
        List<SensorState> controls = s.Sensors.Where(x => x.Raw is { Kind: SensorKind.Control, Class: HardwareClass.Motherboard }).ToList();
        string signature = string.Join('\n', controls.Select(x => x.Raw.Id + Name(s, x))) + s.DriverReady;
        if (signature != _signature)
        {
            _signature = signature;
            _list.Children.Clear();
            _lines.Clear();
            foreach (SensorState c in controls)
            {
                _list.Children.Add(Make(c.Raw.Id, Name(s, c)));
            }
            if (controls.Count == 0)
            {
                _list.Children.Add(Look.Text(!s.DriverReady
                    ? L.T("Il driver PawnIO non risponde: installalo dalle Impostazioni.", "The PawnIO driver does not answer: install it from Settings.")
                    : L.T("Su questa scheda madre non si trovano uscite per le ventole.", "No fan outputs found on this motherboard."), "dim", true));
            }
            if (_selected == null || controls.All(c => c.Raw.Id != _selected))
            {
                // the first fan that turns and is not a pump
                _selected = (controls.FirstOrDefault(c => !Defaults.IsPump(c.Raw.Name) && Speed(s, c.Raw.Id)?.Value > 0) ?? controls.FirstOrDefault())?.Raw.Id;
            }
            _detailsOf = "";
        }
        FanControl fans = _window.Keeper.Fans;
        (_state.Text, _state.Foreground) = fans.State switch
        {
            FanState.Off => (L.T("Adesso comanda il BIOS.", "The BIOS is in charge now."), Look.Dim),
            FanState.Starting => (L.T("Mi collego alla scheda madre...", "Connecting to the motherboard..."), Look.Dim),
            FanState.On when fans.Problem.Length > 0 => (fans.Problem, Look.Warn),
            FanState.On => (L.T("Le ventole scelte seguono la loro curva.", "The chosen fans follow their curve."), Look.Good),
            FanState.Lost => (L.T("Il processo di guardia è stato chiuso a forza: per sicurezza le ventole sono al 100%. Riavvia il PC per ridarle al BIOS.",
                "The guard process was killed: to be safe the fans are at 100%. Restart the PC to give them back to the BIOS."), Look.Bad),
            _ => (L.T("Non riesco a comandare le ventole: ", "The fans cannot be driven: ") + fans.Problem, Look.Bad),
        };
        foreach (SensorState c in controls)
        {
            Line l = _lines[c.Raw.Id];
            l.Speed.Text = Look.Number(Speed(s, c.Raw.Id)?.Value, SensorKind.Fan, "RPM") + "   " + (c.Value is { } p ? $"{p:0}%" : "—");
            bool on = fans.Asked(c.Raw.Id) != null;
            l.State.Text = Defaults.IsPump(c.Raw.Name) ? L.T("Pompa: resta al BIOS", "Pump: stays with the BIOS")
                : on ? L.T("Segue la curva", "Follows its curve") : L.T("Comanda il BIOS", "BIOS in charge");
            l.State.Foreground = on ? Look.Good : Look.Dim;
            l.Card.BorderBrush = c.Raw.Id == _selected ? Look.Accent : Look.Edge;
        }
        Details(s, controls);
    }

    private Border Make(string id, string name)
    {
        TextBlock speed = Look.Text("");
        TextBlock state = Look.Text("", "dim");
        state.FontSize = 12;
        TextBlock title = Look.Text(name, "h2");
        ToolTip.SetTip(title, name);
        Border card = Look.Card(Look.Column(3, title, speed, state));
        card.Padding = new Thickness(14, 10);
        card.Cursor = new Cursor(StandardCursorType.Hand);
        card.PointerPressed += (_, _) => Select(id);
        _lines[id] = new Line(card, speed, state);
        return card;
    }

    internal void Select(string id)
    {
        (_selected, _asking, _detailsOf) = (id, false, "");
        if (_window.Last != null)
        {
            Display(_window.Last);
        }
    }

    private void Details(Snapshot s, List<SensorState> controls)
    {
        if (controls.FirstOrDefault(c => c.Raw.Id == _selected) is not { } control)
        {
            _inside.Child = null;
            _details.IsVisible = false;
            return;
        }
        _details.IsVisible = true;
        string id = control.Raw.Id;
        (bool enabled, string? source, List<FanPoint> points) = _window.Engine.Ask(x => x.Fans.TryGetValue(id, out FanSetting? f)
            ? (f.Enabled, f.Source, f.Points) : (false, null, FanCurve.Usual()));
        List<SensorState> temperatures = s.Sensors.Where(x => x.Raw.Kind == SensorKind.Temperature && x.Raw.Class != HardwareClass.Storage
            && !x.Config.Hidden && x.Value.HasValue).ToList();
        source ??= (temperatures.FirstOrDefault(x => x.Raw.Class == HardwareClass.Cpu) ?? temperatures.FirstOrDefault())?.Raw.Id;
        _curve.Set(points, s.Sensors.FirstOrDefault(x => x.Raw.Id == source)?.Value);
        // rebuilt only when something is chosen or changed: never under an open list or a point being dragged
        string of = string.Join('|', id, enabled, source, _asking, _signature.GetHashCode());
        if (of == _detailsOf || _curve.Dragging)
        {
            return;
        }
        _detailsOf = of;
        string name = Name(s, control);
        (_curve.Parent as Panel)?.Children.Remove(_curve);
        var g = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), RowSpacing = 12 };
        g.Children.Add(Look.Text(name, "h2"));
        if (Defaults.IsPump(control.Raw.Name))
        {
            g.Children.Add(Look.Text(L.T("È l'uscita di una pompa: Sensor Plus non la comanda. Se rallenta troppo, il liquido si ferma e la CPU si surriscalda. Nella pagina Sensori puoi metterle un allarme.",
                "It is the output of a pump: Sensor Plus does not drive it. If it slows down too much the liquid stops and the CPU overheats. In the Sensors page you can give it an alarm."), "dim", true).At(0, 1));
            _inside.Child = g;
            return;
        }
        if (_asking)
        {
            double? rpm = Speed(s, id)?.Value;
            TextBlock warning = Look.Text(L.T("A questa uscita è attaccata una ventola, e non la pompa del raffreddamento a liquido?", "Is a fan connected to this output, and not the pump of a liquid cooler?")
                + (rpm > 3000 ? L.T($" Gira a {rpm:0} RPM, che è una velocità da pompa.", $" It turns at {rpm:0} RPM, which is the speed of a pump.") : ""), null, true);
            warning.Foreground = Look.Warn;
            g.Children.Add(Look.Column(10, warning, Look.Buttons(
                Look.Button(L.T("Sì, è una ventola", "Yes, it is a fan"), () =>
                {
                    _asking = false;
                    Set(id, f => (f.Enabled, f.Source) = (true, source));
                    _master.IsChecked = true;
                }, "primary"),
                Look.Button(L.T("No, lasciala al BIOS", "No, leave it to the BIOS"), () => Select(id)))).At(0, 1));
        }
        else
        {
            Button b = enabled
                ? Look.Button(L.T("Ridai la ventola al BIOS", "Give the fan back to the BIOS"), () => Set(id, f => f.Enabled = false))
                : Look.Button(L.T("Falle seguire la curva", "Make it follow the curve"), () =>
                {
                    _asking = true;
                    _detailsOf = "";
                    Display(_window.Last!);
                }, "primary");
            var box = new ComboBox { Width = 280, HorizontalAlignment = HorizontalAlignment.Left, MaxDropDownHeight = 260 };
            foreach (SensorState t in temperatures)
            {
                box.Items.Add(new ComboBoxItem { Content = t.Name + "  (" + Look.Short(t) + ")", Tag = t.Raw.Id });
            }
            box.SelectedIndex = temperatures.FindIndex(t => t.Raw.Id == source);
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedItem is ComboBoxItem { Tag: string chosen })
                {
                    Set(id, f => f.Source = chosen);
                }
            };
            TextBlock label = Look.Text(L.T("Temperatura da seguire", "Temperature to follow"), "dim");
            label.FontSize = 12;
            g.Children.Add(Look.Column(12, Look.Buttons(b, Look.Button(L.T("Curva iniziale", "First curve"), () => Set(id, f => f.Points = FanCurve.Usual()))),
                Look.Column(3, label, box)).At(0, 1));
        }
        g.Children.Add(_curve.At(0, 2));
        g.Children.Add(Look.Text(L.T("Trascina i punti. La linea verde è la temperatura di adesso.", "Drag the points. The green line is the temperature now."), "dim", true).At(0, 3));
        _inside.Child = g;
    }
}

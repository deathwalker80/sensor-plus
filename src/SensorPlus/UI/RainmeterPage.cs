using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using SensorPlus.Core;

namespace SensorPlus.UI;

/// <summary>The two ways to reach Rainmeter side by side: the numbers of SpeedFan, and the plugin.</summary>
internal sealed class RainmeterPage : IPage
{
    private readonly MainWindow _window;
    private readonly StackPanel _table = new();
    private readonly TextBlock _outcome = Look.Text("", null, true);
    private readonly TextBlock _plugin = Look.Text("", "dim", true);
    private readonly Dictionary<string, TextBlock> _values = [];
    private readonly Dictionary<SensorKind, Button> _chips = [];
    private SensorKind _kind = SensorKind.Temperature;
    private string _signature = "";
    private readonly RainmeterManager _manager = new();
    private readonly Control _data;
    private readonly Control[] _tabs;

    public Control View { get; }

    public RainmeterPage(MainWindow window, Settings settings)
    {
        _window = window;
        _outcome.IsVisible = false;
        var chips = new WrapPanel { ItemSpacing = 7, LineSpacing = 7 };
        foreach (SensorKind k in new[] { SensorKind.Temperature, SensorKind.Fan, SensorKind.Voltage })
        {
            SensorKind kind = k;
            Button b = Look.Button(Look.Kind(k), () =>
            {
                _kind = kind;
                Marks();
            }, "chip");
            _chips[k] = b;
            chips.Children.Add(b);
        }
        var left = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"), RowSpacing = 10 };
        left.Children.Add(Look.Column(4, Look.Text(L.T("Skin fatte per SpeedFan", "Skins made for SpeedFan"), "h2"),
            Look.Text(L.T("Leggono questi numeri senza modifiche. SpeedFan deve essere chiuso. Per cambiare un numero, scegli il sensore nella pagina Sensori.",
                "They read these numbers with no change. SpeedFan must be closed. To change a number, choose the sensor in the Sensors page."), "dim", true)));
        left.Children.Add(Look.Check(L.T("Pubblica i dati nel formato SpeedFan", "Publish the data in SpeedFan's format"),
            settings.SpeedFanBlock, on => _window.Engine.Change(s => s.SpeedFanBlock = on)).At(0, 1));
        left.Children.Add(chips.At(0, 2));
        left.Children.Add(new ScrollViewer { Content = _table, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }.At(0, 3));

        StackPanel right = Look.Column(12,
            Look.Column(4, Look.Text(L.T("Skin nuove, con il plugin", "New skins, with the plugin"), "h2"),
                Look.Text(L.T("Tutti i sensori, chiamati per nome: nessun limite di 32 e niente numeri da ricordare.",
                    "Every sensor, by name: no limit of 32 and no numbers to remember."), "dim", true)),
            Look.Check(L.T("Pubblica i dati per il plugin", "Publish the data for the plugin"),
                settings.PluginBlock, on => _window.Engine.Change(s => s.PluginBlock = on)),
            _plugin,
            Look.Buttons(
                Look.Button(L.T("Installa il plugin", "Install the plugin"), InstallPlugin, "primary"),
                Look.Button(L.T("Crea la skin di esempio", "Create the example skin"), CreateSkin)),
            _outcome,
            Look.Text(L.T("Misura da mettere in una skin", "Measure to put in a skin"), "h2"),
            Code("[MeasureCPU]\nMeasure=Plugin\nPlugin=SensorPlus\nSensor=" + L.T("nome del sensore", "name of the sensor") + "\nValue=Current"),
            Look.Text(L.T("Value accetta Current, Min, Max, Alarm, Name, Hardware, Unit. Il testo già pronto di ogni sensore si copia dalla pagina Sensori.",
                "Value takes Current, Min, Max, Alarm, Name, Hardware, Unit. The ready text of each sensor is copied from the Sensors page."), "dim", true));

        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 12 };
        g.Children.Add(Look.Card(left));
        g.Children.Add(Look.Card(new ScrollViewer { Content = right, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }).At(1));
        _manager.Changed += Plugin;
        _manager.Edit += () => window.Go(5);
        _data = g;
        _tabs = [Look.Button(L.T("Gestione", "Manage"), () => Tab(0), "chip"), Look.Button(L.T("Dati per le skin", "Data for the skins"), () => Tab(1), "chip")];
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 12, Margin = new Thickness(16) };
        root.Children.Add(Look.Buttons(_tabs));
        root.Children.Add(_manager.View.At(0, 1));
        root.Children.Add(_data.At(0, 1));
        View = root;
        Tab(0);
        Marks();
        Plugin();
    }

    internal RainmeterManager Manager => _manager;

    internal void Tab(int tab)
    {
        _manager.View.IsVisible = tab == 0;
        _data.IsVisible = tab == 1;
        for (int i = 0; i < _tabs.Length; i++)
        {
            _tabs[i].Classes.Set("on", i == tab);
        }
    }

    private static Border Code(string text) => new()
    {
        Background = Look.Back,
        BorderBrush = Look.Edge,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(12, 10),
        Child = new SelectableTextBlock { Text = text, FontFamily = new FontFamily("Consolas, DejaVu Sans Mono, monospace"), LineHeight = 19 },
    };

    private void Marks()
    {
        foreach ((SensorKind k, Button b) in _chips)
        {
            b.Classes.Set("on", k == _kind);
        }
        if (_window.Last != null)
        {
            Display(_window.Last);
        }
    }

    private void Plugin()
    {
        if (!OperatingSystem.IsWindows())
        {
            _plugin.Text = L.T("Plugin non ancora installato.", "Plugin not installed yet.");
            return;
        }
        string? version = WindowsTools.PluginVersion();
        _plugin.Text = !WindowsTools.RainmeterFound()
            ? L.T("Rainmeter non trovato per questo utente.", "Rainmeter not found for this user.")
            : version == null
                ? L.T("Plugin non ancora installato.", "Plugin not installed yet.")
                : L.T($"Plugin installato: versione {version}.", $"Plugin installed: version {version}.");
    }

    private void Try(Func<string> action)
    {
        try
        {
            _outcome.Text = action();
            _outcome.IsVisible = true;
            _outcome.Foreground = Look.Good;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _outcome.Text = e.Message;
            _outcome.IsVisible = true;
            _outcome.Foreground = Look.Bad;
        }
        Plugin();
    }

    private void InstallPlugin() => Try(() =>
    {
        try
        {
            WindowsTools.InstallPlugin();
        }
        catch (IOException e)
        {
            throw new IOException(L.T("Il plugin è in uso: esci da Rainmeter e riprova.", "The plugin is in use: exit Rainmeter and try again.")
                + " (" + e.Message + ")", e);
        }
        return L.T("Plugin installato. Aggiorna le skin in Rainmeter.", "Plugin installed. Refresh the skins in Rainmeter.");
    });

    private void CreateSkin() => Try(() =>
    {
        List<SensorState> pins = _window.Last?.Sensors.Where(x => x.Config.Pinned).OrderBy(x => x.Config.Order).ToList() ?? [];
        if (pins.Count == 0)
        {
            throw new InvalidOperationException(L.T("Nessun sensore in evidenza: scegline almeno uno nella pagina Sensori.",
                "No pinned sensor: choose at least one in the Sensors page."));
        }
        string file = WindowsTools.WriteSkin(RainmeterText.Skin(pins, AppInfo.Version));
        return L.T("Skin creata coi sensori in evidenza: ", "Skin created with the pinned sensors: ") + file
            + L.T(". In Rainmeter premi \"Aggiorna tutto\" e caricala.", ". In Rainmeter press \"Refresh all\" and load it.");
    });

    public void Display(Snapshot s)
    {
        if (_manager.View.IsVisible)
        {
            _manager.Display();
        }
        List<SensorState> shown = s.Sensors.Where(x => x.Raw.Kind == _kind && x.Config.Slot.HasValue).OrderBy(x => x.Config.Slot).ToList();
        string signature = _kind + string.Join('\n', shown.Select(x => x.Config.Slot + x.Raw.Id + x.Name));
        if (signature != _signature)
        {
            _signature = signature;
            _table.Children.Clear();
            _values.Clear();
            foreach (SensorState x in shown)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("30,5*,4*,76"), Height = 28, ColumnSpacing = 8, Margin = new Thickness(0, 0, 12, 0) };
                TextBlock number = Look.Text(x.Config.Slot!.Value.ToString(CultureInfo.InvariantCulture));
                number.Foreground = Look.Accent;
                number.FontWeight = FontWeight.SemiBold;
                TextBlock value = Look.Text("");
                value.HorizontalAlignment = HorizontalAlignment.Right;
                row.Children.Add(number);
                TextBlock name = Look.Text(x.Name);
                ToolTip.SetTip(row, x.Name + "\n" + x.Raw.Hardware);
                row.Children.Add(name.At(1));
                row.Children.Add(Look.Text(Look.Short(x), "dim").At(2));
                row.Children.Add(value.At(3));
                _table.Children.Add(row);
                _values[x.Raw.Id] = value;
            }
            if (shown.Count == 0)
            {
                _table.Children.Add(Look.Text(L.T("Nessun sensore di questo tipo.", "No sensor of this kind."), "dim"));
            }
        }
        foreach (SensorState x in shown)
        {
            _values[x.Raw.Id].Text = Look.Number(x.Value, x.Raw.Kind, x.Raw.Unit);
        }
    }
}

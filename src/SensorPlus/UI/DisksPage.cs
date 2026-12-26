using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using SensorPlus.Core;

namespace SensorPlus.UI;

/// <summary>A card for each disk: letters, state, space, wear, hours and data written.</summary>
internal sealed class DisksPage : IPage
{
    private sealed record Card(TextBlock State, TextBlock Temperature, Border Bar, TextBlock Space, TextBlock[] Values, TextBlock Worse);

    private readonly WrapPanel _cards = new() { ItemSpacing = 12, LineSpacing = 12 };
    private readonly TextBlock _none = Look.Text(L.T("Cerco i dischi...", "Looking for disks..."), "dim");
    private readonly Dictionary<string, Card> _shown = [];
    private string _signature = "";

    public Control View { get; }

    private readonly MainWindow _window;

    public DisksPage(MainWindow window)
    {
        _window = window;
        var g = new Grid { Margin = new Thickness(16) };
        g.Children.Add(_cards);
        g.Children.Add(_none);
        _none.HorizontalAlignment = HorizontalAlignment.Center;
        View = new ScrollViewer { Content = g, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        // as many cards in a line as fit, all of the same width
        View.SizeChanged += (_, e) =>
        {
            double room = e.NewSize.Width - 32;
            int n = Math.Max(1, (int)((room + 12) / 312));
            _cards.ItemWidth = Math.Floor((room - 12 * (n - 1)) / n);
        };
    }

    public void Display(Snapshot s)
    {
        List<DiskState> disks = s.Disks.OrderBy(d => d.Drive == null).ThenBy(d => d.Drive, StringComparer.Ordinal).ToList();
        _none.IsVisible = disks.Count == 0;
        if (s.Sensors.Count > 0)
        {
            _none.Text = L.T("Nessun disco letto.", "No disk read.");
        }
        string signature = string.Join('\n', disks.Select(d => d.Id + d.Drive));
        if (signature != _signature)
        {
            _signature = signature;
            _cards.Children.Clear();
            _shown.Clear();
            foreach (DiskState d in disks)
            {
                _cards.Children.Add(Make(d));
            }
        }
        ILookup<string, SensorState> byDisk = s.Sensors.Where(x => x.Raw.Class == HardwareClass.Storage).ToLookup(x => string.Join('/', x.Raw.Id.Split('/').Take(3)));
        foreach (DiskState d in disks)
        {
            Card c = _shown[d.Id];
            SensorState? Find(string name) => byDisk[d.Id].FirstOrDefault(x => x.Raw.Name == name);
            string Shown(string name, Func<double, string> text) => Find(name)?.Value is { } v ? text(v) : "—";
            (c.State.Text, c.State.Foreground) = d.Health switch
            {
                DiskHealth.Good => (L.T("In salute", "Healthy"), Look.Good),
                DiskHealth.Caution => (L.T("Da tenere d'occhio", "Keep an eye on it"), Look.Warn),
                DiskHealth.Bad => (L.T("Si sta guastando: salva i dati", "Failing: save your data"), Look.Bad),
                _ when d.Usb => (L.T("Via USB: temperatura e salute non arrivano", "By USB: no temperature nor health"), Look.Dim),
                _ => (L.T("Stato non dichiarato", "State not told"), Look.Dim),
            };
            if (d.Reason != null || d is { Usb: true, Health: DiskHealth.Unknown })
            {
                ToolTip.SetTip(c.State, d.Reason ?? L.T("L'adattatore USB di questo disco non le passa al PC.", "The USB adapter of this disk does not pass them on to the PC."));
            }
            SensorState? t = Find("Temperature");
            c.Temperature.Text = t == null ? "" : Look.Number(t.Value, t.Raw.Kind, t.Raw.Unit);
            c.Temperature.Foreground = t?.Alarm is AlarmState.Alarm or AlarmState.AboveWanted ? Look.For(t.Alarm) : Look.Ink;
            double? used = Find("Used Space")?.Value;
            double? total = Find("Total Space")?.Value;
            double part = Math.Clamp((used ?? 0) / 100, 0, 1);
            ((Grid)c.Bar.Parent!).ColumnDefinitions = [new ColumnDefinition(part, GridUnitType.Star), new ColumnDefinition(1 - part, GridUnitType.Star)];
            c.Bar.Background = used >= 90 ? Look.Warn : Look.Accent;
            c.Space.Text = used is { } u
                ? L.T($"{u:0}% pieno", $"{u:0}% full") + (total is { } all ? ", " + Look.Number(all * (100 - u) / 100, SensorKind.Other, "B") + L.T(" liberi su ", " free of ") + Look.Number(all, SensorKind.Other, "B") : "")
                : L.T("Spazio non leggibile", "Space not readable");
            string name = (d.Drive == null ? "" : d.Drive + " ") + d.Model;
            Trouble? worse = _window.Keeper.Troubles.FirstOrDefault(t => t.OfDisk && t.Name == name);
            c.Worse.IsVisible = worse != null;
            c.Worse.Text = worse == null ? "" : worse.Time.ToString("dd/MM", System.Globalization.CultureInfo.InvariantCulture) + TroubleWindow.Sentence(worse)[name.Length..];
            string[] values =
            [
                Shown("Life", v => v.ToString("0") + "%"),
                Shown("Data Written", v => Look.Number(v, SensorKind.Other, "B")),
                Shown("Power On Hours", v => Hours(v)),
                Shown("Power On Count", v => v.ToString("0")),
            ];
            for (int i = 0; i < values.Length; i++)
            {
                c.Values[i].Text = values[i];
            }
        }
    }

    private static string Hours(double h) => h < 48 ? L.T($"{h:0} ore", $"{h:0} hours")
        : L.T($"{h:0} ore ({h / 24:0} giorni)", $"{h:0} hours ({h / 24:0} days)");

    private Border Make(DiskState d)
    {
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 9 };
        TextBlock letter = Look.Text(d.Drive ?? "–");
        letter.FontSize = 22;
        letter.FontWeight = FontWeight.SemiBold;
        letter.Foreground = Look.Accent;
        TextBlock model = Look.Text(d.Model, "h2");
        ToolTip.SetTip(model, d.Model);
        TextBlock state = Look.Text("", null);
        state.FontSize = 12;
        TextBlock temperature = Look.Text("");
        temperature.FontSize = 15;
        temperature.FontWeight = FontWeight.SemiBold;
        head.Children.Add(letter);
        head.Children.Add(Look.Column(1, model, state).At(1));
        head.Children.Add(temperature.At(2));

        var bar = new Border { Height = 6, CornerRadius = new CornerRadius(3) };
        var room = new Grid { Height = 6 };
        var track = new Border { Background = Look.Field, CornerRadius = new CornerRadius(3) };
        Grid.SetColumnSpan(track, 2);
        room.Children.Add(track);
        room.Children.Add(bar);
        TextBlock space = Look.Text("", "dim");
        space.FontSize = 12;

        string[] names = [L.T("Vita residua", "Life left"), L.T("Dati scritti", "Data written"), L.T("Acceso per", "Powered on for"), L.T("Accensioni", "Times turned on")];
        var values = new TextBlock[names.Length];
        StackPanel table = Look.Column(4);
        for (int i = 0; i < names.Length; i++)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            row.Children.Add(Look.Text(names[i], "dim"));
            row.Children.Add((values[i] = Look.Text("")).At(1));
            table.Children.Add(row);
        }
        TextBlock worse = Look.Text("", null, true);
        worse.Foreground = Look.Warn;
        worse.FontSize = 12;
        _shown[d.Id] = new Card(state, temperature, bar, space, values, worse);
        return Look.Card(Look.Column(12, head, Look.Column(6, room, space), table, worse));
    }
}

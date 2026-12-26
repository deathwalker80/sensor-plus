using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SensorPlus.Core;

namespace SensorPlus.UI;

/// <summary>Up to four sensors of the same kind along hours or days, and the last alarms.</summary>
internal sealed class HistoryPage : IPage
{
    private const int Most = 4;
    private static readonly IBrush[] Colours = [Look.Accent, Brush.Parse("#F0883E"), Look.Good, Brush.Parse("#DB61A2")];
    private static readonly (int Hours, string It, string En)[] Ranges =
        [(1, "1 ora", "1 hour"), (6, "6 ore", "6 hours"), (24, "24 ore", "24 hours"), (168, "7 giorni", "7 days"), (720, "30 giorni", "30 days")];

    private readonly MainWindow _window;
    private readonly StackPanel _list = new();
    private readonly WrapPanel _legend = new() { ItemSpacing = 16, LineSpacing = 4 };
    private readonly TimeChart _chart = new();
    private readonly TextBlock _empty = Look.Text("", "dim", true);
    private readonly TextBlock _outcome = Look.Text("", "dim");
    private readonly StackPanel _alarms = new() { Spacing = 5 };
    private readonly Dictionary<string, CheckBox> _boxes = [];
    private readonly List<string> _chosen = [];
    private readonly List<Button> _chips = [];
    private string _signature = "";
    private int _hours = 6;
    private bool _changing;
    private bool _reading;
    private DateTime _read = DateTime.MinValue;

    public Control View { get; }

    /// <summary>For the preview tool: reads at once instead of in the background.</summary>
    internal static bool AtOnce { get; set; }

    internal TimeChart Chart => _chart;

    public HistoryPage(MainWindow window)
    {
        _window = window;
        var ranges = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        foreach ((int hours, string it, string en) in Ranges)
        {
            int h = hours;
            Button b = Look.Button(L.T(it, en), () => Range(h), "chip");
            b.Tag = h;
            _chips.Add(b);
            ranges.Children.Add(b);
        }
        var tools = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        tools.Children.Add(ranges);
        tools.Children.Add(Look.Button(L.T("Esporta in CSV", "Export as CSV"), Export).At(1));

        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.TextAlignment = TextAlignment.Center;
        _empty.Margin = new Thickness(30);
        _outcome.IsVisible = false;
        var plot = new Panel { MinHeight = 120 };
        plot.Children.Add(_chart);
        plot.Children.Add(_empty);
        var chart = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), RowSpacing = 10 };
        chart.Children.Add(tools);
        chart.Children.Add(_legend.At(0, 1));
        chart.Children.Add(plot.At(0, 2));
        chart.Children.Add(_outcome.At(0, 3));

        var alarms = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 8 };
        alarms.Children.Add(Look.Text(L.T("Ultimi allarmi e problemi", "Last alarms and problems"), "h2"));
        alarms.Children.Add(new ScrollViewer { Content = _alarms, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }.At(0, 1));

        var right = new Grid { RowDefinitions = new RowDefinitions("*,150"), RowSpacing = 12 };
        right.Children.Add(Look.Card(chart));
        right.Children.Add(Look.Card(alarms).At(0, 1));
        var left = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 8 };
        left.Children.Add(Look.Text(L.T("Scegline fino a 4 dello stesso tipo", "Choose up to 4 of the same kind"), "dim", true));
        left.Children.Add(new ScrollViewer { Content = _list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }.At(0, 1));
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("250,*"), ColumnSpacing = 12, Margin = new Thickness(16) };
        g.Children.Add(Look.Card(left));
        g.Children.Add(right.At(1));
        View = g;
        Range(_hours);
    }

    internal void Range(int hours)
    {
        _hours = hours;
        foreach (Button b in _chips)
        {
            b.Classes.Set("on", (int)b.Tag! == hours);
        }
        Refresh();
    }

    public void Display(Snapshot s)
    {
        List<SensorState> worth = s.Sensors.Where(HistoryStore.Worth).ToList();
        string signature = string.Join('\n', worth.Select(x => x.Raw.Id + x.Name));
        if (signature != _signature)
        {
            _signature = signature;
            Fill(worth);
        }
        // the file gets a line a minute: more often there is nothing new to read
        if (DateTime.Now - _read > TimeSpan.FromSeconds(30))
        {
            Refresh();
        }
    }

    private void Fill(List<SensorState> worth)
    {
        if (_chosen.Count == 0)
        {
            _chosen.AddRange(worth.Where(x => x.Config.Pinned && x.Raw.Kind == SensorKind.Temperature).Take(2).Select(x => x.Raw.Id));
        }
        _list.Children.Clear();
        _boxes.Clear();
        foreach (IGrouping<SensorKind, SensorState> kind in worth.GroupBy(x => x.Raw.Kind).OrderBy(k => k.Key))
        {
            TextBlock title = Look.Text(Look.Kind(kind.Key), "h2");
            title.Foreground = Look.Accent;
            title.Margin = new Thickness(0, 8, 0, 2);
            _list.Children.Add(title);
            foreach (SensorState x in kind.OrderByDescending(x => x.Config.Pinned).ThenBy(x => x.Raw.Class).ThenBy(x => x.Config.Order))
            {
                string id = x.Raw.Id;
                var box = new CheckBox { Content = Look.Text(x.Name), IsChecked = _chosen.Contains(id), HorizontalAlignment = HorizontalAlignment.Stretch };
                ToolTip.SetTip(box, x.Name + "\n" + x.Raw.Hardware);
                box.IsCheckedChanged += (_, _) => Choose(id, box.IsChecked == true);
                _boxes[id] = box;
                _list.Children.Add(box);
            }
        }
        Refresh();
    }

    internal void Choose(string id, bool on)
    {
        if (_changing)
        {
            return;
        }
        SensorKind? Kind(string x) => _window.Last?.Sensors.FirstOrDefault(s => s.Raw.Id == x)?.Raw.Kind;
        _chosen.Remove(id);
        if (on)
        {
            // another kind has another scale: it starts a new chart
            _chosen.RemoveAll(x => Kind(x) != Kind(id));
            if (_chosen.Count == Most)
            {
                _chosen.RemoveAt(0);
            }
            _chosen.Add(id);
        }
        _changing = true;
        foreach ((string x, CheckBox b) in _boxes)
        {
            b.IsChecked = _chosen.Contains(x);
        }
        _changing = false;
        Refresh();
    }

    private void Refresh()
    {
        if (_window.Last is not { } last || _reading)
        {
            return;
        }
        _read = DateTime.Now;
        List<SensorState> sensors = _chosen.Select(id => last.Sensors.FirstOrDefault(s => s.Raw.Id == id)).OfType<SensorState>().ToList();
        int hours = _hours;
        DateTime to = DateTime.Now;
        DateTime from = to.AddHours(-hours);
        HistoryStore store = _window.Keeper.History;
        string asked = string.Join('\n', _chosen) + hours;
        (Dictionary<string, List<HistoryPoint>>, IReadOnlyList<AlarmEvent>, string?) Work()
        {
            try
            {
                return (store.Read(sensors.Select(s => s.Raw.Id).ToList(), from, to, 700), store.Alarms(50), null);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return ([], [], e.Message);
            }
        }
        void Show((Dictionary<string, List<HistoryPoint>> data, IReadOnlyList<AlarmEvent> alarms, string? problem) r)
        {
            _legend.Children.Clear();
            var series = new List<Series>();
            for (int i = 0; i < sensors.Count; i++)
            {
                List<HistoryPoint> points = r.data.GetValueOrDefault(sensors[i].Raw.Id) ?? [];
                series.Add(new Series(sensors[i].Name, Colours[i], points));
                var item = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                item.Children.Add(new Border { Width = 14, Height = 3, CornerRadius = new CornerRadius(2), Background = Colours[i], VerticalAlignment = VerticalAlignment.Center });
                item.Children.Add(Look.Text(sensors[i].Name));
                _legend.Children.Add(item);
            }
            SensorState? first = sensors.FirstOrDefault();
            _chart.Set(series, from, to, v => first == null ? "" : Look.Number(v, first.Raw.Kind, first.Raw.Unit));
            _empty.IsVisible = series.All(s => s.Points.Count == 0);
            _empty.Text = r.problem ?? _window.Keeper.HistoryProblem ?? (sensors.Count == 0
                ? L.T("Scegli un sensore a sinistra.", "Choose a sensor on the left.")
                : L.T("Ancora niente in questo periodo: Sensor Plus scrive una riga al minuto mentre è aperto, anche ridotto vicino all'orologio.",
                    "Nothing yet in this period: Sensor Plus writes a line a minute while it is open, near the clock too."));
            _alarms.Children.Clear();
            IReadOnlyList<Trouble> troubles = _window.Keeper.Troubles;
            foreach ((DateTime time, string text, IBrush colour) in r.alarms
                .Select(e => (e.Time, e.Begins ? AlarmWindow.Sentence(e) : L.T($"{e.Name}: rientrato", $"{e.Name}: back to normal"), e.Begins ? Look.Bad : Look.Good))
                .Concat(troubles.Select(t => (t.Time, TroubleWindow.Sentence(t), t.Severe ? Look.Bad : Look.Warn))).OrderByDescending(x => x.Time))
            {
                TextBlock t = Look.Text(time.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture) + "   " + text, null, true);
                t.Foreground = colour;
                _alarms.Children.Add(t);
            }
            if (r.alarms.Count + troubles.Count == 0)
            {
                _alarms.Children.Add(Look.Text(L.T("Nessun allarme e nessun problema.", "No alarm and no problem."), "dim"));
            }
        }
        if (AtOnce)
        {
            Show(Work());
            return;
        }
        _reading = true;
        Task.Run(Work).ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            _reading = false;
            if (t.IsCompletedSuccessfully)
            {
                Show(t.Result);
            }
            // changed while it was reading: once more
            if (asked != string.Join('\n', _chosen) + _hours)
            {
                Refresh();
            }
        }));
    }

    private async void Export()
    {
        List<(string, string)> sensors = _chosen.Select(id => _window.Last?.Sensors.FirstOrDefault(s => s.Raw.Id == id)).OfType<SensorState>()
            .Select(s => (s.Raw.Id, s.Name)).ToList();
        if (sensors.Count == 0)
        {
            return;
        }
        DateTime to = DateTime.Now;
        int hours = _hours;
        IStorageFile? file = await _window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = "Sensor-Plus-" + to.ToString("yyyy-MM-dd-HHmm", CultureInfo.InvariantCulture) + ".csv",
            FileTypeChoices = [new FilePickerFileType("CSV") { Patterns = ["*.csv"] }],
        });
        if (file?.TryGetLocalPath() is not { } path)
        {
            return;
        }
        try
        {
            HistoryStore store = _window.Keeper.History;
            await Task.Run(() => File.WriteAllText(path, store.Export(sensors, to.AddHours(-hours), to, CultureInfo.CurrentCulture), new UTF8Encoding(true)));
            _outcome.Text = L.T("Salvato: ", "Saved: ") + path;
            _outcome.Foreground = Look.Good;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _outcome.Text = e.Message;
            _outcome.Foreground = Look.Bad;
        }
        ToolTip.SetTip(_outcome, _outcome.Text);
        _outcome.IsVisible = true;
    }
}

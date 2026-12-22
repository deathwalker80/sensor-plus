using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using SensorPlus.Core;

namespace SensorPlus.UI;

/// <summary>Sensor Plus and AIDA64 side by side, on the same PC at the same time.</summary>
internal sealed class AccuracyPage : IPage
{
    private const string Columns = "26,3*,3*,90,90,90,110";
    private readonly MainWindow _window;
    private readonly Comparison _comparison = new();
    private readonly StackPanel _table = new();
    private readonly TextBlock _state = Look.Text("", null, true);
    private readonly ProgressBar _progress = new() { Maximum = Comparison.Enough, Height = 5, MinHeight = 5, IsVisible = false };
    private readonly Border _how;
    private readonly Border _card;
    private readonly Button _again;
    private DateTime _shown;

    /// <summary>For the preview tool: what AIDA64 would say.</summary>
    internal static Func<string?> Source { get; set; } = Aida.Text;

    public Control View { get; }

    public AccuracyPage(MainWindow window)
    {
        _window = window;
        _again = Look.Button(L.T("Ricomincia", "Start again"), () =>
        {
            _comparison.Clear();
            _table.Children.Clear();
            _shown = default;
        }, "chip");
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 14 };
        head.Children.Add(Look.Column(4, Look.Text(L.T("Confronto con AIDA64", "Comparison with AIDA64"), "h2"), _state));
        head.Children.Add(_again.At(1));
        _how = Look.Card(Look.Column(6,
            Look.Text(L.T("Per confrontare, AIDA64 deve condividere i suoi valori", "To compare, AIDA64 has to share its values"), "h2"),
            Look.Text(L.T("In AIDA64: File, Preferenze, Monitoraggio hardware, Applicazioni esterne, attiva la memoria condivisa. Poi scegli lì sotto quali sensori condividere: più sono, più ne confronto.",
                "In AIDA64: File, Preferences, Hardware Monitoring, External Applications, enable shared memory. Then choose which sensors to share: the more they are, the more are compared."), "dim", true),
            Look.Text(L.T("I due programmi leggono gli stessi chip in momenti diversi, e AIDA64 arrotonda: per questo il confronto usa la media di molte letture.",
                "The two programs read the same chips at different moments, and AIDA64 rounds: that is why the comparison uses the average of many readings."), "dim", true)));
        var titles = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns), Margin = new Thickness(12, 0, 12, 6) };
        string[] names = ["", "Sensor Plus", "AIDA64", "Sensor Plus", "AIDA64", L.T("Differenza", "Difference"), ""];
        for (int i = 1; i < names.Length; i++)
        {
            TextBlock t = Look.Text(names[i], "dim");
            t.FontSize = 12;
            t.HorizontalAlignment = i < 3 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            titles.Children.Add(t.At(i));
        }
        var list = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        list.Children.Add(titles);
        list.Children.Add(new ScrollViewer { Content = _table, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }.At(0, 1));
        _card = new Border { Classes = { "card" }, Padding = new Thickness(6, 12, 6, 6), Child = list };
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 12, Margin = new Thickness(16) };
        root.Children.Add(Look.Card(Look.Column(10, head, _progress)));
        root.Children.Add(_how.At(0, 1));
        root.Children.Add(_card.At(0, 2));
        View = root;
        _card.IsVisible = false;
    }

    public void Display(Snapshot s)
    {
        string? text = Source();
        List<AidaValue> theirs = text == null ? [] : Aida.Parse(text);
        bool there = theirs.Count > 0;
        _how.IsVisible = !there;
        _again.IsVisible = _progress.IsVisible = _card.IsVisible = there;
        if (!there)
        {
            _comparison.Clear();
            _state.Text = L.T("AIDA64 è chiuso, o non condivide i valori.", "AIDA64 is closed, or does not share its values.");
            _state.Foreground = Look.Dim;
            return;
        }
        _comparison.Add(s.Sensors, theirs);
        _progress.Value = _comparison.Samples;
        _progress.IsVisible = _comparison.Samples < Comparison.Enough;
        _state.Foreground = Look.Ink;
        if (_comparison.Samples < Comparison.Enough)
        {
            _state.Text = L.T($"Raccolgo le letture: {_comparison.Samples} di {Comparison.Enough}.", $"Collecting readings: {_comparison.Samples} of {Comparison.Enough}.");
            return;
        }
        // not at every reading: who is about to press a button must find it still
        if (DateTime.Now - _shown < TimeSpan.FromSeconds(5))
        {
            return;
        }
        _shown = DateTime.Now;
        List<Pair> pairs = _comparison.Pairs();
        int good = pairs.Count(p => p.Agree);
        _state.Text = L.T($"{good} sensori su {pairs.Count} coincidono. Media di {Math.Min(120, _comparison.Samples)} letture.",
            $"{good} sensors of {pairs.Count} agree. Average of {Math.Min(120, _comparison.Samples)} readings.");
        _table.Children.Clear();
        SensorKind? kind = null;
        foreach (Pair p in pairs)
        {
            if (p.Kind != kind)
            {
                kind = p.Kind;
                TextBlock t = Look.Text(Look.Kind(p.Kind), "h2");
                t.Foreground = Look.Accent;
                t.Margin = new Thickness(12, 10, 12, 5);
                _table.Children.Add(t);
            }
            _table.Children.Add(Line(p));
        }
    }

    private Grid Line(Pair p)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns), MinHeight = 34, Margin = new Thickness(12, 0) };
        g.Children.Add(new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(5), Background = p.Agree ? Look.Good : p.Sure ? Look.Warn : Look.Edge });
        string sign = p.Gap > 0 ? "+" : "";
        string gap = sign + Look.Number(p.Gap, p.Kind, p.Unit);
        string[] cells = [p.Name, p.Theirs + (p.Sure ? "" : L.T("  (probabile)", "  (probably)")), Look.Number(p.Mine, p.Kind, p.Unit), Look.Number(p.Other, p.Kind, p.Unit), gap];
        for (int i = 0; i < cells.Length; i++)
        {
            TextBlock t = Look.Text(cells[i], i is 1 or 3 ? "dim" : null);
            t.HorizontalAlignment = i < 2 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            t.Margin = new Thickness(0, 0, i < 2 ? 10 : 0, 0);
            if (i < 2)
            {
                ToolTip.SetTip(t, cells[i]);
            }
            g.Children.Add(t.At(i + 1));
        }
        if (p.Correctable)
        {
            Button fix = Look.Button(L.T("Allinea", "Align"), () =>
            {
                _window.Engine.Change(s =>
                {
                    if (s.Sensors.TryGetValue(p.Id, out SensorConfig? c))
                    {
                        c.Offset = Math.Round(c.Offset + p.Gap, p.Kind == SensorKind.Voltage ? 3 : 1);
                    }
                });
                _comparison.Clear();
                _shown = default;
            }, "chip");
            ToolTip.SetTip(fix, L.T("Mette la differenza nella correzione del sensore. Si toglie dalla pagina Sensori.", "Puts the difference in the correction of the sensor. It is taken away in the Sensors page."));
            fix.HorizontalAlignment = HorizontalAlignment.Right;
            g.Children.Add(fix.At(6));
        }
        return g;
    }
}

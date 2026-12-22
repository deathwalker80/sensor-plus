using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using SensorPlus.Core;

namespace SensorPlus.UI;

internal sealed class SettingsPage : IPage
{
    private readonly MainWindow _window;
    private readonly Settings _settings;
    private readonly TextBlock _importOutcome = Look.Text("", "dim", true);
    private readonly StackPanel _importChoice = new() { Spacing = 8, IsVisible = false };
    private readonly TextBlock _reportOutcome = Look.Text("", "dim", true);
    private readonly TextBlock _startOutcome = Look.Text("", null, true);
    private readonly TextBlock _updateOutcome = Look.Text("", "dim", true);

    public Control View { get; }

    /// <summary>Set by the preview tool, where Windows cannot be asked.</summary>
    internal static bool Preview { get; set; }

    private readonly TextBlock _driverText = Look.Text("", null, true);
    private readonly StackPanel _driverMissing;

    public SettingsPage(MainWindow window, Settings settings)
    {
        _window = window;
        _settings = settings;
        _startOutcome.Foreground = Look.Bad;
        _startOutcome.IsVisible = false;
        _importOutcome.IsVisible = false;
        _reportOutcome.IsVisible = false;

        _driverMissing = Look.Column(10,
            Look.Text(L.T("Lo scarica winget, in una finestra che vedi. Appena il driver risponde i sensori compaiono da soli.",
                "winget downloads it, in a window you can see. The sensors appear by themselves as soon as the driver answers."), "dim", true),
            Look.Buttons(Look.Button(L.T("Installa PawnIO", "Install PawnIO"), WindowsTools.InstallDriver, "primary")));
        _driverText.Text = L.T("Controllo in corso...", "Checking...");
        _driverMissing.IsVisible = false;
        StackPanel driverCard = Look.Column(10, Look.Text("Driver", "h2"), _driverText, _driverMissing);

        StackPanel importCard = Look.Column(10, Look.Text(L.T("Importa da SpeedFan", "Import from SpeedFan"), "h2"),
            Look.Text(L.T("Riprende nomi, sensori nascosti e correzioni di dischi e scheda NVIDIA. I numeri già in uso cambiano solo se lo confermi. Le soglie si importano solo se diverse da 40 e 50, i valori di fabbrica di SpeedFan.",
                "Takes names, hidden sensors and offsets of disks and NVIDIA card. Numbers in use change only if you confirm. Thresholds are imported only if different from 40 and 50, SpeedFan's factory values."), "dim", true),
            Look.Buttons(Look.Button(L.T("Importa", "Import"), ImportDefault, "primary"),
                Look.Button(L.T("Scegli il file", "Choose the file"), ImportChosen)),
            _importOutcome, _importChoice);

        var interval = new ComboBox { Width = 130, HorizontalAlignment = HorizontalAlignment.Left };
        for (int i = Settings.MinInterval; i <= Settings.MaxInterval; i++)
        {
            interval.Items.Add(i.ToString(CultureInfo.InvariantCulture) + (i == 1 ? L.T(" secondo", " second") : L.T(" secondi", " seconds")));
        }
        interval.SelectedIndex = settings.IntervalSeconds - Settings.MinInterval;
        interval.SelectionChanged += (_, _) => _window.Engine.Change(s => s.IntervalSeconds = interval.SelectedIndex + Settings.MinInterval);
        var every = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
        every.Children.Add(Look.Text(L.T("Leggi i sensori ogni", "Read the sensors every")));
        every.Children.Add(interval.At(1));

        StackPanel readCard = Look.Column(8, Look.Text(L.T("Lettura", "Reading"), "h2"), every,
            Look.Check(L.T("Leggi anche i moduli RAM (dal prossimo avvio)", "Read the RAM modules too (from the next start)"),
                settings.RamModules, on => _window.Engine.Change(s => s.RamModules = on)),
            Look.Text(L.T("Usano lo stesso collegamento dei programmi per le luci RGB: se qualcosa si comporta male, togli la spunta.",
                "They share a bus with the programs for RGB lights: if something misbehaves, clear the box."), "dim", true));

        bool starts = !Preview && WindowsTools.StartsWithWindows();
        CheckBox start = null!;
        bool reverting = false;
        start = Look.Check(L.T("Avvia con Windows, già ridotto vicino all'orologio", "Start with Windows, already near the clock"), starts, on =>
        {
            if (reverting)
            {
                return;
            }
            string? error = WindowsTools.SetStartWithWindows(on);
            _startOutcome.Text = error ?? "";
            _startOutcome.IsVisible = error != null;
            if (error != null)
            {
                reverting = true;
                start.IsChecked = !on;
                reverting = false;
            }
        });
        StackPanel windowCard = Look.Column(4, Look.Text(L.T("Avvio e finestra", "Start and window"), "h2"), start, _startOutcome,
            Look.Check(L.T("Apri sempre ridotto vicino all'orologio", "Always open near the clock"), settings.StartHidden, on => _window.Engine.Change(s => s.StartHidden = on)),
            Look.Check(L.T("La X riduce vicino all'orologio invece di uscire", "The X hides near the clock instead of exiting"),
                settings.CloseToTray, on => _window.Engine.Change(s => s.CloseToTray = on)));

        var days = new ComboBox { Width = 130, HorizontalAlignment = HorizontalAlignment.Left };
        int[] choices = [0, 7, 30, 90, 365];
        foreach (int d in choices)
        {
            days.Items.Add(d == 0 ? L.T("mai", "never") : d + L.T(" giorni", " days"));
        }
        days.SelectedIndex = Math.Max(0, Array.FindIndex(choices, d => d >= settings.HistoryDays));
        days.SelectionChanged += (_, _) => _window.Engine.Change(s => s.HistoryDays = choices[days.SelectedIndex]);
        var keep = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
        keep.Children.Add(Look.Text(L.T("Conserva lo storico per", "Keep the history for")));
        keep.Children.Add(days.At(1));
        StackPanel alarmCard = Look.Column(4, Look.Text(L.T("Allarmi e storico", "Alarms and history"), "h2"),
            Look.Check(L.T("Mostra una finestrella quando scatta un allarme", "Show a small window when an alarm begins"),
                settings.AlarmWindow, on => _window.Engine.Change(s => s.AlarmWindow = on)),
            Look.Check(L.T("Con un suono", "With a sound"), settings.AlarmSound, on => _window.Engine.Change(s => s.AlarmSound = on)),
            keep);

        StackPanel reportCard = Look.Column(10, Look.Text(L.T("Diagnostica", "Diagnostics"), "h2"),
            Look.Text(L.T("Il rapporto completo dell'hardware contiene i numeri di serie: resta sul PC, non pubblicarlo.",
                "The full hardware report holds serial numbers: it stays on the PC, do not publish it."), "dim", true),
            Look.Buttons(Look.Button(L.T("Salva il rapporto", "Save the report"), SaveReport),
                Look.Button(L.T("Apri la cartella dei dati", "Open the data folder"), () =>
                {
                    Directory.CreateDirectory(Settings.DefaultFolder);
                    WindowsTools.OpenFolder(Settings.DefaultFolder);
                })),
            _reportOutcome);

        _updateOutcome.IsVisible = false;
        StackPanel updateCard = Look.Column(8, Look.Text(L.T("Aggiornamenti", "Updates"), "h2"),
            Look.Check(L.T("Controlla una volta al giorno se c'è una versione nuova", "Check once a day for a newer version"),
                settings.CheckUpdates, on => _window.Engine.Change(s => s.CheckUpdates = on)),
            Look.Text(L.T("Chiede a GitHub qual è l'ultima versione. Si installa solo se premi Aggiorna.",
                "It asks GitHub which version is the latest. It is installed only if you press Update."), "dim", true),
            Look.Buttons(Look.Button(L.T("Controlla adesso", "Check now"), () => _window.Updater.Check(true))),
            _updateOutcome);
        void Told()
        {
            if (_window.Updater.Found == null && _window.Updater.Message.Length > 0)
            {
                Outcome(_updateOutcome, _window.Updater.Message, !_window.Updater.Problem);
            }
            else
            {
                _updateOutcome.IsVisible = false;
            }
        }
        _window.Updater.Changed += Told;

        var left = Look.Column(12, Look.Card(driverCard), Look.Card(importCard), Look.Card(alarmCard), Look.Card(reportCard));
        var right = Look.Column(12, Look.Card(readCard), Look.Card(windowCard), Look.Card(updateCard));
        if (settings.LoadProblem is { } problem)
        {
            TextBlock t = Look.Text(L.T("Le impostazioni salvate non si leggevano: ne resta una copia in settings.json.bad. ",
                "The saved settings could not be read: a copy is kept in settings.json.bad. ") + problem, null, true);
            t.Foreground = Look.Warn;
            right.Children.Add(Look.Card(t));
        }
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 12, Margin = new Thickness(16) };
        g.Children.Add(left);
        g.Children.Add(right.At(1));
        View = new ScrollViewer { Content = g, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    private void ImportDefault()
    {
        if (File.Exists(SpeedFanImport.DefaultFile))
        {
            Import(SpeedFanImport.DefaultFile);
        }
        else
        {
            Outcome(_importOutcome, L.T("SpeedFan non è nella cartella solita: scegli il file speedfansens.cfg.",
                "SpeedFan is not in the usual folder: choose the speedfansens.cfg file."), false);
        }
    }

    private async void ImportChosen()
    {
        IReadOnlyList<IStorageFile> files = await _window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "speedfansens.cfg",
            FileTypeFilter = [new FilePickerFileType("speedfansens.cfg") { Patterns = ["*.cfg"] }],
        });
        if (files.Count == 1 && files[0].TryGetLocalPath() is { } path)
        {
            Import(path);
        }
    }

    internal void Import(string path)
    {
        try
        {
            IReadOnlyList<Reading> readings = _window.Engine.LastReadings;
            if (readings.Count == 0)
            {
                Outcome(_importOutcome, L.T("Aspetta che i sensori siano letti, poi riprova.", "Wait until the sensors are read, then try again."), false);
                return;
            }
            SpeedFanImport.Result r = SpeedFanImport.Match(SpeedFanImport.Parse(path), readings);
            if (r.Lines.Count == 0)
            {
                Outcome(_importOutcome, L.T("In questo file non ci sono sensori di SpeedFan.", "There are no SpeedFan sensors in this file."), false);
                return;
            }
            IReadOnlyList<(Reading Sensor, int Now, int? After)> moves = SpeedFanImport.Moves(r, _settings, readings);
            if (moves.Count > 0)
            {
                AskNumbers(r, readings, moves);
                return;
            }
            Finish(r, readings, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Outcome(_importOutcome, e.Message, false);
        }
    }

    /// <summary>A skin points to a number: before moving numbers in use, the user sees which and decides.</summary>
    private void AskNumbers(SpeedFanImport.Result r, IReadOnlyList<Reading> readings, IReadOnlyList<(Reading Sensor, int Now, int? After)> moves)
    {
        const int shown = 6;
        string list = string.Join("\n", moves.Take(shown).Select(m => Name(m.Sensor) + ": " + m.Now.ToString(CultureInfo.InvariantCulture)
            + " → " + (m.After?.ToString(CultureInfo.InvariantCulture) ?? L.T("nessuno", "none"))));
        if (moves.Count > shown)
        {
            list += "\n" + L.T($"e altri {moves.Count - shown}", $"and {moves.Count - shown} more");
        }
        Outcome(_importOutcome, L.T($"Coi numeri di SpeedFan cambiano {moves.Count} numeri già in uso, e le skin che li usano leggeranno altri sensori:",
            $"With SpeedFan's numbers {moves.Count} numbers already in use change, and skins using them will read other sensors:") + "\n" + list, false);
        _importChoice.Children.Clear();
        _importChoice.Children.Add(Look.Buttons(
            Look.Button(L.T("Solo i nomi, numeri fermi", "Names only, keep the numbers"), () => Finish(r, readings, false), "primary"),
            Look.Button(L.T("Nomi e numeri", "Names and numbers"), () => Finish(r, readings, true)),
            Look.Button(L.T("Annulla", "Cancel"), () =>
            {
                _importChoice.IsVisible = false;
                Outcome(_importOutcome, L.T("Importazione annullata: non è cambiato niente.", "Import cancelled: nothing changed."), true);
            })));
        _importChoice.IsVisible = true;
    }

    private string Name(Reading r) => _settings.Sensors[r.Id].Alias is { Length: > 0 } alias ? alias : Names.Default(r);

    internal void Finish(SpeedFanImport.Result r, IReadOnlyList<Reading> readings, bool numbers)
    {
        try
        {
            _importChoice.IsVisible = false;
            _window.Engine.Change(s => SpeedFanImport.Apply(r, s, readings, numbers));
            string text = L.T($"Importati {r.Matched} sensori su {r.Lines.Count}.", $"Imported {r.Matched} sensors out of {r.Lines.Count}.");
            foreach (SpeedFanImport.Line l in r.Lines)
            {
                text += "\n" + l.Entry.Name + " → " + (l.Match is { } m
                    ? m.Hardware + L.T(", numero ", ", number ")
                        + (_settings.Sensors[m.Id].Slot?.ToString(CultureInfo.InvariantCulture) ?? L.T("nessuno", "none"))
                    : L.T("non riconosciuto, da rinominare a mano", "not recognised, to be renamed by hand"));
            }
            Outcome(_importOutcome, text, r.Matched == r.Lines.Count);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Outcome(_importOutcome, e.Message, false);
        }
    }

    private async void SaveReport()
    {
        try
        {
            Outcome(_reportOutcome, L.T("Preparo il rapporto...", "Preparing the report..."), true);
            string file = Path.Combine(Settings.DefaultFolder, "report-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".txt");
            await Task.Run(() =>
            {
                Directory.CreateDirectory(Settings.DefaultFolder);
                File.WriteAllText(file, "Sensor Plus " + AppInfo.Version + Environment.NewLine + _window.Engine.Report());
            });
            Outcome(_reportOutcome, L.T("Salvato: ", "Saved: ") + file, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Outcome(_reportOutcome, e.Message, false);
        }
    }

    private static void Outcome(TextBlock t, string text, bool good)
    {
        t.Text = text;
        t.IsVisible = true;
        t.Classes.Remove("dim");
        t.Foreground = good ? Look.Good : Look.Warn;
    }

    public void Display(Snapshot s)
    {
        _driverText.Text = s.DriverReady
            ? L.T("PawnIO risponde.", "PawnIO answers.")
            : L.T("PawnIO non risponde: senza, CPU, scheda madre, ventole e tensioni non si leggono.",
                "PawnIO does not answer: without it CPU, motherboard, fans and voltages cannot be read.");
        _driverText.Foreground = s.DriverReady ? Look.Good : Look.Warn;
        _driverMissing.IsVisible = !s.DriverReady;
    }
}

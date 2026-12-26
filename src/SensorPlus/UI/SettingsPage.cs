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

    private readonly TextBlock _gameText = Look.Text("", null, true);
    private readonly TextBlock _weightText = Look.Text(L.T("Misura in corso...", "Measuring..."), null, true);
    private readonly TextBlock _parts = Look.Text("", "dim", true);
    private readonly Weight _weight = new();
    private long _weighed;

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

        StackPanel gameCard = GameCard();
        StackPanel weightCard = Look.Column(8, Look.Text(L.T("Consumo di Sensor Plus", "What Sensor Plus takes"), "h2"), _weightText, _parts,
            Look.Text(L.T("I componenti lenti a rispondere vengono letti meno spesso, i dischi uno alla volta ogni 20 secondi.",
                "Parts that are slow to answer are read less often, disks one at a time every 20 seconds."), "dim", true));
        var motion = new ComboBox { Width = 130, HorizontalAlignment = HorizontalAlignment.Left };
        motion.Items.Add(L.T("leggere", "light"));
        motion.Items.Add(L.T("fluide", "smooth"));
        motion.Items.Add(L.T("ferme", "still"));
        motion.SelectedIndex = (int)settings.Motion;
        motion.SelectionChanged += (_, _) =>
        {
            _window.Engine.Change(s => s.Motion = (Motion)motion.SelectedIndex);
            _window.Paced();
        };
        var moves = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
        moves.Children.Add(Look.Text(L.T("Animazioni del pannello", "Animations of the panel")));
        moves.Children.Add(motion.At(1));

        StackPanel readCard = Look.Column(8, Look.Text(L.T("Lettura", "Reading"), "h2"), every, moves,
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
        TextBlock copy = Look.Text(L.T("Usi la versione zip: Windows avvierà una copia in Programmi\\Sensor Plus Portable, che solo un amministratore può modificare.",
            "You use the zip: Windows will start a copy in Program Files\\Sensor Plus Portable, which only an administrator can change."), "dim", true);
        copy.IsVisible = !Preview && OperatingSystem.IsWindows() && !Places.Safe(Environment.ProcessPath!);
        StackPanel windowCard = Look.Column(4, Look.Text(L.T("Avvio e finestra", "Start and window"), "h2"), start, copy, _startOutcome,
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
            keep, RescueCard(settings));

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

        var left = Look.Column(12, Look.Card(driverCard), Look.Card(importCard), Look.Card(alarmCard), Look.Card(updateCard), Look.Card(reportCard));
        Border pcs = Look.Card(PcsCard.Make(_window, settings, Preview));
        pcs.IsVisible = settings.Web;
        var right = Look.Column(12, Look.Card(readCard), Look.Card(WebCard.Make(_window, settings, Preview, on => pcs.IsVisible = on)), pcs, Look.Card(gameCard), Look.Card(weightCard), Look.Card(windowCard));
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

    private StackPanel GameCard()
    {
        var seconds = new ComboBox { Width = 130, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (int i in Settings.GameChoices)
        {
            seconds.Items.Add(i.ToString(CultureInfo.InvariantCulture) + L.T(" secondi", " seconds"));
        }
        seconds.SelectedIndex = Math.Max(0, Array.IndexOf(Settings.GameChoices, _settings.GameSeconds));
        seconds.SelectionChanged += (_, _) => Paced(s => s.GameSeconds = Settings.GameChoices[seconds.SelectedIndex]);
        var every = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
        every.Children.Add(Look.Text(L.T("Durante il gioco leggi ogni", "While a game runs read every")));
        every.Children.Add(seconds.At(1));

        var programs = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        var add = new ComboBox { PlaceholderText = L.T("Aggiungi un programma aperto", "Add an open program"), HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 260 };
        void List()
        {
            programs.Children.Clear();
            foreach (string name in _settings.GamePrograms)
            {
                Button b = Look.Button(name + "   " + L.T("togli", "remove"), () =>
                {
                    Paced(s => s.GamePrograms.Remove(name));
                    List();
                }, "chip");
                programs.Children.Add(b);
            }
            programs.IsVisible = programs.Children.Count > 0;
        }
        add.DropDownOpened += (_, _) => add.ItemsSource = Games.Open().Where(n => !_settings.GamePrograms.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
        add.SelectionChanged += (_, _) =>
        {
            if (add.SelectedItem is string name)
            {
                Paced(s => s.GamePrograms.Add(name));
                List();
                Avalonia.Threading.Dispatcher.UIThread.Post(() => add.SelectedItem = null);
            }
        };
        List();
        StackPanel choices = Look.Column(6, every,
            Look.Check(L.T("Ferma animazioni e barre della musica", "Stop animations and music bars"), _settings.GameStill, on => Paced(s => s.GameStill = on)),
            Look.Check(L.T("Vale per ogni programma a schermo intero", "For every full-screen program"), _settings.GameFullScreen, on => Paced(s => s.GameFullScreen = on)),
            Look.Text(L.T("E per questi programmi, anche in finestra:", "And for these programs, in a window too:")), programs, add, _gameText,
            Look.Text(L.T("Intanto i dischi si leggono ogni 5 minuti e i moduli RAM ogni 2. Se un valore supera la soglia, le letture tornano normali per un minuto. Se le ventole le guida Sensor Plus, le temperature non aspettano mai più di 2 secondi.",
                "Meanwhile disks are read every 5 minutes and RAM modules every 2. If a value goes over its threshold, the readings are back to normal for a minute. If Sensor Plus drives the fans, temperatures never wait more than 2 seconds."), "dim", true));
        choices.IsEnabled = _settings.GameMode;
        choices.Opacity = _settings.GameMode ? 1 : .45;
        return Look.Column(6, Look.Text(L.T("Mentre giochi", "While you play"), "h2"),
            Look.Check(L.T("Rallenta le letture durante i giochi", "Slow the readings down while a game runs"), _settings.GameMode, on =>
            {
                Paced(s => s.GameMode = on);
                choices.IsEnabled = on;
                choices.Opacity = on ? 1 : .45;
                Playing();
            }), choices);
    }

    private void Paced(Action<Settings> change)
    {
        _window.Engine.Change(change);
        _window.Paced();
    }

    private void Playing()
    {
        string? game = _window.Games?.Running;
        _gameText.Text = !_settings.GameMode ? "" : game == null ? L.T("Adesso: nessun gioco, letture normali.", "Now: no game, usual readings.")
            : L.T($"Adesso: {game}, letture ogni {_window.Last?.Pause:0} secondi.", $"Now: {game}, readings every {_window.Last?.Pause:0} seconds.");
        _gameText.IsVisible = _settings.GameMode;
        _gameText.Foreground = game == null ? Look.Dim : Look.Good;
    }

    private void Weigh()
    {
        if (Environment.TickCount64 - _weighed < 4500 && _weighed != 0)
        {
            return;
        }
        _weighed = Environment.TickCount64;
        if (Preview)
        {
            Show(.011, 118 << 20, [new("AMD Ryzen 9 9900X", 11, 1), new("NVIDIA GeForce RTX 4090", 6, 1), new("Kingston Fury", 140, 10)]);
        }
        else if (_weight.Look() is { } w)
        {
            Show(w.Core, w.Memory, _window.Engine.Costs);
        }

        void Show(double core, long memory, IReadOnlyList<PartCost> costs)
        {
            string N(double v, string f) => v.ToString(f, CultureInfo.InvariantCulture);
            _weightText.Text = L.T($"Processore: {N(core * 100 / Environment.ProcessorCount, "0.00")}% del PC ({N(core * 100, "0.0")}% di un core). Memoria: {memory >> 20} MB.",
                $"Processor: {N(core * 100 / Environment.ProcessorCount, "0.00")}% of the PC ({N(core * 100, "0.0")}% of one core). Memory: {memory >> 20} MB.");
            _parts.Text = string.Join("\n", costs.OrderByDescending(c => c.Milliseconds / c.Every).Take(4)
                .Select(c => c.Name + ": " + N(c.Milliseconds, "0.0") + L.T(" ms ogni ", " ms every ") + N(c.Every, "0.#") + " s"));
            _parts.IsVisible = costs.Count > 0;
        }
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

    private readonly TextBlock _pump = Look.Text("", "dim", true);

    private Control RescueCard(Settings settings)
    {
        var at = new ComboBox { Width = 130, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (int t in Rescue.Limits)
        {
            at.Items.Add(t + "°C");
        }
        at.SelectedIndex = Math.Max(0, Array.FindLastIndex(Rescue.Limits, t => t <= settings.RescueAt));
        at.SelectionChanged += (_, _) => _window.Engine.Change(s => s.RescueAt = Rescue.Limits[at.SelectedIndex]);
        var over = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
        over.Children.Add(Look.Text(L.T("e la CPU supera", "and the CPU goes over")));
        over.Children.Add(at.At(1));
        return Look.Column(4,
            Look.Check(L.T("Spegni il PC se la pompa del liquido si ferma", "Turn the PC off if the liquid cooling pump stops"), settings.Rescue, on => _window.Engine.Change(s => s.Rescue = on)),
            over, _pump);
    }

    public void Display(Snapshot s)
    {
        string? pump = s.Sensors.FirstOrDefault(x => Rescue.IsPump(x) && x.Max >= 800)?.Name;
        _pump.Text = pump == null
            ? L.T("Nessuna pompa che gira fra le ventole lette: non può scattare.", "No turning pump among the fans that are read: it cannot act.")
            : L.T($"Sorveglia {pump}. Avvisa per 60 secondi, con un pulsante per annullare, poi chiude tutto anche senza salvare.",
                $"It watches {pump}. It warns for 60 seconds, with a button to stop it, then closes everything, saved or not.");
        Playing();
        Weigh();
        _driverText.Text = s.DriverReady
            ? L.T("PawnIO risponde.", "PawnIO answers.")
            : L.T("PawnIO non risponde: senza, CPU, scheda madre, ventole e tensioni non si leggono.",
                "PawnIO does not answer: without it CPU, motherboard, fans and voltages cannot be read.");
        _driverText.Foreground = s.DriverReady ? Look.Good : Look.Warn;
        _driverMissing.IsVisible = !s.DriverReady;
    }
}

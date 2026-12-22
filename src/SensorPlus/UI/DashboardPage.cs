using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SensorPlus.Core;

namespace SensorPlus.UI;

/// <summary>Puts the Rainmeter dashboard on a monitor, and takes it away again.</summary>
internal sealed class DashboardPage : IPage
{
    private readonly MainWindow _window;
    private readonly TextBlock _outcome = Look.Text("", null, true);
    private readonly Border _form;
    private readonly ComboBox _monitor = new();
    private readonly Button _back;
    private DashboardChoice? _choice;
    private string _signature = "";

    public Control View { get; }

    public DashboardPage(MainWindow window)
    {
        _window = window;
        _outcome.IsVisible = false;
        var picture = new Image { Source = new Bitmap(AssetLoader.Open(new Uri("avares://Sensor-Plus/Assets/dashboard.png"))), Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapInterpolationMode(picture, BitmapInterpolationMode.HighQuality);
        var frame = new Border { CornerRadius = new CornerRadius(8), BorderBrush = Look.Edge, BorderThickness = new Thickness(1), ClipToBounds = true, Child = picture, HorizontalAlignment = HorizontalAlignment.Left };
        picture.MaxHeight = 236;
        _form = new Border();
        _back = Look.Button(L.T("Torna alla disposizione di prima", "Go back to the layout of before"), Back);
        StackPanel column = Look.Column(12, frame,
            Look.Card(Look.Column(12,
                Look.Column(4, Look.Text(L.T("Plancia per Rainmeter", "Dashboard for Rainmeter"), "h2"),
                    Look.Text(L.T("Occupa 1920x480 punti. È nata per gli schermi larghi e bassi; sugli altri si appoggia in basso. La disposizione di adesso viene salvata, e si chiudono solo le skin che finirebbero sotto la plancia.",
                        "It takes 1920x480 points. It was made for wide and low screens; on the others it sits at the bottom. The layout of now is saved, and only the skins that would end up under the dashboard are closed."), "dim", true)),
                _form,
                Look.Buttons(Look.Button(L.T("Installa la plancia", "Install the dashboard"), Install, "primary"), _back),
                _outcome)));
        View = new ScrollViewer { Content = new Border { Padding = new Thickness(16), Child = column }, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _back.IsVisible = false;
    }

    public void Display(Snapshot s)
    {
        string? saved = _window.Engine.Ask(x => x.DashboardBefore);
        _back.IsVisible = saved != null && (!OperatingSystem.IsWindows() || WindowsTools.LayoutExists(saved));
        // built once the sensors are there, and again only if they change: never under who is choosing or typing
        string signature = string.Join('\n', s.Sensors.Where(x => x.Raw.Kind is SensorKind.Temperature or SensorKind.Fan && x.Value.HasValue).Select(x => x.Raw.Id + x.Name));
        if (s.Sensors.Count == 0 || (signature != _signature && _signature.Length > 0 && _form.IsKeyboardFocusWithin) || signature == _signature)
        {
            return;
        }
        _signature = signature;
        DashboardChoice? before = _choice ?? _window.Engine.Ask(x => x.Dashboard);
        if (before == null && OperatingSystem.IsWindows())
        {
            before = new DashboardChoice { CpuTemperature = WindowsTools.DashboardCpuSensor() };
        }
        DashboardChoice c = _choice = DashboardChoice.For(s.Sensors, before, L.English);

        ComboBox Pick(SensorKind kind, HardwareClass? only, string? now, Action<string?> done)
        {
            var box = new ComboBox { MaxDropDownHeight = 280 };
            List<SensorState> list = s.Sensors.Where(x => x.Raw.Kind == kind && x.Value.HasValue && !x.Config.Hidden && (only == null || x.Raw.Class == only
                || (only == HardwareClass.Cpu && x.Raw.Class == HardwareClass.Motherboard))).ToList();
            box.Items.Add(new ComboBoxItem { Content = L.T("Nessuno", "None") });
            foreach (SensorState x in list)
            {
                box.Items.Add(new ComboBoxItem { Content = x.Name + "  (" + Look.Short(x) + ")", Tag = x.Raw.Id });
            }
            box.SelectedIndex = list.FindIndex(x => x.Raw.Id == now) + 1;
            box.SelectionChanged += (_, _) => done((box.SelectedItem as ComboBoxItem)?.Tag as string);
            return box;
        }
        TextBox Name(string? now, Action<string> done)
        {
            var box = new TextBox { Text = now, MaxLength = 18 };
            box.TextChanged += (_, _) => done(box.Text ?? "");
            return box;
        }
        Screens();
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 12, RowSpacing = 10 };
        g.Children.Add(Labelled(L.T("Temperatura della CPU", "CPU temperature"), Pick(SensorKind.Temperature, HardwareClass.Cpu, c.CpuTemperature, v => c.CpuTemperature = v)));
        g.Children.Add(Labelled(L.T("Temperatura della scheda video", "Graphics card temperature"), Pick(SensorKind.Temperature, HardwareClass.Gpu, c.GpuTemperature, v => c.GpuTemperature = v)).At(1));
        g.Children.Add(Labelled(L.T("Monitor", "Monitor"), _monitor).At(2));
        g.Children.Add(Pair(L.T("Prima ventola e nome da mostrare", "First fan and name to show"), Pick(SensorKind.Fan, null, c.Fan1, v => c.Fan1 = v), Name(c.Fan1Name, v => c.Fan1Name = v)).At(0, 1));
        g.Children.Add(Pair(L.T("Seconda ventola e nome da mostrare", "Second fan and name to show"), Pick(SensorKind.Fan, null, c.Fan2, v => c.Fan2 = v), Name(c.Fan2Name, v => c.Fan2Name = v)).At(1, 1));
        _form.Child = g;
    }

    private static StackPanel Labelled(string label, Control c)
    {
        TextBlock t = Look.Text(label, "dim", true);
        t.FontSize = 12;
        return Look.Column(3, t, c);
    }

    private static StackPanel Pair(string label, Control a, Control b) => Labelled(label, Look.Column(6, a, b));

    private void Screens()
    {
        (_monitor.Parent as Panel)?.Children.Remove(_monitor);
        object? before = (_monitor.SelectedItem as ComboBoxItem)?.Tag;
        _monitor.Items.Clear();
        int best = -1;
        foreach (Avalonia.Platform.Screen x in _window.Screens.All)
        {
            PixelRect r = x.Bounds;
            _monitor.Items.Add(new ComboBoxItem
            {
                Content = $"{r.Width}x{r.Height}" + (x.IsPrimary ? L.T(" (principale)", " (main)") : ""),
                Tag = x,
                IsEnabled = r.Width >= Dashboard.Width && r.Height >= Dashboard.Height,
            });
            if (r.Width >= Dashboard.Width && r.Height >= Dashboard.Height && (best < 0 || r.Height == Dashboard.Height || Equals(before, x)))
            {
                best = _monitor.Items.Count - 1;
            }
        }
        _monitor.SelectedIndex = best;
    }

    private void Install()
    {
        if (_window.Last is not { } last || _choice is not { } c)
        {
            return;
        }
        try
        {
            if (_monitor.SelectedItem is not ComboBoxItem { Tag: Avalonia.Platform.Screen screen })
            {
                throw new InvalidOperationException(L.T("Serve un monitor di almeno 1920x480 punti.", "A monitor of at least 1920x480 points is needed."));
            }
            // in the middle; at the bottom, over the taskbar, if the screen is taller
            int left = screen.Bounds.X + (screen.Bounds.Width - Dashboard.Width) / 2;
            int top = screen.Bounds.Height == Dashboard.Height ? screen.Bounds.Y : screen.WorkingArea.Bottom - Dashboard.Height;
            using Stream models = WindowsTools.DashboardModels();
            Dictionary<string, byte[]> files = Dashboard.Files(models, last.Sensors, c, L.English);
            (string? saved, IReadOnlyList<string> closed, bool loaded) = WindowsTools.InstallDashboard(files, left, top, L.English,
                _window.Screens.All.OrderByDescending(x => x.IsPrimary).Select(x => new Area(x.Bounds.X, x.Bounds.Y, x.Bounds.Width, x.Bounds.Height)).ToList());
            _window.Engine.Change(s =>
            {
                s.Dashboard = c;
                s.DashboardBefore = saved ?? s.DashboardBefore;
                s.PluginBlock = true;
            });
            string text = loaded ? L.T("Plancia installata e caricata.", "Dashboard installed and loaded.")
                : L.T("Plancia installata. Rainmeter è chiuso: aprilo, poi tasto destro sulla sua icona, Layout, Sensor Plus.",
                    "Dashboard installed. Rainmeter is closed: open it, then right click on its icon, Layouts, Sensor Plus.");
            if (saved != null)
            {
                text += L.T($" La disposizione di prima è salvata come \"{saved}\".", $" The layout of before is saved as \"{saved}\".");
            }
            if (closed.Count > 0)
            {
                text += L.T(" Skin chiuse: ", " Skins closed: ") + string.Join(", ", closed) + ".";
            }
            Tell(text, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or System.ComponentModel.Win32Exception)
        {
            Tell(e.Message, false);
        }
    }

    private void Back()
    {
        try
        {
            string name = _window.Engine.Ask(s => s.DashboardBefore)!;
            Tell(WindowsTools.LoadLayout(name)
                ? L.T($"Caricata la disposizione \"{name}\".", $"Layout \"{name}\" loaded.")
                : L.T($"Rainmeter è chiuso: aprilo, poi tasto destro sulla sua icona, Layout, {name}.", $"Rainmeter is closed: open it, then right click on its icon, Layouts, {name}."), true);
        }
        catch (System.ComponentModel.Win32Exception e)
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

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SensorPlus;
using SensorPlus.Core;
using SensorPlus.Demo;
using SensorPlus.UI;

// Shots FOLDER [speedfansens.cfg]: every page at the size and scale of common screens, plus a check for cut texts.
string dir = Path.GetFullPath(args[0]);
if (args.Length >= 3 && args[0] == "--web")
{
    // the page with invented values, until Enter: --web PORT good|bad [other PCs, name=address]
    string web = Path.Combine(Path.GetTempPath(), "sp-web-" + args[2]);
    if (Directory.Exists(web))
    {
        Directory.Delete(web, true);
    }
    Past(web);
    var values = new DemoSource { Healthy = args[2] == "good", UsbDisk = args[2] == "good" };
    var demo = new Engine(values, new Settings { Web = true, WebPort = int.Parse(args[1]), IntervalSeconds = 1,
        WebPcs = args.Skip(3).Select(a => a.Split('=')).Select(a => new OtherPc { Name = a[0], Address = a[1] }).ToList(),
        WebPassword = args[2] == "locked" ? WebGate.Keep("x") : null }, Path.Combine(web, "settings.json"));
    var watch = new Keeper(demo, web);
    using var monitor = new WebMonitor(demo, watch.History, () => watch.Active, AppInfo.Version)
    {
        Pc = args[2] == "good" ? "DEATHCODING" : "PORTATILE",
        On = () => args[2] == "good" ? new TimeSpan(5, 12, 0) : new TimeSpan(1, 3, 40, 0),
        Windows = "Windows 11, 26100",
        Memory = () => new HealthMemory(21.4 * (1L << 30), 63.1 * (1L << 30), 33.9),
    };
    monitor.Follow();
    Console.WriteLine(monitor.Problem ?? "ready");
    demo.Start();
    Thread.Sleep(8000);
    values.PumpStopped = args[2] == "bad";
    Console.ReadLine();
    return 0;
}
Directory.CreateDirectory(dir);
AppBuilder.Configure<App>().UseSkia().WithInterFont()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
SettingsPage.Preview = true;
HistoryPage.AtOnce = true;
DashboardPage.Preview = true;
PcsCard.Pretend = p => new PcState(p.Address, p.Name ?? "", p.Name == "PORTATILE" ? PcAnswer.Ok : p.Name == null ? PcAnswer.Password : PcAnswer.Lost, new PcHealth { State = "good" }, null, null);
string? aida = null;
AccuracyPage.Source = () => aida;
// a Rainmeter that does not exist, with a few skins
string rain = Path.Combine(Path.GetTempPath(), "sp-shots-rainmeter");
if (Directory.Exists(rain))
{
    Directory.Delete(rain, true);
}
foreach (string f in new[] { @"illustro\Clock\Clock.ini", @"illustro\Disk\1 Disk.ini", @"illustro\Disk\2 Disks.ini", @"illustro\System\System.ini", @"illustro\Network\Network.ini", @"SysDash\Dash\Dash.ini", @"SysDash\GPU\gputemp.ini", @"Ageo\Date\Date.ini" })
{
    string at = Path.Combine(rain, "Skins", f.Replace('\\', Path.DirectorySeparatorChar));
    Directory.CreateDirectory(Path.GetDirectoryName(at)!);
    File.WriteAllText(at, "[Rainmeter]\n");
}
Directory.CreateDirectory(Path.Combine(rain, "Layouts", "Prima di Sensor Plus"));
File.WriteAllText(Path.Combine(rain, "Rainmeter.ini"), "[Rainmeter]\n[SysDash\\Dash]\nActive=1\nAlwaysOnTop=-2\n[Ageo\\Date]\nActive=1\nAlphaValue=200\n[illustro\\Disk]\nActive=2\n");
File.Copy(Path.Combine(rain, "Rainmeter.ini"), Path.Combine(rain, "Layouts", "Prima di Sensor Plus", "Rainmeter.ini"));
RainmeterManager.Pretend = rain;

// room of the window in points: screen / scale, minus taskbar (48) and title bar (32)
(string name, int w, int h)[] screens =
[
    ("1920x1080-100", 1180, 760),
    ("1920x1080-150", 1280, 640),
    ("1920x1080-175", 1097, 537),
    ("1366x768-100", 1366, 688),
    ("2560x1440-125", 1180, 760),
];
int cut = 0;
foreach ((string name, int w, int h) in screens)
{
    foreach (bool english in new[] { false, true })
    {
        L.English = english;
        string file = Path.Combine(Path.GetTempPath(), "sp-" + Guid.NewGuid().ToString("N") + ".json");
        var settings = new Settings
        {
            WebPcs =
            [
                new OtherPc { Address = "192.168.2.15:8085", Name = "PORTATILE" },
                new OtherPc { Address = "192.168.2.21:8085", Name = "BATTAGLIA" },
                new OtherPc { Address = "192.168.2.30:8085" },
            ],
        };
        var source = new DemoSource { UsbDisk = true };
        var engine = new Engine(source, settings, file);
        var updater = new Updater(settings);
        string past = Path.Combine(Path.GetTempPath(), "sp-" + Guid.NewGuid().ToString("N"));
        Past(past);
        var keeper = new Keeper(engine, past);
        var window = new MainWindow(engine, settings, updater, keeper, true) { Width = w, Height = h, MinHeight = 400 };
        window.Show();
        void Turn(int n)
        {
            for (int i = 0; i < n; i++)
            {
                Snapshot s = engine.Tick();
                window.Display(s with { SpeedFan = BlockState.Publishing, Plugin = BlockState.Publishing });
            }
            Dispatcher.UIThread.RunJobs();
        }
        Turn(120);
        void Shot(string page)
        {
            Dispatcher.UIThread.RunJobs();
            string target = Path.Combine(dir, $"{name}-{(english ? "en" : "it")}-{page}.png");
            window.CaptureRenderedFrame()!.Save(target);
            foreach (string t in Cut(window))
            {
                Console.WriteLine($"{Path.GetFileName(target)}: {t}");
                cut++;
            }
        }
        var page = (SensorsPage)Page(0);
        source.DriverReady = false;
        Turn(1);
        Shot("0-no-driver");
        window.Go(7);
        Shot("0-no-driver-settings");
        window.Go(3);
        Shot("0-no-driver-fans");
        window.Go(0);
        source.DriverReady = true;
        Turn(1);
        page.Select("/nvme/lexar-ssd-nm790-2tb/temperature/0");
        Turn(1);
        Shot("1-sensors");
        window.Go(4);
        ((RainmeterPage)Page(4)).Manager.Choose(@"SysDash\Dash");
        Shot("2-rainmeter");
        window.Go(7);
        if (args.Length > 1)
        {
            var importer = (SettingsPage)Page(7);
            importer.Import(args[1]);
            Turn(1);
            Shot("3-settings-import");
            importer.Finish(SpeedFanImport.Match(SpeedFanImport.Parse(args[1]), engine.LastReadings), engine.LastReadings, true);
            Turn(1);
        }
        Shot("3-settings");
        CheckBox network = window.GetVisualDescendants().OfType<CheckBox>().First(c => c.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("web") == true));
        network.IsChecked = true;
        Turn(1);
        Shot("3-settings-web");
        window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text is "Tutti i PC insieme" or "All the PCs together").GetVisualAncestors().OfType<Border>().First().BringIntoView();
        Turn(1);
        Shot("3-settings-pcs");
        window.Go(4);
        ((RainmeterPage)Page(4)).Tab(1);
        Turn(1);
        Shot("4-rainmeter-imported");
        window.Go(0);
        Turn(1);
        Shot("5-sensors-imported");
        if (name == screens[0].name && !english)
        {
            // who is typing must not be disturbed by the readings, and the name is saved on Enter
            TextBox box = window.GetVisualDescendants().OfType<TextBox>().First();
            box.Focus();
            box.SelectAll();
            window.KeyTextInput("Disco di prova");
            Turn(5);
            bool kept = box.IsFocused && box.Text == "Disco di prova" && box.IsAttachedToVisualTree();
            window.KeyPressQwerty(Avalonia.Input.PhysicalKey.Enter, Avalonia.Input.RawInputModifiers.None);
            Turn(1);
            bool saved = settings.Sensors["/nvme/lexar-ssd-nm790-2tb/temperature/0"].Alias == "Disco di prova"
                && window.GetVisualDescendants().OfType<TextBlock>().Count(t => t.Text == "Disco di prova") >= 3;
            Console.WriteLine($"typing left alone: {kept}, name saved and shown: {saved}");
            cut += kept && saved ? 0 : 1;
        }
        window.Go(1);
        Turn(2);
        Shot("7-disks");
        window.Go(2);
        var history = (HistoryPage)Page(2);
        history.Choose("/lpc/nct6701d/0/temperature/0", true);
        history.Range(24);
        history.Chart.Point(history.Chart.Bounds.Width * 0.55);
        Shot("8-history");
        window.Go(3);
        var fans = (FansPage)Page(3);
        Turn(1);
        Shot("9-fans");
        fans.Select("/lpc/nct6701d/0/control/6");
        Shot("9-fans-pump");
        fans.Select("/lpc/nct6701d/0/control/1");
        window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("primary") && b.IsEffectivelyVisible).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Shot("9-fans-question");
        fans.Select("/lpc/nct6701d/0/control/1");
        if (name == screens[0].name && !english)
        {
            // a point dragged with readings coming in: it stays in the hand, between its neighbours, and is saved when let go
            CurveEditor curve = fans.Curve;
            FanPoint p = FanCurve.Usual()[2];
            curve.Press(curve.Place(p), null);
            curve.Drag(curve.Place(new FanPoint { Temperature = 66, Percent = 72 }));
            Turn(3);
            bool held = curve.Dragging;
            Shot("9-fans-drag");
            curve.Drag(curve.Place(new FanPoint { Temperature = 5, Percent = 200 }));
            curve.Drop();
            FanPoint got = settings.Fans["/lpc/nct6701d/0/control/1"].Points[2];
            bool right = held && got is { Temperature: 56, Percent: 85 };
            Console.WriteLine($"curve point dragged: {right}");
            cut += right ? 0 : 1;
        }
        window.Go(5);
        Turn(1);
        var asked = (DashboardPage)Page(5);
        Shot("a-screen");
        asked.Asking!.Pick(480, 800, "gauges");
        Shot("a-screen-portrait");
        asked.Chooser();
        asked.Asking.Finish(ScreenChooser.Outcome.Edit);
        Turn(1);
        Shot("a-dashboard");
        var plancia = (DashboardPage)Page(5);
        plancia.PretendLive();
        BoardCanvas canvas = plancia.Canvas;
        canvas.Choose(plancia.Board!.Pieces.First(p => p.Kind == PieceKind.Planet).Slot);
        Shot("a-dashboard-planet");
        canvas.Choose(plancia.Board.Pieces.First(p => p.Kind == PieceKind.Ring).Slot);
        Shot("a-dashboard-ring");
        if (name == screens[0].name && !english)
        {
            // dragged with readings coming in: it lands on the middle of another one, is undone and done again; resized by its corner
            Piece ring = plancia.Board.Pieces.First(p => p.Kind == PieceKind.Ring);
            (int x0, int y0) = (ring.X, ring.Y);
            Point from = canvas.Place(ring).Center;
            canvas.Press(from);
            canvas.Drag(from + new Point(-60, 41), false);
            Turn(2);
            canvas.Drag(from + new Point(-61, 40), false);
            Shot("a-dashboard-drag");
            canvas.Drop();
            (int x1, int y1) = (ring.X, ring.Y);
            var z = new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Z, KeyModifiers = Avalonia.Input.KeyModifiers.Control };
            canvas.RaiseEvent(z);
            Piece back = plancia.Board!.Pieces.First(p => p.Slot == ring.Slot);
            bool undone = (back.X, back.Y) == (x0, y0) && (x1, y1) != (x0, y0);
            canvas.Choose(back.Slot);
            Rect place = canvas.Place(back);
            canvas.Press(place.BottomRight);
            canvas.Drag(place.BottomRight + new Point(40, 20), false);
            canvas.Drop();
            int grown = back.Scale;
            canvas.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Z, KeyModifiers = Avalonia.Input.KeyModifiers.Control });
            int again = plancia.Board!.Pieces.First(p => p.Slot == ring.Slot).Scale;
            int before = plancia.Board.Pieces.Count;
            window.AddToDashboard(window.Last!.Sensors.First(x => x.Raw.Id == "/gpu-nvidia/0/power/0"));
            bool added = plancia.Board.Pieces.Count == before + 1 && canvas.Chosen != null;
            Shot("a-dashboard-added");
            Thread.Sleep(250);
            Turn(1);
            bool kept = settings.Board?.Pieces.Count == before + 1;
            Console.WriteLine($"piece dragged and undone: {undone} ({x0},{y0} {x1},{y1} {back.X},{back.Y}), resized {grown}% and undone: {again == 100}, sensor added: {added}, saved: {kept}");
            cut += undone && grown > 100 && again == 100 && added && kept ? 0 : 1;
        }
        plancia.Chooser();
        Shot("a-screen-again");
        plancia.Asking!.Finish(ScreenChooser.Outcome.Cancel);
        plancia.PretendMonitor(480, 800);
        Shot("a-dashboard-portrait");
        plancia.PretendMonitor(1024, 600);
        Shot("a-dashboard-small");
        canvas.Choose(null);
        Shot("a-dashboard-small-list");
        window.Go(6);
        Turn(1);
        Shot("b-accuracy-closed");
        aida = "<sys><id>SCPUUTI</id><label>CPU Utilization</label><value>15</value></sys><temp><id>TCPU</id><label>CPU Package</label><value>52</value></temp><temp><id>TMOBO</id><label>Motherboard</label><value>33</value></temp>"
            + "<temp><id>TGPU1</id><label>GPU</label><value>33</value></temp><fan><id>FCHA1</id><label>Chassis Fan #1</label><value>815</value></fan><fan><id>FAIOPUMP</id><label>AIO Pump</label><value>2704</value></fan>"
            + "<volt><id>VP12V</id><label>+12 V</label><value>12.312</value></volt><pwr><id>PGPU1</id><label>GPU</label><value>29.40</value></pwr>";
        Turn(30);
        Shot("b-accuracy");
        aida = null;
        foreach ((string what, Control body) in new (string, Control)[]
        {
            ("worse", TroubleWindow.Body([new Trouble(DateTime.Now, "disk-damage", "H: CT2000BX500SSD1", 0, 12), new Trouble(DateTime.Now, "whea-pcie", "", Count: 37)], () => { }, () => { })),
            ("whea", TroubleWindow.Body([new Trouble(DateTime.Now, "whea-cpu", "", Severe: true)], () => { }, () => { })),
            ("rescue", RescueWindow.Body(new Keeper.Countdown("AIO Pump", 93, DateTime.Now, null), Look.Text(RescueWindow.Seconds(TimeSpan.FromSeconds(47))), () => { })),
            ("rescue-refused", RescueWindow.Body(new Keeper.Countdown("AIO Pump", 93, DateTime.Now, "Access denied. (5)"), Look.Text(""), () => { })),
        })
        {
            var corner = new Window { Width = 400, SizeToContent = SizeToContent.Height, Content = body };
            corner.Show();
            Dispatcher.UIThread.RunJobs();
            if (name == screens[0].name)
            {
                corner.CaptureRenderedFrame()!.Save(Path.Combine(dir, $"{(english ? "en" : "it")}-{what}.png"));
            }
            foreach (string t in Cut(corner))
            {
                Console.WriteLine(what + ": " + t);
                cut++;
            }
            corner.Close();
        }
        keeper.Pretend([new Trouble(DateTime.Now.AddHours(-3), "disk-damage", "H: CT2000BX500SSD1", 0, 12), new Trouble(DateTime.Now.AddDays(-1), "whea-pcie", "", Count: 37), new Trouble(DateTime.Now.AddDays(-2), "whea-cpu", "", Severe: true)]);
        window.Go(1);
        Shot("d-disks-worse");
        window.Go(2);
        ((HistoryPage)Page(2)).Range(24);
        Turn(1);
        Shot("d-history-problems");
        var alarmOnly = new Window { Width = 400, SizeToContent = SizeToContent.Height, Content = AlarmWindow.Body(
            [new AlarmEvent(DateTime.Now, true, "x", "AIO Pump", SensorKind.Fan, "RPM", 0, 500, true)], () => { }, () => { }, () => { }) };
        alarmOnly.Show();
        Dispatcher.UIThread.RunJobs();
        if (name == screens[0].name)
        {
            alarmOnly.CaptureRenderedFrame()!.Save(Path.Combine(dir, $"{(english ? "en" : "it")}-alarm.png"));
        }
        foreach (string t in Cut(alarmOnly))
        {
            Console.WriteLine("alarm: " + t);
            cut++;
        }
        alarmOnly.Close();
        window.Go(7);
        updater.Preview(new Update(new Version(0, 2, 0), "", "", "", ""));
        Shot("6-update");
        window.AllowClose = true;
        window.Close();
        keeper.Dispose();

        // the dashboard of before the editor is on the screen: straight to its pieces
        DashboardPage.PretendFixed = new Area(1517, 1440, 1920, 480);
        settings = new Settings();
        engine = new Engine(new DemoSource(), settings, file);
        updater = new Updater(settings);
        keeper = new Keeper(engine, past);
        window = new MainWindow(engine, settings, updater, keeper, true) { Width = w, Height = h, MinHeight = 400 };
        window.Show();
        Turn(60);
        window.Go(5);
        Turn(1);
        plancia = (DashboardPage)Page(5);
        canvas = plancia.Canvas;
        Shot("c-old");
        plancia.PretendLive();
        DashboardPage.PretendFixed = null;
        Piece disk = plancia.Board!.Pieces.First(p => p.Kind == PieceKind.Ring);
        canvas.Point(disk.Slot);
        int pieces = plancia.Board.Pieces.Count;
        // every cross is inside the picture, belongs to its piece and is not the grip
        bool crosses = true;
        foreach (Piece p in plancia.Board.Pieces.ToList())
        {
            canvas.Choose(p.Slot);
            crosses &= canvas.OnCross(canvas.Cross(p)) == p && new Rect(canvas.Bounds.Size).Contains(canvas.Cross(p));
        }
        canvas.Choose(null);
        canvas.Point(disk.Slot);
        Point spot = canvas.Place(disk).Center;
        canvas.Press(canvas.Cross(disk));
        bool crossed = plancia.Board.Pieces.Count == pieces - 1;
        Piece dropped = plancia.Drop(PieceKind.Gauge, spot)!;
        Shot("c-removed-and-added");
        plancia.Become(dropped, PieceKind.Bar);
        bool changed = plancia.Board.Pieces.First(p => p.Slot == dropped.Slot).Kind == PieceKind.Bar;
        Shot("c-changed-look");
        Button plus = window.GetVisualDescendants().OfType<Button>().First(b => b.Content is string s && s.StartsWith("+ ") && b.IsEffectivelyVisible);
        plus.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        Point start = plus.TranslatePoint(new Point(20, 10), window)!.Value;
        Point end = canvas.TranslatePoint(new Point(canvas.Bounds.Width * .2, canvas.Bounds.Height * .5), window)!.Value;
        int then = plancia.Board.Pieces.Count;
        window.MouseDown(start, Avalonia.Input.MouseButton.Left);
        for (int i = 1; i <= 10; i++)
        {
            window.MouseMove(start + (end - start) * i / 10);
        }
        window.MouseUp(end, Avalonia.Input.MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Piece last = plancia.Board.Pieces[^1];
        Point middle = canvas.Place(last).Center;
        bool dragged = plancia.Board.Pieces.Count == then + 1 && Math.Abs(middle.X - canvas.Bounds.Width * .2) < 30 && Math.Abs(middle.Y - canvas.Bounds.Height * .5) < 30;
        // a plain press still adds one, only one
        window.MouseDown(start, Avalonia.Input.MouseButton.Left);
        window.MouseUp(start, Avalonia.Input.MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        bool pressed = plancia.Board.Pieces.Count == then + 2;
        Point over = canvas.TranslatePoint(canvas.Place(plancia.Board.Pieces.First(p => p.Kind == PieceKind.Planet)).Center, window)!.Value;
        window.MouseDown(over, Avalonia.Input.MouseButton.Right);
        window.MouseUp(over, Avalonia.Input.MouseButton.Right);
        Turn(2);
        Shot("c-menu");
        Console.WriteLine($"{name}: crosses {crosses}, removed by its cross {crossed}, look changed {changed}, dragged from the list {dragged}, pressed {pressed}");
        cut += crosses && crossed && changed && dragged && pressed ? 0 : 1;
        window.AllowClose = true;
        window.Close();
        keeper.Dispose();
        Directory.Delete(past, true);
        File.Delete(file);

        object Page(int i) => window.Page(i);
    }
}
Console.WriteLine(cut == 0 ? "no cut texts" : cut + " cut texts");
return cut == 0 ? 0 : 1;

// two days of invented readings, with an evening off and an alarm
static void Past(string folder)
{
    var store = new HistoryStore(folder);
    var source = new DemoSource();
    var engine = new Engine(source, new Settings(), Path.Combine(Path.GetTempPath(), "sp-past.json"));
    IReadOnlyList<SensorState> sensors = engine.Tick().Sensors.Where(HistoryStore.Worth).ToList();
    DateTime now = DateTime.Now;
    for (int i = 2 * 1440; i > 0; i--)
    {
        if (i is > 700 and < 1100)
        {
            continue;
        }
        double play = i is > 200 and < 420 ? 1 : 0;
        store.Add(sensors.Select((s, n) => new SensorState { Raw = s.Raw, Config = s.Config,
            Value = s.Raw.Value + Math.Sin(i / 40.0 + n) * 2 + Math.Sin(i / 7.0 + n) + play * (s.Raw.Kind == SensorKind.Fan ? 300 : s.Raw.Class == HardwareClass.Storage ? 6 : 24) }).ToList(), now.AddMinutes(-i), 30);
    }
    store.Flush(30);
    var e = new AlarmEvent(now.AddMinutes(-260), true, "x", "RTX 4090", SensorKind.Temperature, "°C", 86.2, 85, false);
    store.Write(e);
    store.Write(e with { Begins = false, Time = now.AddMinutes(-251), Value = 79 });
}

// Text wider than its room (dots at the end), or a control outside the one that holds it.
static IEnumerable<string> Cut(Window w)
{
    foreach (TextBlock t in w.GetVisualDescendants().OfType<TextBlock>())
    {
        if (!t.IsEffectivelyVisible || string.IsNullOrEmpty(t.Text) || t.TextWrapping != TextWrapping.NoWrap)
        {
            continue;
        }
        if (t.TextLayout.TextLines.Any(l => l.HasCollapsed)
            // with the whole text in the tooltip, a long name may end in dots
            && !t.GetVisualAncestors().OfType<Control>().Any(a => ToolTip.GetTip(a) != null))
        {
            yield return "\"" + t.Text + "\"";
        }
    }
}

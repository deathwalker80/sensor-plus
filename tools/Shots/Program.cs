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
Directory.CreateDirectory(dir);
AppBuilder.Configure<App>().UseSkia().WithInterFont()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
SettingsPage.Preview = true;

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
        var settings = new Settings();
        var source = new DemoSource();
        var engine = new Engine(source, settings, file);
        var updater = new Updater(settings);
        var window = new MainWindow(engine, settings, updater, true) { Width = w, Height = h, MinHeight = 400 };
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
        window.Go(2);
        Shot("0-no-driver-settings");
        window.Go(0);
        source.DriverReady = true;
        Turn(1);
        page.Select("/nvme/lexar-ssd-nm790-2tb/temperature/0");
        Turn(1);
        Shot("1-sensors");
        window.Go(1);
        Shot("2-rainmeter");
        window.Go(2);
        if (args.Length > 1)
        {
            var importer = (SettingsPage)Page(2);
            importer.Import(args[1]);
            Turn(1);
            Shot("3-settings-import");
            importer.Finish(SpeedFanImport.Match(SpeedFanImport.Parse(args[1]), engine.LastReadings), engine.LastReadings, true);
            Turn(1);
        }
        Shot("3-settings");
        window.Go(1);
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
        window.Go(2);
        updater.Preview(new Update(new Version(0, 2, 0), "", "", "", ""));
        Shot("6-update");
        window.AllowClose = true;
        window.Close();
        File.Delete(file);

        object Page(int i) => ((System.Collections.IList)typeof(MainWindow)
            .GetField("_pages", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!)[i]!;
    }
}
Console.WriteLine(cut == 0 ? "no cut texts" : cut + " cut texts");
return cut == 0 ? 0 : 1;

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

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using SensorPlus.Core;
using SensorPlus.UI;

namespace SensorPlus;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Start(desktop);
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static void Start(IClassicDesktopStyleApplicationLifetime desktop)
    {
        Settings settings = Settings.Load(Settings.DefaultPath);
        L.English = settings.Language is { } lang
            ? lang == "en"
            : System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "it";
        var engine = new Engine(new LhmSource(settings.RamModules), settings, Settings.DefaultPath);
        var updater = new Updater(settings);
        var keeper = new Keeper(engine);
        var window = new MainWindow(engine, settings, updater, keeper);
        AlarmWindow? alarm = null;
        keeper.Alarmed += () => Dispatcher.UIThread.Post(() => alarm = AlarmWindow.Tell(alarm, keeper, engine, window));
        var tray = new Tray(window, () => Quit(desktop, window, engine));
        tray.Selected = () => settings.TraySensor;
        window.Tray = tray;
        updater.Changed += () => tray.Offer(updater.Found, updater.Install);
        updater.Leaving += () => Quit(desktop, window, engine);
        var panel = new BoardPanel(window);
        window.Panel = panel;
        if (settings is { Panel: true, Board: { } board })
        {
            panel.Show(board);
        }
        engine.Updated += s => Dispatcher.UIThread.Post(() =>
        {
            window.Display(s);
            tray.Display(s);
            panel.Values(s.Sensors);
        });
        desktop.ShutdownRequested += (_, _) => window.AllowClose = true;
        desktop.Exit += (_, _) =>
        {
            panel.Dispose();
            tray.Dispose();
            engine.Dispose();
            keeper.Dispose();
        };
        window.ExitRequested += () => Quit(desktop, window, engine);
        var listener = new Thread(() =>
        {
            while (Program.ShowRequest!.WaitOne())
            {
                Dispatcher.UIThread.Post(window.BringUp);
            }
        }) { IsBackground = true, Name = "Show requests" };
        listener.Start();
        engine.Start();
        updater.Start();
        Task.Run(WindowsTools.FollowProgram);
        if (!Program.StartHidden && !settings.StartHidden)
        {
            window.Show();
        }
    }

    private static void Quit(IClassicDesktopStyleApplicationLifetime desktop, MainWindow window, Engine engine)
    {
        window.AllowClose = true;
        desktop.Shutdown();
    }
}

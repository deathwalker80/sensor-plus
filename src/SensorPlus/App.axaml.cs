using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using SensorPlus.Boards;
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
        var engine = new Engine(new LhmSource(settings.RamModules, Path.Combine(Path.GetDirectoryName(Settings.DefaultPath)!, "motherboard.log")), settings, Settings.DefaultPath);
        var updater = new Updater(settings);
        var keeper = new Keeper(engine);
        var window = new MainWindow(engine, settings, updater, keeper);
        AlarmWindow? alarm = null;
        keeper.Alarmed += () => Dispatcher.UIThread.Post(() => alarm = AlarmWindow.Tell(alarm, keeper, engine, window));
        keeper.Worse += news => Dispatcher.UIThread.Post(() => TroubleWindow.Tell(news, window));
        RescueWindow? rescue = null;
        keeper.Rescuing += count => Dispatcher.UIThread.Post(() => rescue = RescueWindow.Tell(rescue, count, keeper));
        var tray = new Tray(window, () => Quit(desktop, window, engine));
        tray.Selected = () => settings.TraySensor;
        window.Tray = tray;
        Pulse.Follow(window);
        updater.Changed += () => tray.Offer(updater.Found, updater.Install);
        updater.Leaving += () => Quit(desktop, window, engine);
        var panel = new BoardPanel(window);
        window.Panel = panel;
        if (settings is { Panel: true, Board: { } board })
        {
            panel.Show(board);
        }
        var web = new WebLink(engine, new WebMonitor(engine, keeper.History, () => keeper.Active, AppInfo.Version) { Troubles = () => keeper.Troubles });
        window.Web = web;
        var games = new Games(engine);
        window.Games = games;
        bool written = false;
        void Pace()
        {
            // on the UI thread: a game began or ended, or the settings about it changed
            (Motion motion, bool still, int seconds, bool fans) = engine.Ask(s => (s.Motion, s.GameStill, s.GameSeconds, s.FanControl));
            bool playing = games.Running != null;
            panel.Move(motion, playing && still);
            Weight.Humble(!fans && (playing || !window.IsVisible), playing && !fans);
            if (playing)
            {
                Weight.Slim();
            }
            Task.Run(() => RainmeterLink.Send($"!SetVariableGroup Calm {(playing && still ? seconds : 0)} SensorPlus"));
        }
        window.Paced = () =>
        {
            games.Follow();
            Pace();
        };
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Visual.IsVisibleProperty)
            {
                Pace();
                if (!window.IsVisible)
                {
                    DispatcherTimer.RunOnce(() =>
                    {
                        if (!window.IsVisible)
                        {
                            Weight.Slim();
                        }
                    }, TimeSpan.FromSeconds(5));
                }
            }
        };
        // what the start needed is not needed any more
        DispatcherTimer.RunOnce(() =>
        {
            if (!window.IsVisible)
            {
                Weight.Slim();
            }
        }, TimeSpan.FromSeconds(30));
        games.Changed += _ => Dispatcher.UIThread.Post(Pace);
        engine.Updated += s => Dispatcher.UIThread.Post(() =>
        {
            window.Display(s);
            tray.Display(s);
            panel.Values(s.Sensors);
            if (!written && s.DriverReady && s.Sensors.Count > 0)
            {
                written = true;
                Pieces.Renew(engine, s.Sensors);
            }
        });
        // asked by Windows, not by Quit: the session is ending
        desktop.ShutdownRequested += (_, _) => window.AllowClose = keeper.Closing = true;
        desktop.Exit += (_, _) =>
        {
            games.Dispose();
            if (games.Running != null)
            {
                RainmeterLink.Send("!SetVariableGroup Calm 0 SensorPlus");
            }
            panel.Dispose();
            tray.Dispose();
            web.Dispose();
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
        web.Apply(true);
        window.Paced();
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

using Avalonia;
using SensorPlus.Core;

namespace SensorPlus;

public static class Program
{
    private const string MutexName = "SensorPlus_Running";
    private const string ShowName = "SensorPlus_Show";

    public static bool StartHidden { get; private set; }
    public static EventWaitHandle? ShowRequest { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--fans"])
        {
            // the process that holds the fans: see FanGuard
            return new FanGuard(new LhmFanPort(), Console.In, Console.Out, Path.Combine(Settings.DefaultFolder, "fans.active"), TimeSpan.FromSeconds(12)).Run();
        }
        using var single = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            // already open: bring that one to the front
            if (EventWaitHandle.TryOpenExisting(ShowName, out EventWaitHandle? other))
            {
                other.Set();
                other.Dispose();
            }
            return 0;
        }
        ShowRequest = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName);
        StartHidden = args.Contains("--hidden");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => WriteCrash(e.ExceptionObject.ToString() ?? "");
        Places.LoadLibraries();
        return Build().StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
    }

    public static AppBuilder Build() => AppBuilder.Configure<App>().UsePlatformDetect()
        // drawn by the processor, which has little to do: the graphics card belongs to the games. The other ways ask Windows for a new
        // picture at every frame of the monitor, also with every window closed
        .With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software], CompositionMode = [Win32CompositionMode.RedirectionSurface] })
        .WithInterFont();

    private static void WriteCrash(string text)
    {
        try
        {
            Directory.CreateDirectory(Settings.DefaultFolder);
            File.AppendAllText(Path.Combine(Settings.DefaultFolder, "crash.log"),
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + AppInfo.Version + Environment.NewLine + text + Environment.NewLine);
        }
        catch (IOException)
        {
            // nothing left to do: the process is going down
        }
    }
}

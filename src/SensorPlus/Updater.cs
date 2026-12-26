using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using Avalonia.Threading;
using SensorPlus.Core;

namespace SensorPlus;

/// <summary>Looks for a newer version once a day; downloads and installs it only when the user presses the button.</summary>
public sealed class Updater
{
    private readonly Settings _settings;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(10) };
    private DispatcherTimer? _timer;
    private bool _busy;

    public Update? Found { get; private set; }

    /// <summary>What to tell the user: an outcome, or the progress of the download. Empty: nothing.</summary>
    public string Message { get; private set; } = "";
    public bool Problem { get; private set; }

    /// <summary>On the UI thread.</summary>
    public event Action? Changed;

    /// <summary>The new version is about to take the place of this one: the program must close.</summary>
    public event Action? Leaving;

    public Updater(Settings settings)
    {
        _settings = settings;
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Sensor-Plus/" + Current);
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    private static Version Current => typeof(Updater).Assembly.GetName().Version!;

    /// <summary>In Program Files the MSI put it there, and the MSI must update it.</summary>
    private static bool FromInstaller => string.Equals(Path.GetDirectoryName(Environment.ProcessPath), Places.Installed, StringComparison.OrdinalIgnoreCase);

    public void Start()
    {
        try
        {
            File.Delete(Environment.ProcessPath + ".old");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // still in use for a moment after an update: next time
        }
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _timer.Tick += (_, _) =>
        {
            _timer.Interval = TimeSpan.FromHours(24);
            if (_settings.CheckUpdates)
            {
                Check(false);
            }
        };
        _timer.Start();
    }

    /// <summary>asked: the user pressed the button, so "nothing new" and errors are told too.</summary>
    public async void Check(bool asked)
    {
        if (_busy)
        {
            return;
        }
        _busy = true;
        if (asked)
        {
            Tell(L.T("Controllo...", "Checking..."), false);
        }
        try
        {
            Found = await Updates.Check(_http, Current, FromInstaller);
            Tell(Found == null && asked ? L.T("Hai già l'ultima versione.", "You already have the latest version.") : "", false);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or FormatException
            or FileNotFoundException or InvalidDataException or KeyNotFoundException or InvalidOperationException)
        {
            Tell(asked ? L.T("Controllo non riuscito: ", "Check failed: ") + e.Message : "", asked);
        }
        finally
        {
            _busy = false;
        }
    }

    public async void Install()
    {
        if (_busy || Found is not { } update)
        {
            return;
        }
        _busy = true;
        try
        {
            string folder = Places.NewTemporary();
            string file = await Updates.Download(_http, update, folder,
                p => Dispatcher.UIThread.Post(() => Tell(L.T($"Scarico la {update.Version}: {p}%", $"Downloading {update.Version}: {p}%"), false)));
            string exe = Environment.ProcessPath!;
            if (FromInstaller)
            {
                After($"start \"\" /wait \"{Places.System32("msiexec.exe")}\" /i \"{file}\" /passive /norestart & start \"\" \"{exe}\" & rmdir /s /q \"{folder}\"");
            }
            else
            {
                string fresh = Path.Combine(folder, "Sensor-Plus.exe");
                await Task.Run(() =>
                {
                    using ZipArchive zip = ZipFile.OpenRead(file);
                    zip.Entries.Single(e => e.Name == "Sensor-Plus.exe").ExtractToFile(fresh);
                    // a running program can be renamed, not overwritten
                    File.Move(exe, exe + ".old", true);
                    try
                    {
                        File.Copy(fresh, exe);
                    }
                    catch
                    {
                        File.Move(exe + ".old", exe, true);
                        throw;
                    }
                });
                After($"start \"\" \"{exe}\" & rmdir /s /q \"{folder}\"");
            }
            Leaving?.Invoke();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException
            or InvalidDataException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Tell(L.T("Aggiornamento non riuscito: ", "Update failed: ") + e.Message, true);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Runs the commands once this program has closed (ping: a wait of three seconds that needs no console).</summary>
    private static void After(string commands) => Process.Start(new ProcessStartInfo(Places.System32("cmd.exe"))
    {
        Arguments = "/d /c \"" + Places.System32("ping.exe") + " -n 4 127.0.0.1 >nul & " + commands + "\"",
        UseShellExecute = false,
        CreateNoWindow = true,
        WorkingDirectory = Environment.SystemDirectory,
    });

    private void Tell(string message, bool problem)
    {
        (Message, Problem) = (message, problem);
        Changed?.Invoke();
    }

    /// <summary>For the preview tool.</summary>
    internal void Preview(Update update)
    {
        Found = update;
        Changed?.Invoke();
    }

    public static void OpenPage(string url) => Process.Start(new ProcessStartInfo(Places.Explorer, "\"" + url + "\"") { UseShellExecute = true });
}

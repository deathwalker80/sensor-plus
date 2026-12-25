using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace SensorPlus;

/// <summary>What Sensor Plus asks to Windows: start with the session, driver setup, Rainmeter's folders.</summary>
public static class WindowsTools
{
    private const string TaskName = "Sensor Plus";

    private static (int code, string output) Run(string exe, params string[] args)
    {
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string a in args)
        {
            info.ArgumentList.Add(a);
        }
        using Process p = Process.Start(info) ?? throw new InvalidOperationException(exe);
        Task<string> error = p.StandardError.ReadToEndAsync();
        string output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, (output + error.Result).Trim());
    }

    public static bool StartsWithWindows() =>
        OperatingSystem.IsWindows() && Run(Places.System32("schtasks.exe"), "/query", "/tn", TaskName).code == 0;

    /// <summary>The program was moved, or installed after having been tried from the zip: the start with Windows follows it.</summary>
    public static void FollowProgram()
    {
        (int code, string output) = Run(Places.System32("schtasks.exe"), "/query", "/tn", TaskName, "/xml");
        if (code != 0)
        {
            return;
        }
        try
        {
            if (!output.Contains("<Command>" + SecurityElement.Escape(Places.ForStart()) + "</Command>", StringComparison.OrdinalIgnoreCase))
            {
                SetStartWithWindows(true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // no room for the copy: a start from a folder that anybody can write is worse than none
            SetStartWithWindows(false);
        }
    }

    /// <summary>
    /// A task of the user, with highest privileges so that Windows does not ask at every start. Written as XML because the
    /// plain command would stop the program after three days and would not start it on battery.
    /// </summary>
    public static string? SetStartWithWindows(bool on)
    {
        if (!on)
        {
            (int code, string output) = Run(Places.System32("schtasks.exe"), "/delete", "/tn", TaskName, "/f");
            Places.DropCopy();
            return code == 0 ? null : output;
        }
        string start;
        try
        {
            start = Places.ForStart();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e.Message;
        }
        string user = SecurityElement.Escape(WindowsIdentity.GetCurrent().Name)!;
        string exe = SecurityElement.Escape(start)!;
        string xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{user}</UserId></LogonTrigger></Triggers>
              <Principals><Principal id="Author"><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Enabled>true</Enabled>
              </Settings>
              <Actions Context="Author"><Exec><Command>{exe}</Command><Arguments>--hidden</Arguments></Exec></Actions>
            </Task>
            """;
        string folder = Places.NewTemporary();
        string file = Path.Combine(folder, "task.xml");
        try
        {
            File.WriteAllText(file, xml, Encoding.Unicode);
            (int code, string output) = Run(Places.System32("schtasks.exe"), "/create", "/tn", TaskName, "/xml", file, "/f");
            if (code == 0 && !start.StartsWith(Places.Portable, StringComparison.OrdinalIgnoreCase))
            {
                Places.DropCopy();
            }
            return code == 0 ? null : output;
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private const string RuleName = "Sensor Plus web page";

    /// <summary>
    /// Lets the private networks reach the page at this port, or nobody (null). Never where Windows says the network is public. By port and not
    /// by program, because it is Windows itself that listens for the page.
    /// </summary>
    public static string? Firewall(int? port)
    {
        Run(Places.System32("netsh.exe"), "advfirewall", "firewall", "delete", "rule", "name=" + RuleName);
        if (port == null)
        {
            return null;
        }
        (int code, string output) = Run(Places.System32("netsh.exe"), "advfirewall", "firewall", "add", "rule", "name=" + RuleName, "dir=in", "action=allow", "protocol=TCP",
            "localport=" + port.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), "profile=private,domain",
            "remoteip=localsubnet,10.0.0.0/8,172.16.0.0/12,192.168.0.0/16");
        return code == 0 ? null : output;
    }

    /// <summary>True when every network in use is a public one for the firewall.</summary>
    public static bool PublicNetwork()
    {
        try
        {
            const int everybody = 4;
            Type? t = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            return t != null && Activator.CreateInstance(t) is { } policy
                && t.InvokeMember("CurrentProfileTypes", System.Reflection.BindingFlags.GetProperty, null, policy, null) is int now && now == everybody;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or System.Reflection.TargetInvocationException or NotSupportedException or MissingMethodException)
        {
            return false;
        }
    }

    /// <summary>Through Explorer: started from here the browser would have administrator rights.</summary>
    public static void OpenPage(string address) =>
        Process.Start(new ProcessStartInfo(Places.Explorer, "\"" + address + "\"") { UseShellExecute = false })?.Dispose();

    /// <summary>
    /// PawnIO from winget, in a window the user can see. By name Windows would take the winget of the user's own folder: the real one is in a
    /// folder that belongs to Windows. Without it, the page of PawnIO.
    /// </summary>
    public static void InstallDriver()
    {
        if (Winget() is { } winget)
        {
            Process.Start(new ProcessStartInfo(Places.System32("cmd.exe"),
                $"/k \"\"{winget}\" install --exact --id namazso.PawnIO --source winget\"") { UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory })?.Dispose();
        }
        else
        {
            OpenPage("https://pawnio.eu/");
        }
    }

    public static string? Winget()
    {
        try
        {
            string apps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
            return Directory.GetDirectories(apps, "Microsoft.DesktopAppInstaller_*__8wekyb3d8bbwe").Select(d => Path.Combine(d, "winget.exe")).Where(File.Exists)
                .OrderByDescending(f => Version.TryParse(f.Split('_')[1], out Version? v) ? v : new Version()).FirstOrDefault();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void OpenFolder(string path) =>
        Process.Start(new ProcessStartInfo(Places.Explorer, "\"" + path + "\"") { UseShellExecute = true });

    public static string RainmeterData =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Rainmeter");

    private static string PluginFile => Path.Combine(RainmeterData, "Plugins", "SensorPlus.dll");

    public static bool RainmeterFound() => File.Exists(Path.Combine(RainmeterData, "Rainmeter.ini"));

    public static string? PluginVersion() =>
        File.Exists(PluginFile) ? FileVersionInfo.GetVersionInfo(PluginFile).FileVersion : null;

    /// <summary>Folder of the program, from the registry; null when Rainmeter was not installed by its installer.</summary>
    private static string? RainmeterProgram()
    {
        foreach (string key in new[] { @"SOFTWARE\Rainmeter", @"SOFTWARE\WOW6432Node\Rainmeter" })
        {
            using RegistryKey? k = Registry.LocalMachine.OpenSubKey(key);
            if (k?.GetValue("") is string folder && File.Exists(Path.Combine(folder, "Rainmeter.exe")))
            {
                return Path.Combine(folder, "Rainmeter.exe");
            }
        }
        return null;
    }

    public static bool RainmeterInstalled => RainmeterProgram() != null;

    public static string? RainmeterVersion() => RainmeterProgram() is { } exe ? FileVersionInfo.GetVersionInfo(exe).FileVersion : null;

    /// <summary>
    /// Opens it through Explorer: started from here it would have administrator rights, and so would the skins. False: it did not open in time.
    /// </summary>
    public static async Task<bool> StartRainmeter()
    {
        if (RainmeterProgram() is not { } exe)
        {
            return false;
        }
        if (!Boards.RainmeterLink.Open)
        {
            using Process? p = Process.Start(new ProcessStartInfo(Places.Explorer, "\"" + exe + "\"") { UseShellExecute = false });
        }
        for (int i = 0; i < 100; i++)
        {
            if (Boards.RainmeterLink.Open && RainmeterFound())
            {
                // its skins come a moment after its window
                await Task.Delay(1500);
                return true;
            }
            await Task.Delay(200);
        }
        return false;
    }

    /// <summary>Downloads Rainmeter from its project, checks it and installs it with its usual choices, without questions.</summary>
    public static async Task InstallRainmeter(HttpClient http, Action<int> percent)
    {
        string folder = Places.NewTemporary();
        try
        {
            Core.Update setup = Core.Updates.Rainmeter(await http.GetStringAsync(Core.Updates.RainmeterLatest));
            string file = await Core.Updates.Download(http, setup, folder, percent);
            percent(-1);
            using Process p = Process.Start(new ProcessStartInfo(file, "/S /AUTOSTARTUP=1 /RESTART=0") { UseShellExecute = false }) ?? throw new InvalidOperationException(file);
            await p.WaitForExitAsync();
            if (!RainmeterInstalled)
            {
                throw new InvalidOperationException("Rainmeter: " + p.ExitCode);
            }
        }
        finally
        {
            try
            {
                Directory.Delete(folder, true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Windows empties this folder by itself
            }
        }
    }

    private static string StartupLink(bool everybody) => Path.Combine(Environment.GetFolderPath(everybody ? Environment.SpecialFolder.CommonStartup : Environment.SpecialFolder.Startup), "Rainmeter.lnk");

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>Rainmeter 5 is in the user's list of programs to start; the versions before had a link.</summary>
    public static bool RainmeterStartsWithWindows()
    {
        using RegistryKey? run = Registry.CurrentUser.OpenSubKey(RunKey);
        return run?.GetValue("Rainmeter") != null || File.Exists(StartupLink(true)) || File.Exists(StartupLink(false));
    }

    public static void SetRainmeterStart(bool on)
    {
        using RegistryKey run = Registry.CurrentUser.CreateSubKey(RunKey);
        if (!on)
        {
            run.DeleteValue("Rainmeter", false);
            File.Delete(StartupLink(true));
            File.Delete(StartupLink(false));
        }
        else if (RainmeterProgram() is { } exe && !RainmeterStartsWithWindows())
        {
            run.SetValue("Rainmeter", "\"" + exe + "\"");
        }
    }

    /// <summary>
    /// Choices written in the dashboard of the first version, when it is there: the user may have changed them by hand in the skins.
    /// </summary>
    public static (string? Cpu, List<(string Sensor, string Name)> Fans) OldDashboard()
    {
        string folder = Path.Combine(SkinsFolder(), "SensorPlus");
        string[] Lines(string skin) => File.Exists(Path.Combine(folder, skin, skin + ".ini")) ? File.ReadAllLines(Path.Combine(folder, skin, skin + ".ini")) : [];
        string[] cooling = Lines("Cooling");
        List<string> sensors = cooling.Where(l => l.StartsWith("Sensor=", StringComparison.Ordinal)).Select(l => l[7..].Trim())
            .Select(v => v.StartsWith('#') ? cooling.FirstOrDefault(l => l.StartsWith(v.Trim('#') + "=", StringComparison.Ordinal))?[(v.Length - 1)..].Trim() ?? "" : v).ToList();
        var names = new List<string>();
        for (int i = 0; i < cooling.Length; i++)
        {
            if (cooling[i].TrimEnd().EndsWith("Label]", StringComparison.Ordinal))
            {
                names.Add(cooling.Skip(i + 1).TakeWhile(l => !l.StartsWith('[')).FirstOrDefault(l => l.StartsWith("Text=", StringComparison.Ordinal))?[5..].Trim() ?? "");
            }
        }
        return (Lines("Planet").FirstOrDefault(l => l.StartsWith("CpuTempSensor=", StringComparison.Ordinal))?["CpuTempSensor=".Length..].Trim(),
            sensors.Zip(names).Where(x => x.First.StartsWith('/')).ToList());
    }

    /// <summary>Returns the name of the layout saved, null if the dashboard was already there.</summary>
    public static (string? Saved, IReadOnlyList<string> Closed, bool Loaded) InstallDashboard(Dictionary<string, byte[]> files, Core.Board board, Func<Core.Piece, (int Width, int Height)> size, bool english, IReadOnlyList<Core.Area> monitors)
    {
        if (!RainmeterFound())
        {
            throw new InvalidOperationException(english ? "Rainmeter not found for this user." : "Rainmeter non trovato per questo utente.");
        }
        if (PluginVersion() == null)
        {
            InstallPlugin();
        }
        (string? saved, IReadOnlyList<string> closed) = Core.Dashboard.Install(RainmeterData, SkinsFolder(), files, board, size, DateTime.Now, english, monitors);
        return (saved, closed, LoadLayout(Core.Dashboard.Layout));
    }

    public static bool LayoutExists(string name) => File.Exists(Path.Combine(RainmeterData, "Layouts", name, "Rainmeter.ini"));

    /// <summary>Asks the Rainmeter already open. False: it is closed, and starting it from here would give it administrator rights.</summary>
    public static bool LoadLayout(string name)
    {
        return Boards.RainmeterLink.Open && Boards.RainmeterLink.Send($"!LoadLayout \"{name}\"");
    }

    /// <summary>Rainmeter's own bits decide the plugin's: read from the header of its program file.</summary>
    private static bool RainmeterIs32Bit()
    {
        if (RainmeterProgram() is not { } exe)
        {
            return false;
        }
        using FileStream f = File.OpenRead(exe);
        using var r = new BinaryReader(f);
        f.Position = 0x3C;
        f.Position = r.ReadInt32() + 4;
        return r.ReadUInt16() == 0x14C;
    }

    public static void InstallPlugin()
    {
        string resource = RainmeterIs32Bit() ? "plugin-x86" : "plugin-x64";
        using Stream s = typeof(WindowsTools).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException(resource);
        Directory.CreateDirectory(Path.GetDirectoryName(PluginFile)!);
        using FileStream f = File.Create(PluginFile);
        s.CopyTo(f);
    }

    public static string SkinsFolder()
    {
        string ini = Path.Combine(RainmeterData, "Rainmeter.ini");
        if (File.Exists(ini))
        {
            foreach (string line in File.ReadLines(ini))
            {
                if (line.StartsWith("SkinPath=", StringComparison.OrdinalIgnoreCase) && line.Length > 9)
                {
                    return Environment.ExpandEnvironmentVariables(line[9..].Trim());
                }
            }
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Rainmeter", "Skins");
    }

    /// <summary>Returns the file written. A skin already there (maybe changed by hand) is kept aside.</summary>
    public static string WriteSkin(string text)
    {
        string file = Path.Combine(SkinsFolder(), "SensorPlus", "SensorPlus.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        if (File.Exists(file))
        {
            File.Move(file, file + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bak");
        }
        File.WriteAllText(file, text, Encoding.Unicode);
        return file;
    }

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"),
        System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        void SetWallpaper([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string? monitor,
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string wallpaper);

        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)]
        string GetWallpaper([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string? monitor);

        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)]
        string GetMonitorDevicePathAt(uint index);

        uint GetMonitorDevicePathCount();

        void GetMonitorRECT([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string monitor, out Edges place);
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Edges
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    /// <summary>Picture behind the icons on the monitor at this place; null when there is none, or Windows does not say.</summary>
    public static string? Wallpaper(int left, int top)
    {
        try
        {
            var desk = (IDesktopWallpaper)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD"))!)!;
            for (uint i = 0; i < desk.GetMonitorDevicePathCount(); i++)
            {
                string monitor = desk.GetMonitorDevicePathAt(i);
                if (monitor.Length == 0)
                {
                    continue;
                }
                desk.GetMonitorRECT(monitor, out Edges e);
                if (e.Left == left && e.Top == top)
                {
                    string file = desk.GetWallpaper(monitor);
                    return File.Exists(file) ? file : null;
                }
            }
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidCastException or NotSupportedException or IOException or ArgumentException)
        {
            // only a background of the preview
        }
        return null;
    }
}

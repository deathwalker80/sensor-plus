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
        OperatingSystem.IsWindows() && Run("schtasks.exe", "/query", "/tn", TaskName).code == 0;

    /// <summary>The program was moved, or installed after having been tried from the zip: the start with Windows follows it.</summary>
    public static void FollowProgram()
    {
        (int code, string output) = Run("schtasks.exe", "/query", "/tn", TaskName, "/xml");
        if (code == 0 && !output.Contains(SecurityElement.Escape(Environment.ProcessPath!)!, StringComparison.OrdinalIgnoreCase))
        {
            SetStartWithWindows(true);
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
            (int code, string output) = Run("schtasks.exe", "/delete", "/tn", TaskName, "/f");
            return code == 0 ? null : output;
        }
        string user = SecurityElement.Escape(WindowsIdentity.GetCurrent().Name)!;
        string exe = SecurityElement.Escape(Environment.ProcessPath!)!;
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
        string file = Path.Combine(Path.GetTempPath(), "SensorPlus-" + Guid.NewGuid().ToString("N") + ".xml");
        try
        {
            File.WriteAllText(file, xml, Encoding.Unicode);
            (int code, string output) = Run("schtasks.exe", "/create", "/tn", TaskName, "/xml", file, "/f");
            return code == 0 ? null : output;
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>PawnIO from winget, in a window the user can see.</summary>
    public static void InstallDriver() => Process.Start(new ProcessStartInfo("cmd.exe",
        "/k winget install --exact --id namazso.PawnIO --source winget") { UseShellExecute = true });

    public static void OpenFolder(string path) =>
        Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true });

    private static string RainmeterData =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Rainmeter");

    private static string PluginFile => Path.Combine(RainmeterData, "Plugins", "SensorPlus.dll");

    public static bool RainmeterFound() => File.Exists(Path.Combine(RainmeterData, "Rainmeter.ini"));

    public static string? PluginVersion() =>
        File.Exists(PluginFile) ? FileVersionInfo.GetVersionInfo(PluginFile).FileVersion : null;

    /// <summary>Rainmeter's own bits decide the plugin's: read from the header of its program file.</summary>
    private static bool RainmeterIs32Bit()
    {
        foreach (string key in new[] { @"SOFTWARE\Rainmeter", @"SOFTWARE\WOW6432Node\Rainmeter" })
        {
            using RegistryKey? k = Registry.LocalMachine.OpenSubKey(key);
            if (k?.GetValue("") is string folder && File.Exists(Path.Combine(folder, "Rainmeter.exe")))
            {
                using FileStream f = File.OpenRead(Path.Combine(folder, "Rainmeter.exe"));
                using var r = new BinaryReader(f);
                f.Position = 0x3C;
                f.Position = r.ReadInt32() + 4;
                return r.ReadUInt16() == 0x14C;
            }
        }
        return false;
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
}

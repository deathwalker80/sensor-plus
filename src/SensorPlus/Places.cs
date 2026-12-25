using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace SensorPlus;

/// <summary>
/// The program has administrator rights: whatever it loads or starts must come from folders that only an administrator can change,
/// or another program of the user could put its own file there and get the same rights.
/// </summary>
public static class Places
{
    public static string System32(string file) => Path.Combine(Environment.SystemDirectory, file);

    public static string Explorer => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    private static string Programs => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

    /// <summary>Where the installer puts the program.</summary>
    public static string Installed => Path.Combine(Programs, "Sensor Plus");

    /// <summary>What the program of the zip keeps for itself.</summary>
    public static string Portable => Path.Combine(Programs, "Sensor Plus Portable");

    private static string KeptProgram => Path.Combine(Portable, "Sensor-Plus.exe");

    public static bool Safe(string file)
    {
        string full = Path.GetFullPath(file);
        return new[] { Programs, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) }
            .Any(p => p.Length > 0 && full.StartsWith(p + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A new folder in Windows' own Temp: what an administrator writes there cannot be changed without those rights.</summary>
    public static string NewTemporary()
    {
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp", "SensorPlus-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>
    /// The program that Windows starts with the session, without asking. This one, if it is in a safe folder; otherwise the installed one or a
    /// copy of this, whichever is not older.
    /// </summary>
    public static string ForStart()
    {
        string me = Environment.ProcessPath!;
        if (Safe(me))
        {
            return me;
        }
        Version mine = VersionOf(me);
        string installed = Path.Combine(Installed, "Sensor-Plus.exe");
        if (File.Exists(installed) && VersionOf(installed) >= mine)
        {
            return installed;
        }
        if (!File.Exists(KeptProgram) || VersionOf(KeptProgram) < mine || (VersionOf(KeptProgram) == mine && new FileInfo(KeptProgram).Length != new FileInfo(me).Length))
        {
            Directory.CreateDirectory(Portable);
            string fresh = KeptProgram + ".new";
            File.Copy(me, fresh, true);
            File.Move(fresh, KeptProgram, true);
        }
        return KeptProgram;
    }

    /// <summary>The copy is not needed any more: the start with Windows was turned off, or goes to another one.</summary>
    public static void DropCopy()
    {
        if (string.Equals(Environment.ProcessPath, KeptProgram, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        try
        {
            if (Directory.Exists(Portable))
            {
                File.Delete(KeptProgram);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // it only takes room
        }
    }

    private static Version VersionOf(string file)
    {
        FileVersionInfo v = FileVersionInfo.GetVersionInfo(file);
        return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart);
    }

    private const string Prefix = "native/";

    /// <summary>
    /// The libraries that are not .NET. The installer puts them beside the program; the one of the zip has them inside, and writes them in
    /// Program Files. .NET would unpack them in the Temp of the user, where any program can replace them.
    /// </summary>
    public static void LoadLibraries()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        string folder = Path.GetDirectoryName(Environment.ProcessPath)!;
        System.Reflection.Assembly me = typeof(Places).Assembly;
        List<string> inside = me.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)).ToList();
        if (inside.Count > 0)
        {
            folder = Path.Combine(Portable, "libraries-" + AppInfo.Version);
            Directory.CreateDirectory(folder);
            foreach (string name in inside)
            {
                using Stream from = me.GetManifestResourceStream(name)!;
                string file = Path.Combine(folder, name[Prefix.Length..]);
                if (File.Exists(file) && new FileInfo(file).Length == from.Length)
                {
                    continue;
                }
                using (FileStream to = File.Create(file + ".new"))
                {
                    from.CopyTo(to);
                }
                File.Move(file + ".new", file, true);
            }
            foreach (string old in Directory.GetDirectories(Portable, "libraries-*").Where(d => !d.Equals(folder, StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    Directory.Delete(old, true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // the process of the fans of the version before may still have them: next time
                }
            }
        }
        // loaded now by their full path: later, asked by name, Windows gives these and looks nowhere else
        foreach (string name in new[] { "libSkiaSharp.dll", "libHarfBuzzSharp.dll" })
        {
            if (File.Exists(Path.Combine(folder, name)))
            {
                NativeLibrary.Load(Path.Combine(folder, name));
            }
        }
        AssemblyLoadContext.Default.ResolvingUnmanagedDll += (_, name) =>
        {
            string file = Path.Combine(folder, Path.GetFileName(name));
            file = File.Exists(file) ? file : file + ".dll";
            return File.Exists(file) ? NativeLibrary.Load(file) : IntPtr.Zero;
        };
    }
}

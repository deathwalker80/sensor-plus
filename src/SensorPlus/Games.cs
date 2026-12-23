using System.Runtime.InteropServices;
using System.Text;
using SensorPlus.Core;

namespace SensorPlus;

/// <summary>
/// Tells when a game runs: a program that takes the whole monitor, or one the user put in the list. Looks at the window in front
/// every two seconds, and only while the settings ask for it. Nothing is ever opened inside the other program.
/// </summary>
internal sealed class Games : IDisposable
{
    private static readonly TimeSpan Look = TimeSpan.FromSeconds(2);

    /// <summary>Alt+Tab, or a loading screen that opens another window: not the end of the game.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(6);

    /// <summary>They cover a whole monitor for their own reasons.</summary>
    private static readonly string[] Never = ["explorer.exe", "rainmeter.exe", "sensor-plus.exe", "aida64.exe", "lockapp.exe", "logonui.exe",
        "textinputhost.exe", "searchhost.exe", "startmenuexperiencehost.exe", "shellexperiencehost.exe", "screenclippinghost.exe", "snippingtool.exe", "wallpaper32.exe", "wallpaper64.exe"];

    private readonly Engine _engine;
    private readonly Timer _timer;
    private readonly object _lock = new();
    private nint _window;
    private string _name = "";
    private DateTime _seen;
    private bool _stop;

    /// <summary>File name of the game that runs; null when none does. Told from a thread of its own.</summary>
    public event Action<string?>? Changed;

    public string? Running { get; private set; }

    public Games(Engine engine)
    {
        _engine = engine;
        _timer = new Timer(_ => Turn(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>At the start, and when the settings change.</summary>
    public void Follow()
    {
        if (OperatingSystem.IsWindows())
        {
            bool on = _engine.Ask(s => s.GameMode);
            _timer.Change(on ? TimeSpan.Zero : Timeout.InfiniteTimeSpan, on ? Look : Timeout.InfiniteTimeSpan);
            if (!on)
            {
                Tell(null);
            }
        }
    }

    private void Turn()
    {
        if (!Monitor.TryEnter(_lock))
        {
            return;
        }
        try
        {
            if (_stop)
            {
                return;
            }
            (bool on, bool full, List<string> programs) = _engine.Ask(s => (s.GameMode, s.GameFullScreen, s.GamePrograms.ToList()));
            if (!on)
            {
                Tell(null);
                return;
            }
            nint front = GetForegroundWindow();
            if (Counts(front, full, programs) is { } name)
            {
                (_window, _name, _seen) = (front, name, DateTime.UtcNow);
            }
            else if (_window != 0 && Counts(_window, full, programs) == _name)
            {
                // still there on its monitor, while the user does something on another one
                _seen = DateTime.UtcNow;
            }
            Tell(DateTime.UtcNow - _seen < Patience ? _name : null);
        }
        finally
        {
            Monitor.Exit(_lock);
        }
    }

    private void Tell(string? running)
    {
        if (running == null)
        {
            _window = 0;
        }
        if (running != Running)
        {
            Running = running;
            _engine.Play(running != null);
            Changed?.Invoke(running);
        }
    }

    private static string? Counts(nint window, bool full, List<string> programs)
    {
        if (window == 0 || !IsWindowVisible(window) || IsIconic(window) || window == GetShellWindow())
        {
            return null;
        }
        string? name = Program(window);
        if (name == null || Never.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }
        return programs.Contains(name, StringComparer.OrdinalIgnoreCase) || (full && Covers(window)) ? name : null;
    }

    /// <summary>The whole monitor, taskbar included. A maximized window has a frame or a title even when it covers as much.</summary>
    private static bool Covers(nint window)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetWindowRect(window, out Box w) || !GetMonitorInfoW(MonitorFromWindow(window, 2), ref info))
        {
            return false;
        }
        long style = GetWindowLongPtrW(window, -16);
        long extended = GetWindowLongPtrW(window, -20);
        const long caption = 0xC00000;
        const long frame = 0x40000;
        const long tool = 0x80;
        Box m = info.Whole;
        // a small screen for sensors is not a place for games
        return (extended & tool) == 0 && !(IsZoomed(window) && (style & (caption | frame)) != 0) && m.Bottom - m.Top >= 600
            && w.Left <= m.Left && w.Top <= m.Top && w.Right >= m.Right && w.Bottom >= m.Bottom;
    }

    private static string? Program(nint window)
    {
        GetWindowThreadProcessId(window, out uint id);
        nint process = OpenProcess(0x1000, false, id);
        if (process == 0)
        {
            return null;
        }
        try
        {
            var path = new StringBuilder(1024);
            int length = path.Capacity;
            return QueryFullProcessImageNameW(process, 0, path, ref length) ? Path.GetFileName(path.ToString()) : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>Programs with a window open now, for the list in the settings.</summary>
    public static IReadOnlyList<string> Open()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        if (OperatingSystem.IsWindows())
        {
            EnumWindows((w, _) =>
            {
                if (IsWindowVisible(w) && GetWindowTextLengthW(w) > 0 && (GetWindowLongPtrW(w, -20) & 0x80) == 0
                    && Program(w) is { } name && !Never.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    names.Add(name);
                }
                return true;
            }, 0);
        }
        return names.ToList();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _stop = true;
        }
        _timer.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Box
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Box Whole;
        public Box Work;
        public uint Flags;
    }

    private delegate bool Each(nint window, nint more);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(nint window);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out Box box);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint window, uint otherwise);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern nint GetWindowLongPtrW(nint window, int index);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLengthW(nint window);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(Each each, nint more);

    [DllImport("kernel32.dll")]
    private static extern nint OpenProcess(uint access, bool inherit, uint id);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(nint process, uint flags, StringBuilder name, ref int length);
}

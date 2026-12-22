using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using SensorPlus.Core;

namespace SensorPlus.Boards;

/// <summary>Talks to the Rainmeter already open, the way its own program does when it is started with a command.</summary>
public static class RainmeterLink
{
    [StructLayout(LayoutKind.Sequential)]
    private struct CopyData
    {
        public nint Kind;
        public int Size;
        public nint Text;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowW(string? type, string? title);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SendMessageTimeoutW(nint window, uint message, nint w, ref CopyData l, uint flags, uint milliseconds, out nint result);

    private static nint Window => FindWindowW("DummyRainWClass", "Rainmeter control window");

    public static bool Open => OperatingSystem.IsWindows() && Window != 0;

    /// <summary>False: Rainmeter is closed, or does not answer.</summary>
    public static bool Send(string command)
    {
        nint window = Window;
        if (window == 0)
        {
            return false;
        }
        nint text = Marshal.StringToHGlobalUni(command);
        try
        {
            var data = new CopyData { Kind = 1, Size = (command.Length + 1) * 2, Text = text };
            // WM_COPYDATA; it gives up on a program that hangs
            return SendMessageTimeoutW(window, 0x4A, 0, ref data, 2, 3000, out _) != 0;
        }
        finally
        {
            Marshal.FreeHGlobal(text);
        }
    }
}

/// <summary>
/// Keeps the pieces on the desktop equal to the ones of the editor. Works on its own thread; when changes come faster than
/// Rainmeter takes them, only the last one of each piece is sent.
/// </summary>
public sealed class LiveBoard : IDisposable
{
    private sealed record Change(Board Board, Piece? Piece, Scene? Scene, bool Files, bool New);

    private readonly ConcurrentDictionary<int, Change> _waiting = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private readonly string _skins;
    private readonly string _data;
    private readonly Func<string, bool> _send;
    private volatile bool _stop;
    private volatile Board? _last;
    private int _busy;

    public string? Problem { get; private set; }

    public LiveBoard(string rainmeterData, string skinsFolder, Func<string, bool> send)
    {
        _data = rainmeterData;
        _skins = Path.Combine(skinsFolder, "SensorPlus");
        _send = send;
        _thread = new Thread(Run) { IsBackground = true, Name = "Rainmeter" };
        _thread.Start();
    }

    public bool Idle => _waiting.IsEmpty && Volatile.Read(ref _busy) == 0;

    /// <summary>The piece was moved: only its place is sent.</summary>
    public void Move(Board board, Piece p) => Put(p.Slot, new Change(board.Copy(), p.Copy(), null, false, false));

    /// <summary>The piece shows something else, or is new.</summary>
    public void Show(Board board, Piece p, Scene scene, bool isNew = false) => Put(p.Slot, new Change(board.Copy(), p.Copy(), scene, true, isNew));

    public void Remove(Board board, int slot) => Put(slot, new Change(board.Copy(), null, null, false, false));

    private void Put(int slot, Change c)
    {
        _last = c.Board;
        _waiting.AddOrUpdate(slot, c, (_, before) => c.Piece == null || c.Files ? c with { New = c.New || (before.New && c.Piece != null) || (before.Piece == null && c.Piece != null) }
            : before.Piece == null ? c : before with { Piece = c.Piece, Board = c.Board });
        _wake.Set();
    }

    private void Run()
    {
        DateTime? changed = null;
        while (!_stop)
        {
            _wake.WaitOne(changed == null ? Timeout.Infinite : 1500);
            Interlocked.Exchange(ref _busy, 1);
            bool some = false;
            bool drawn = false;
            foreach (int slot in _waiting.Keys.ToList())
            {
                if (_waiting.TryRemove(slot, out Change? c))
                {
                    some = true;
                    drawn |= c.Files;
                    try
                    {
                        Do(slot, c);
                        Problem = null;
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        Problem = e.Message;
                    }
                }
            }
            if (drawn)
            {
                Stack();
            }
            if (some)
            {
                changed = DateTime.UtcNow;
            }
            else if (changed is { } t && DateTime.UtcNow - t > TimeSpan.FromSeconds(1))
            {
                // nothing more for a while: the layout "Sensor Plus" takes what is on the desktop now
                changed = null;
                Remember();
            }
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    private void Do(int slot, Change c)
    {
        string config = '"' + Dashboard.Config(slot) + '"';
        if (c.Piece is not { } p)
        {
            _send("!DeactivateConfig " + config);
            return;
        }
        if (c.Files && c.Scene != null)
        {
            Dictionary<string, byte[]> files = Skin.Files(p, c.Scene);
            Dashboard.Write(_skins, files);
            if (c.New)
            {
                _send($"!ActivateConfig {config} \"{Dashboard.File}\"");
            }
            // also after opening it: one taken away and put back at once is still open, with what it showed before
            _send("!Refresh " + config);
            Skin.Sweep(Path.Combine(_skins, "Pieces", slot.ToString("00")), files.Keys);
            if (c.New)
            {
                foreach (string bang in new[] { "SnapEdges 0", "KeepOnScreen 0", "ClickThrough 0", "Draggable " + (c.Board.Locked ? 0 : 1) })
                {
                    _send($"!{bang} {config}");
                }
            }
        }
        _send($"!Move {c.Board.Left + p.X} {c.Board.Top + p.Y} {config}");
    }

    /// <summary>Rainmeter puts the last one it is told about under all the others: from the front to the back.</summary>
    private void Stack()
    {
        foreach (Piece p in _last!.Pieces.OrderByDescending(Dashboard.Order))
        {
            _send($"!ZPos {Dashboard.Level} \"{Dashboard.Config(p.Slot)}\"");
        }
    }

    private void Remember()
    {
        try
        {
            Dashboard.Remember(_data, _last!);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Problem = e.Message;
        }
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        _thread.Join(4000);
    }
}

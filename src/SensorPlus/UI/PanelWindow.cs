using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using SensorPlus.Boards;
using SensorPlus.Core;
using SkiaSharp;

namespace SensorPlus.UI;

/// <summary>
/// The dashboard shown by Sensor Plus itself, on the monitor chosen: nothing else has to be installed. It goes away when the monitor is
/// disconnected and comes back with it.
/// </summary>
internal sealed class BoardPanel : IDisposable
{
    private readonly MainWindow _main;
    private readonly Painter _painter;
    private readonly Scenery _scenes = new();
    private PanelWindow? _window;
    private Board? _board;
    private IReadOnlyList<SensorState> _all = [];
    private string _signature = "";

    public BoardPanel(MainWindow main)
    {
        _main = main;
        _painter = new Painter { Past = main.History, Music = Sound.Bands, Volume = Sound.Volume };
    }

    public bool On => _board != null;

    /// <summary>False: on, but its monitor is not connected.</summary>
    public bool Visible => _window != null;

    public void Show(Board board)
    {
        _board = board.Copy();
        _signature = "";
        Place();
    }

    public void Hide()
    {
        _board = null;
        Close();
    }

    public void Values(IReadOnlyList<SensorState> all)
    {
        _all = all;
        _painter.Values(all);
        if (_board != null)
        {
            Place();
        }
    }

    public static List<Area> Monitors(Window w) => w.Screens.All.OrderByDescending(s => s.IsPrimary)
        .Select(s => new Area(s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height)).ToList();

    private void Place()
    {
        if (_all.Count == 0 || _board is not { } b)
        {
            return;
        }
        if (!Displays.Follow(b, Monitors(_main)))
        {
            Close();
            return;
        }
        string signature = b.Write() + L.English + string.Join('\n', _all.Where(x => x.Value.HasValue).Select(x => x.Raw.Id + x.Name));
        if (signature != _signature)
        {
            _signature = signature;
            _scenes.Make(b, _all, L.English, _painter);
        }
        // Explorer closes with it the windows that belong to the desktop: made again
        if (_window is { Alive: false })
        {
            Close();
        }
        if (_window == null)
        {
            _window = new PanelWindow(_painter);
        }
        _window.Put(b, _scenes);
    }

    private void Close()
    {
        PanelWindow? w = _window;
        _window = null;
        w?.Close();
    }

    public void Dispose() => Hide();
}

internal sealed class PanelWindow : Window
{
    private readonly PanelView _view;
    private readonly DispatcherTimer _timer = new();
    private PixelRect _place;
    private bool _onTop;
    private bool _gone;
    private bool? _through;

    public PanelWindow(Painter painter)
    {
        _view = new PanelView(painter);
        Title = "Sensor Plus - Panel";
        SystemDecorations = SystemDecorations.None;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Content = _view;
        _timer.Tick += (_, _) =>
        {
            Through();
            _view.InvalidateVisual();
        };
        Closed += (_, _) =>
        {
            _gone = true;
            _timer.Stop();
        };
        // a panel is closed only by the program
        Closing += (_, e) => e.Cancel = false;
        ScalingChanged += (_, _) => Measure();
    }

    private nint Handle => TryGetPlatformHandle()?.Handle ?? 0;

    public bool Alive => !_gone && (!OperatingSystem.IsWindows() || !IsVisible || IsWindow(Handle));

    public void Put(Board b, Scenery scenes)
    {
        // no more than the room the pieces take: the rest of the desktop is left alone. A dark one is the whole area
        PixelRect all = new(0, 0, b.Width, b.Height);
        PixelRect box = b.Dark || b.Pieces.Count == 0 ? all
            : b.Pieces.Select(p => new PixelRect(p.X, p.Y, scenes[p.Slot].PixelWidth, scenes[p.Slot].PixelHeight)).Aggregate((x, y) => x.Union(y)).Intersect(all);
        _view.Set(b, scenes, box.Position);
        var place = new PixelRect(b.Left + box.X, b.Top + box.Y, Math.Max(1, box.Width), Math.Max(1, box.Height));
        bool moved = place != _place;
        _place = place;
        bool lively = b.Pieces.Any(p => p.Kind is PieceKind.Fan or PieceKind.Music);
        _timer.Interval = TimeSpan.FromMilliseconds(lively ? 40 : 100);
        if (!IsVisible)
        {
            Position = place.Position;
            Show();
            Measure();
            Attach(b.OnTop);
            _timer.Start();
        }
        else if (moved)
        {
            Measure();
        }
        if (_onTop != b.OnTop)
        {
            Attach(b.OnTop);
        }
    }

    private void Measure()
    {
        Position = _place.Position;
        double k = RenderScaling;
        (Width, Height) = (_place.Width / k, _place.Height / k);
        if (OperatingSystem.IsWindows() && Handle != 0)
        {
            SetWindowPos(Handle, 0, _place.X, _place.Y, _place.Width, _place.Height, NoActivate | NoOrder);
        }
    }

    private const uint NoActivate = 0x10;
    private const uint NoOrder = 0x4;
    private const uint NoMove = 0x3;

    /// <summary>
    /// On the desktop, under the other windows, or in front of all. The desktop owns it: this way it stays also when Windows shows the desktop.
    /// </summary>
    private void Attach(bool onTop)
    {
        _onTop = onTop;
        if (!OperatingSystem.IsWindows() || Handle == 0)
        {
            return;
        }
        // tool window: out of Alt+Tab; no activate: it never takes the keyboard
        SetWindowLongPtrW(Handle, -20, GetWindowLongPtrW(Handle, -20) | 0x80 | 0x08000000 | 0x80000);
        SetWindowLongPtrW(Handle, -8, onTop ? 0 : FindWindowW("Progman", null));
        SetWindowPos(Handle, onTop ? -1 : -2, 0, 0, 0, 0, NoActivate | NoMove);
        if (!onTop)
        {
            SetWindowPos(Handle, 1, 0, 0, 0, 0, NoActivate | NoMove);
        }
        _through = null;
    }

    /// <summary>Clicks go to what is behind, except on the volume.</summary>
    private void Through()
    {
        if (!OperatingSystem.IsWindows() || Handle == 0 || !GetCursorPos(out Mouse m))
        {
            return;
        }
        bool through = !_view.OnVolume(m.X - _place.X, m.Y - _place.Y);
        if (through != _through)
        {
            _through = through;
            nint style = GetWindowLongPtrW(Handle, -20);
            SetWindowLongPtrW(Handle, -20, through ? style | 0x20 : style & ~(nint)0x20);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Mouse
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool IsWindow(nint window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowW(string? type, string? title);

    [DllImport("user32.dll")]
    private static extern nint GetWindowLongPtrW(nint window, int index);

    [DllImport("user32.dll")]
    private static extern nint SetWindowLongPtrW(nint window, int index, nint value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Mouse at);
}

internal sealed class PanelView(Painter painter) : Control
{
    private Board _board = new();
    private Scenery _scenes = new();
    private PixelPoint _from;
    private WriteableBitmap? _frame;
    private DateTime _drawn = DateTime.UtcNow;

    public void Set(Board board, Scenery scenes, PixelPoint from)
    {
        (_board, _scenes, _from) = (board, scenes, from);
        InvalidateVisual();
    }

    public override void Render(DrawingContext g)
    {
        double density = VisualRoot?.RenderScaling ?? 1;
        var size = new PixelSize(Math.Max(1, (int)Math.Round(Bounds.Width * density)), Math.Max(1, (int)Math.Round(Bounds.Height * density)));
        if (_frame == null || _frame.PixelSize != size)
        {
            _frame?.Dispose();
            _frame = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        }
        DateTime now = DateTime.UtcNow;
        double seconds = Math.Min(.2, (now - _drawn).TotalSeconds);
        _drawn = now;
        painter.Step(seconds);
        using (ILockedFramebuffer f = _frame.Lock())
        {
            using SKSurface surface = SKSurface.Create(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul), f.Address, f.RowBytes);
            SKCanvas c = surface.Canvas;
            c.Clear(_board.Dark ? new SKColor(5, 8, 14) : SKColors.Transparent);
            c.Translate(-_from.X, -_from.Y);
            foreach (Piece p in _board.Pieces.OrderBy(Core.Dashboard.Order))
            {
                c.Save();
                c.Translate(p.X, p.Y);
                painter.Draw(c, _scenes[p.Slot], seconds);
                c.Restore();
            }
            c.Flush();
        }
        g.DrawImage(_frame, new Rect(Bounds.Size));
    }

    /// <summary>The volume piece under a point of the window, and how far along its bar.</summary>
    private (Piece Piece, double Part)? Volume(double x, double y)
    {
        foreach (Piece p in _board.Pieces.Where(p => p.Kind == PieceKind.Volume))
        {
            Scene s = _scenes[p.Slot];
            (double px, double py) = (x + _from.X - p.X, y + _from.Y - p.Y);
            if (px >= 0 && py >= 0 && px < s.PixelWidth && py < s.PixelHeight)
            {
                SKRect bar = s.Elements.OfType<VolumeBar>().First().Place;
                return (p, (px / s.Scale - bar.Left) / bar.Width);
            }
        }
        return null;
    }

    public bool OnVolume(double x, double y) => Volume(x, y) != null;

    private (Piece, double Part)? At(PointerEventArgs e)
    {
        double density = VisualRoot?.RenderScaling ?? 1;
        Point p = e.GetPosition(this);
        return Volume(p.X * density, p.Y * density);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (At(e) is { } v && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            if (v.Part is >= -.03 and <= 1.03)
            {
                Sound.Set(v.Part);
            }
            else if (v.Part < 0)
            {
                Sound.Mute();
            }
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (At(e) != null)
        {
            Sound.Change(e.Delta.Y > 0 ? .02 : -.02);
        }
    }
}

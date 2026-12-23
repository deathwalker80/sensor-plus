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
    private int _signature;
    private string _made = "";
    private Motion _motion;
    private bool _calm;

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
        _made = _board.Write();
        _signature = 0;
        Place();
    }

    /// <summary>How the pieces move; calm while a game runs: they change only with the readings.</summary>
    public void Move(Motion motion, bool calm)
    {
        (_motion, _calm) = (motion, calm);
        if (_window != null)
        {
            Place();
        }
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
        // the board itself changes only through Show, or when its monitor does
        var mark = new HashCode();
        mark.Add((b.Left, b.Top, b.Width, b.Height, L.English));
        mark.Add(_made);
        foreach (SensorState x in _all)
        {
            if (x.Value.HasValue)
            {
                mark.Add(x.Raw.Id);
                mark.Add(x.Name);
            }
        }
        int signature = mark.ToHashCode();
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
        _window.Put(b, _scenes, _calm ? Motion.Still : _motion);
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
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private readonly Painter _painter;
    private Motion _motion;
    private double _last;
    private bool _volume;
    private PixelRect _place;
    private bool _onTop;
    private bool _gone;
    private bool? _through;

    public PanelWindow(Painter painter)
    {
        _painter = painter;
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
        _timer.Tick += (_, _) => Turn();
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

    public void Put(Board b, Scenery scenes, Motion motion)
    {
        // no more than the room the pieces take: the rest of the desktop is left alone. A dark one is the whole area
        PixelRect all = new(0, 0, b.Width, b.Height);
        PixelRect box = b.Dark || b.Pieces.Count == 0 ? all
            : b.Pieces.Select(p => new PixelRect(p.X, p.Y, scenes[p.Slot].PixelWidth, scenes[p.Slot].PixelHeight)).Aggregate((x, y) => x.Union(y)).Intersect(all);
        _view.Set(b, scenes, box.Position);
        var place = new PixelRect(b.Left + box.X, b.Top + box.Y, Math.Max(1, box.Width), Math.Max(1, box.Height));
        bool moved = place != _place;
        _place = place;
        (_motion, _volume) = (motion, b.Pieces.Any(p => p.Kind == PieceKind.Volume));
        if (!IsVisible)
        {
            Position = place.Position;
            Show();
            Measure();
            Attach(b.OnTop);
        }
        else if (moved)
        {
            Measure();
        }
        if (_onTop != b.OnTop)
        {
            Attach(b.OnTop);
        }
        _view.Awake();
        Turn();
    }

    /// <summary>Looks at the pieces whose time has come, and sleeps until the next one: with nothing that moves, until the next reading.</summary>
    private void Turn()
    {
        _timer.Stop();
        if (_gone)
        {
            return;
        }
        if (_volume || _through == null)
        {
            Through();
        }
        double now = _clock.Elapsed.TotalSeconds;
        _painter.Step(now - _last);
        _last = now;
        double next = _view.Turn(now, _motion);
        if (double.IsFinite(next))
        {
            _timer.Interval = TimeSpan.FromSeconds(Math.Max(.01, next - _clock.Elapsed.TotalSeconds));
            _timer.Start();
        }
    }

    private void Measure()
    {
        Position = _place.Position;
        double k = RenderScaling;
        _view.Arrange(k);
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

/// <summary>One piece on the panel. Its picture is painted again only when it has something else to show.</summary>
internal sealed class PieceView : Control
{
    private readonly Painter _painter;
    private readonly WriteableBitmap _frame;

    public Scene Scene { get; }
    public double Due { get; set; }

    public PieceView(Painter painter, Scene scene)
    {
        (_painter, Scene) = (painter, scene);
        _frame = new WriteableBitmap(new PixelSize(Math.Max(1, scene.PixelWidth), Math.Max(1, scene.PixelHeight)), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
    }

    public void Turn(double now, Motion motion)
    {
        if (_painter.Look(Scene, motion))
        {
            using (ILockedFramebuffer f = _frame.Lock())
            {
                using SKSurface surface = SKSurface.Create(new SKImageInfo(f.Size.Width, f.Size.Height, SKColorType.Bgra8888, SKAlphaType.Premul), f.Address, f.RowBytes);
                surface.Canvas.Clear(SKColors.Transparent);
                _painter.Paint(surface.Canvas, Scene);
                surface.Canvas.Flush();
            }
            InvalidateVisual();
            Pulse.Soon();
        }
        Due = now + (_painter.Next(Scene, motion) ?? double.PositiveInfinity);
    }

    public override void Render(DrawingContext g) => g.DrawImage(_frame, new Rect(Bounds.Size));

    public void Release() => _frame.Dispose();
}

internal sealed class PanelView(Painter painter) : Canvas
{
    private Board _board = new();
    private Scenery _scenes = new();
    private PixelPoint _from;
    private double _density = 1;

    public void Set(Board board, Scenery scenes, PixelPoint from)
    {
        (_board, _scenes, _from) = (board, scenes, from);
        Background = board.Dark ? new SolidColorBrush(Color.FromRgb(5, 8, 14)) : null;
        List<Scene> wanted = board.Pieces.OrderBy(Core.Dashboard.Order).Select(p => scenes[p.Slot]).ToList();
        if (!wanted.SequenceEqual(Children.OfType<PieceView>().Select(v => v.Scene)))
        {
            Dictionary<Scene, PieceView> old = Children.OfType<PieceView>().ToDictionary(v => v.Scene);
            Children.Clear();
            foreach (Scene s in wanted)
            {
                Children.Add(old.Remove(s, out PieceView? v) ? v : new PieceView(painter, s));
            }
            foreach (PieceView gone in old.Values)
            {
                // the compositor may still be showing it
                Dispatcher.UIThread.Post(gone.Release, DispatcherPriority.Background);
            }
        }
        Arrange(_density);
        Pulse.Soon();
    }

    /// <summary>One point of a picture on one point of the monitor, whatever its scale.</summary>
    public void Arrange(double density)
    {
        _density = density;
        foreach ((Piece p, PieceView v) in _board.Pieces.OrderBy(Core.Dashboard.Order).Zip(Children.OfType<PieceView>()))
        {
            (v.Width, v.Height) = (v.Scene.PixelWidth / density, v.Scene.PixelHeight / density);
            SetLeft(v, (p.X - _from.X) / density);
            SetTop(v, (p.Y - _from.Y) / density);
        }
    }

    public void Awake()
    {
        foreach (PieceView v in Children.OfType<PieceView>())
        {
            v.Due = 0;
        }
    }

    /// <summary>When the next look is due.</summary>
    public double Turn(double now, Motion motion)
    {
        double next = double.PositiveInfinity;
        foreach (Control c in Children)
        {
            var v = (PieceView)c;
            if (v.Due <= now + .004)
            {
                v.Turn(now, motion);
            }
            next = Math.Min(next, v.Due);
        }
        return next;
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
        Point p = e.GetPosition(this);
        return Volume(p.X * _density, p.Y * _density);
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

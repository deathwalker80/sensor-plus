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

/// <summary>The dashboard as it is on the monitor, in motion: pieces are chosen, dragged and resized here.</summary>
internal sealed class BoardCanvas : Control
{
    private const double Grip = 7;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(80) };
    private readonly Scenery _scenes = new();
    private Board _board = new();
    private IReadOnlyList<SensorState> _all = [];
    private WriteableBitmap? _frame;
    private SKImage? _back;
    private DateTime _drawn = DateTime.UtcNow;
    private int? _over;
    private int? _onCross;
    private (Point From, Piece Piece, Piece Before, bool Size)? _drag;
    private readonly List<(bool Vertical, double At)> _guides = [];

    public Painter Painter { get; } = new();
    public int? Chosen { get; private set; }
    public bool Dragging => _drag != null;

    /// <summary>False: only looked at.</summary>
    public bool Editable { get; init; } = true;

    /// <summary>The user picked another piece, or none.</summary>
    public event Action? Picked;

    /// <summary>A drag goes on (false) or ended (true).</summary>
    public event Action<Piece, bool>? Moved;

    /// <summary>The cross of a piece was pressed.</summary>
    public event Action<Piece>? Crossed;

    /// <summary>The right button, on a piece or on none, with the place in points of the board.</summary>
    public event Action<Piece?, Point>? Asked;

    /// <summary>Just before a drag changes something.</summary>
    public event Action? Starting;

    public BoardCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        _timer.Tick += (_, _) =>
        {
            if (IsEffectivelyVisible && TopLevel.GetTopLevel(this) is Window { WindowState: not WindowState.Minimized } w)
            {
                // behind another window, or beside the one in use, a look a second is enough
                _timer.Interval = TimeSpan.FromMilliseconds(w.IsActive ? 80 : 1000);
                InvalidateVisual();
            }
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
    }

    protected override Size MeasureOverride(Size room)
    {
        double w = double.IsFinite(room.Width) ? room.Width : 900;
        double h = double.IsFinite(room.Height) ? room.Height : w;
        double k = Math.Min(w / _board.Width, h / _board.Height);
        return new Size(_board.Width * k, _board.Height * k);
    }

    private double Zoom => Bounds.Width / _board.Width;

    public void Show(Board board, IReadOnlyList<SensorState> all)
    {
        bool shape = board.Width * _board.Height != _board.Width * board.Height;
        _board = board;
        _all = all;
        if (Chosen is { } c && board.Pieces.All(p => p.Slot != c))
        {
            Choose(null);
        }
        Scenes();
        if (shape)
        {
            InvalidateMeasure();
        }
        InvalidateVisual();
    }

    public void Values(IReadOnlyList<SensorState> all)
    {
        _all = all;
        Painter.Values(all);
    }

    /// <summary>Picture behind the pieces; null for a plain dark one.</summary>
    public void Background(string? file)
    {
        _back?.Dispose();
        _back = null;
        if (file != null)
        {
            try
            {
                using SKBitmap? full = SKBitmap.Decode(file);
                if (full != null)
                {
                    float k = Math.Max(1280f / full.Width, 1280f / full.Height * _board.Height / _board.Width);
                    using SKBitmap small = k < 1 ? full.Resize(new SKImageInfo((int)(full.Width * k), (int)(full.Height * k)), SKFilterQuality.High) : full.Copy();
                    _back = SKImage.FromBitmap(small);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NullReferenceException)
            {
                _back = null;
            }
        }
        InvalidateVisual();
    }

    public void Choose(int? slot)
    {
        if (Chosen != slot)
        {
            Chosen = slot;
            Picked?.Invoke();
            InvalidateVisual();
        }
    }

    /// <summary>Shows which one it is, without choosing it: the mouse is on its name in the list.</summary>
    public void Point(int? slot)
    {
        _over = slot;
        InvalidateVisual();
    }

    /// <summary>A piece just made follows the mouse until it is let go.</summary>
    public void Grab(Piece p, Point at) => _drag = (at, p, p.Copy(), false);

    /// <summary>The same place, in points of the board.</summary>
    public (int X, int Y) OnBoard(Point p) => ((int)Math.Round(p.X / Zoom), (int)Math.Round(p.Y / Zoom));

    public Scene SceneOf(Piece p)
    {
        Scenes();
        return _scenes[p.Slot];
    }

    private void Scenes() => _scenes.Make(_board, _all, L.English, Painter);

    public Rect Place(Piece p)
    {
        Scene s = _scenes[p.Slot];
        double k = Zoom;
        return new Rect(p.X * k, p.Y * k, s.PixelWidth * k, s.PixelHeight * k);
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
        double seconds = Math.Min(1, (now - _drawn).TotalSeconds);
        _drawn = now;
        Painter.Step(seconds);
        using (ILockedFramebuffer f = _frame.Lock())
        {
            using SKSurface surface = SKSurface.Create(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul), f.Address, f.RowBytes);
            SKCanvas c = surface.Canvas;
            Floor(c, size);
            c.Scale((float)(Zoom * density));
            foreach (Piece p in _board.Pieces.OrderBy(p => p.Kind != PieceKind.Panel))
            {
                c.Save();
                c.Translate(p.X, p.Y);
                Painter.Draw(c, _scenes[p.Slot]);
                c.Restore();
            }
            c.Flush();
        }
        g.DrawImage(_frame, new Rect(Bounds.Size));
        // above the picture: the piece under the mouse, the chosen one with its grip, the lines it snaps to
        if (_over is { } o && o != Chosen && _board.Pieces.FirstOrDefault(p => p.Slot == o) is { } over)
        {
            g.DrawRectangle(null, new Pen(new SolidColorBrush(Colors.White, .45)), Place(over).Inflate(1).Deflate(.5), 5, 5);
        }
        if (Chosen is { } chosen && _board.Pieces.FirstOrDefault(p => p.Slot == chosen) is { } it)
        {
            Rect r = Place(it).Inflate(1).Deflate(.5);
            g.DrawRectangle(new SolidColorBrush(Color.Parse("#2D7FF9"), .07), new Pen(Look.Accent, 1.5), r, 5, 5);
            g.DrawEllipse(Brushes.White, new Pen(Look.Accent, 2), Corner(it), 5, 5);
        }
        if (Editable && _drag == null)
        {
            foreach (Piece p in _board.Pieces.Where(p => p.Slot == _over || p.Slot == Chosen))
            {
                Point x = Cross(p);
                g.DrawEllipse(new SolidColorBrush(Color.Parse(p.Slot == _onCross ? "#E5484D" : "#30363D")), new Pen(Brushes.White, 1.5), x, 9, 9);
                var line = new Pen(Brushes.White, 1.8, null, PenLineCap.Round);
                g.DrawLine(line, x + new Point(-3.2, -3.2), x + new Point(3.2, 3.2));
                g.DrawLine(line, x + new Point(-3.2, 3.2), x + new Point(3.2, -3.2));
            }
        }
        var guide = new Pen(new SolidColorBrush(Color.Parse("#FF5FA2"), .9), 1, new DashStyle([4, 3], 0));
        foreach ((bool vertical, double at) in _guides)
        {
            double z = Math.Round(at * Zoom) + .5;
            g.DrawLine(guide, vertical ? new Point(z, 0) : new Point(0, z), vertical ? new Point(z, Bounds.Height) : new Point(Bounds.Width, z));
        }
    }

    private void Floor(SKCanvas c, PixelSize size)
    {
        var all = new SKRect(0, 0, size.Width, size.Height);
        if (_board.Dark)
        {
            c.Clear(new SKColor(5, 8, 14));
            return;
        }
        if (_back is { } b)
        {
            // as Windows fills: whole monitor covered, the rest cut
            float k = Math.Max(all.Width / b.Width, all.Height / b.Height);
            float w = b.Width * k;
            float h = b.Height * k;
            using var p = new SKPaint { FilterQuality = SKFilterQuality.Medium };
            c.DrawImage(b, SKRect.Create((all.Width - w) / 2, (all.Height - h) / 2, w, h), p);
            return;
        }
        using var paint = new SKPaint();
        using SKShader dark = SKShader.CreateRadialGradient(new SKPoint(all.MidX, all.Height * 1.1f), all.Width * .7f, [new SKColor(16, 26, 44), new SKColor(6, 9, 17)], SKShaderTileMode.Clamp);
        paint.Shader = dark;
        c.DrawRect(all, paint);
    }

    private Point Corner(Piece p)
    {
        Rect r = Place(p);
        // inside the picture also for a piece that goes over its edge
        return new Point(Math.Min(r.Right, Bounds.Width - 6), Math.Min(r.Bottom, Bounds.Height - 6));
    }

    /// <summary>Where the cross is: top right, or top left on a piece so low that the grip is there.</summary>
    internal Point Cross(Piece p)
    {
        Rect r = Place(p);
        double y = Math.Clamp(r.Top, 11, Math.Max(11, Bounds.Height - 11));
        Point grip = Corner(p);
        double x = Math.Clamp(r.Right, 11, Math.Max(11, Bounds.Width - 11));
        return new Point(Math.Abs(grip.Y - y) < 18 && Math.Abs(grip.X - x) < 18 ? Math.Clamp(r.Left, 11, Math.Max(11, Bounds.Width - 11)) : x, y);
    }

    /// <summary>The piece whose cross is under the mouse: only of those that show one.</summary>
    internal Piece? OnCross(Point p) => _board.Pieces.Where(x => x.Slot == Chosen || x.Slot == _over).OrderBy(x => x.Slot != Chosen)
        .FirstOrDefault(x => Math.Abs(Cross(x).X - p.X) <= 10 && Math.Abs(Cross(x).Y - p.Y) <= 10);

    private Piece? At(Point p)
    {
        // the smallest one under the point: a planet does not hide the ring on it; panels last
        return _board.Pieces.Where(x => Place(x).Inflate(2).Contains(p)).OrderBy(x => x.Kind == PieceKind.Panel).ThenBy(x => Place(x).Width * Place(x).Height).FirstOrDefault();
    }

    private bool OnCorner(Point p, out Piece it)
    {
        it = _board.Pieces.FirstOrDefault(x => x.Slot == Chosen)!;
        return it != null && Math.Abs(Corner(it).X - p.X) <= Grip + 2 && Math.Abs(Corner(it).Y - p.Y) <= Grip + 2;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        PointerPointProperties button = e.GetCurrentPoint(this).Properties;
        if (Editable && button.IsRightButtonPressed && _drag == null)
        {
            Focus();
            Point at = e.GetPosition(this);
            Piece? it = At(at);
            Choose(it?.Slot);
            Asked?.Invoke(it, at);
            e.Handled = true;
        }
        else if (Editable && button.IsLeftButtonPressed)
        {
            Focus();
            Press(e.GetPosition(this));
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!Editable)
        {
            return;
        }
        Point p = e.GetPosition(this);
        if (_drag != null)
        {
            Drag(p, e.KeyModifiers.HasFlag(KeyModifiers.Alt));
            return;
        }
        if (OnCross(p) is { } crossed)
        {
            _onCross = crossed.Slot;
            Cursor = new Cursor(StandardCursorType.Hand);
            return;
        }
        _onCross = null;
        bool corner = OnCorner(p, out _);
        Piece? over = At(p);
        _over = over?.Slot;
        Cursor = new Cursor(corner ? StandardCursorType.BottomRightCorner : over != null ? StandardCursorType.SizeAll : StandardCursorType.Arrow);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _over = _onCross = null;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        Drop();
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        Drop();
    }

    internal void Press(Point p)
    {
        if (OnCross(p) is { } crossed)
        {
            _over = _onCross = null;
            Crossed?.Invoke(crossed);
            return;
        }
        if (OnCorner(p, out Piece held))
        {
            _drag = (p, held, held.Copy(), true);
            Starting?.Invoke();
            return;
        }
        Piece? it = At(p);
        // a click inside the chosen one keeps it: overlapping pieces can be dragged after being chosen
        if (Chosen is { } c && _board.Pieces.FirstOrDefault(x => x.Slot == c) is { } now && now != it && Place(now).Contains(p) && it?.Kind == PieceKind.Panel)
        {
            it = now;
        }
        Choose(it?.Slot);
        if (it != null)
        {
            _drag = (p, it, it.Copy(), false);
            Starting?.Invoke();
        }
    }

    internal void Drag(Point p, bool free)
    {
        if (_drag is not { } d)
        {
            return;
        }
        _guides.Clear();
        double dx = (p.X - d.From.X) / Zoom;
        double dy = (p.Y - d.From.Y) / Zoom;
        if (d.Size)
        {
            Resize(d.Piece, d.Before, dx, dy);
        }
        else
        {
            int x = (int)Math.Round(d.Before.X + dx);
            int y = (int)Math.Round(d.Before.Y + dy);
            if (!free)
            {
                Scene s = _scenes[d.Piece.Slot];
                List<Rect> others = _board.Pieces.Where(o => o != d.Piece).Select(o => new Rect(o.X, o.Y, _scenes[o.Slot].PixelWidth, _scenes[o.Slot].PixelHeight)).ToList();
                x = Snap(x, s.PixelWidth, others.SelectMany(o => new[] { o.X, o.Center.X, o.Right }).Append(_board.Width / 2.0), true);
                y = Snap(y, s.PixelHeight, others.SelectMany(o => new[] { o.Y, o.Center.Y, o.Bottom }).Append(_board.Height / 2.0), false);
            }
            d.Piece.X = Math.Clamp(x, -_scenes[d.Piece.Slot].PixelWidth + 20, _board.Width - 20);
            d.Piece.Y = Math.Clamp(y, -_scenes[d.Piece.Slot].PixelHeight + 20, _board.Height - 10);
        }
        Moved?.Invoke(d.Piece, false);
        InvalidateVisual();
    }

    /// <summary>To the edges and the middle of the other pieces, and to the middle of the monitor.</summary>
    private int Snap(int at, int size, IEnumerable<double> lines, bool vertical)
    {
        double near = 6 / Zoom;
        (double Gap, double Line)? best = null;
        foreach (double line in lines)
        {
            foreach (double mine in new[] { at, at + size / 2.0, at + size })
            {
                double gap = line - mine;
                if (Math.Abs(gap) < near && (best == null || Math.Abs(gap) < Math.Abs(best.Value.Gap)))
                {
                    best = (gap, line);
                }
            }
        }
        if (best is not { } b)
        {
            return at;
        }
        _guides.Add((vertical, b.Line));
        return (int)Math.Round(at + b.Gap);
    }

    private void Resize(Piece p, Piece before, double dx, double dy)
    {
        (int w, int h) = Maker.Own(p.Kind);
        double k = before.Scale / 100.0;
        if (Maker.Stretches(p.Kind))
        {
            p.Width = (int)Math.Clamp(Math.Round((before.Width > 0 ? before.Width : w) + dx / k), 60, 4000);
            if (p.Kind != PieceKind.Bar)
            {
                p.Height = (int)Math.Clamp(Math.Round((before.Height > 0 ? before.Height : h) + dy / k), 30, 4000);
            }
        }
        else
        {
            Rect r = Place(before);
            double was = Math.Max(1, r.Width / Zoom + r.Height / Zoom);
            p.Scale = (int)Math.Clamp(Math.Round(before.Scale * (was + dx + dy) / was / 5) * 5, 40, 300);
        }
        Scenes();
    }

    internal void Drop()
    {
        if (_drag is not { } d)
        {
            return;
        }
        _drag = null;
        _guides.Clear();
        Moved?.Invoke(d.Piece, true);
        InvalidateVisual();
    }
}

namespace SensorPlus.Core;

/// <summary>
/// Dashboards to start from. Each is drawn for six shapes of monitor, then made larger or smaller to fill the real one.
/// On a full size desktop it stays a strip at the bottom instead.
/// </summary>
public static class BoardModels
{
    public const int Width = 1920;
    public const int Height = 480;

    public static readonly string[] Names = ["planet", "gauges", "minimal", "empty"];

    private static readonly (int Width, int Height)[] Shapes = [(1920, 480), (1280, 480), (1024, 600), (480, 480), (480, 800), (480, 1920)];

    /// <summary>A monitor for working, not a small one that is there for this.</summary>
    public static bool Desktop(int width, int height) => width >= 1360 && height >= 760;

    /// <summary>The shape nearest to a monitor: the one that leaves the least of it empty.</summary>
    public static (int Width, int Height) Shape(int width, int height) => Desktop(width, height) ? Shapes[0]
        : Shapes.MinBy(s => Math.Abs(Math.Log(width / (double)height) - Math.Log(s.Width / (double)s.Height)));

    public static List<Piece> Make(string name, BoardSensors s, bool english, int width, int height)
    {
        (int w, int h) = Shape(width, height);
        var m = new Drawer(s, english);
        switch (name)
        {
            case "planet":
                m.Planet(w, h);
                break;
            case "gauges":
                m.Gauges(w, h);
                break;
            case "minimal":
                m.Minimal(w, h);
                break;
        }
        double k = Math.Min(width / (double)w, height / (double)h);
        k = Math.Clamp(Desktop(width, height) ? Math.Min(1, k) : k, .4, 3);
        int dx = (int)Math.Round((width - w * k) / 2);
        int dy = (int)Math.Round(Desktop(width, height) ? height - h * k : (height - h * k) / 2);
        foreach (Piece p in m.List)
        {
            Resize(p, k);
            (p.X, p.Y) = ((int)Math.Round(p.X * k) + dx, (int)Math.Round(p.Y * k) + dy);
            if (p.Kind == PieceKind.Planet)
            {
                // cut at its foot: it stands on the lower edge also when some room is left
                p.Y = height - (int)Math.Ceiling(480 * p.Scale / 100.0);
            }
        }
        return m.List;
    }

    /// <summary>Rounded down: a piece never becomes larger than its room.</summary>
    internal static void Resize(Piece p, double k) => p.Scale = (int)Math.Clamp(Math.Floor(p.Scale * k + 1e-6), 40, 300);

    private sealed class Drawer(BoardSensors s, bool english)
    {
        public List<Piece> List { get; } = [];

        private string T(string it, string en) => english ? en : it;

        private void Add(PieceKind k, int x, int y, int scale = 100, Action<Piece>? more = null)
        {
            var p = new Piece { Kind = k, X = x, Y = y, Scale = scale };
            more?.Invoke(p);
            List.Add(p);
        }

        private void Fans(int x1, int y1, int x2, int y2, int scale = 100)
        {
            if (s.Fan != null)
            {
                Add(PieceKind.Fan, x1, y1, scale, p => (p.Sensor, p.Label) = (s.Fan, T("Ventola", "Fan")));
            }
            if (s.Pump != null)
            {
                Add(PieceKind.Fan, x2, y2, scale, p => (p.Sensor, p.Label) = (s.Pump, T("Pompa", "Pump")));
            }
        }

        private void Memory(int x, int y, int step, int width)
        {
            Add(PieceKind.Bar, x, y, 100, p => (p.Sensor, p.Label, p.Width) = ("ram", "RAM", width));
            if (s.VramUsed != null)
            {
                Add(PieceKind.Bar, x, y + step, 100, p => (p.Sensor, p.Label, p.Width) = ("vram", "VRAM", width));
            }
        }

        private void Net(int x, int y, int scale = 100) => Add(PieceKind.Network, x, y, scale, p => p.Label = T("RETE", "NETWORK"));

        /// <summary>Rings in the places given, as many as there are disks. Left: with the texts on the left.</summary>
        private void Disks(int scale, params (int X, int Y, bool Left)[] places)
        {
            for (int i = 0; i < Math.Min(places.Length, s.Disks.Count); i++)
            {
                (int x, int y, bool left) = places[i];
                (string drive, string temperature) = s.Disks[i];
                Add(PieceKind.Ring, x, y, scale, p => (p.Drive, p.Sensor, p.Flip) = (drive, temperature, left));
            }
        }

        private void Globe(int x, int y, int scale = 100) => Add(PieceKind.Planet, x, y, scale, p => (p.Sensor, p.Second) = (s.CpuTemperature, s.GpuTemperature));

        private void Dials(int x1, int y1, int x2, int y2, int scale)
        {
            Add(PieceKind.Gauge, x1, y1, scale, p => (p.Sensor, p.Second, p.Label) = (s.CpuTemperature, s.CpuLoad, s.CpuName));
            if (s.GpuTemperature != null)
            {
                Add(PieceKind.Gauge, x2, y2, scale, p => (p.Sensor, p.Second, p.Label) = (s.GpuTemperature, s.GpuLoad, s.GpuName));
            }
        }

        /// <summary>Numbers with their curve under them.</summary>
        private void Numbers(int columns, int x, int y, int dx, int dy, int scale = 100, int width = 200)
        {
            (string? id, string label)[] values =
            [
                (s.CpuTemperature, "CPU"), (s.CpuLoad, T("CARICO CPU", "CPU LOAD")), (s.CpuPower, T("CONSUMO CPU", "CPU POWER")),
                (s.GpuTemperature, "GPU"), (s.GpuLoad, T("CARICO GPU", "GPU LOAD")), (s.GpuPower, T("CONSUMO GPU", "GPU POWER")),
            ];
            if (columns == 2)
            {
                // CPU on the left, graphics card on the right
                values = [values[0], values[3], values[1], values[4], values[2], values[5]];
            }
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i].id is not { } id || y + i / columns * dy > 4000)
                {
                    continue;
                }
                int left = x + i % columns * dx;
                int top = y + i / columns * dy;
                string label = values[i].label;
                Add(PieceKind.Value, left, top, scale, p => (p.Sensor, p.Label) = (id, label));
                int under = top + 84 * scale / 100;
                Add(PieceKind.Graph, left, under, 100, p => (p.Sensor, p.Width, p.Height, p.Flip) = (id, width, Math.Clamp(dy - 84 * scale / 100 - 16, 30, 60), true));
            }
        }

        /// <summary>Right column of the widest shape.</summary>
        private void Right()
        {
            Add(PieceKind.Panel, 1480, 0, 100, p => (p.Width, p.Height, p.Flip) = (440, 480, true));
            if (s.Fan != null || s.Pump != null)
            {
                Add(PieceKind.Text, 1660, 28, 100, p => p.Label = T("RAFFREDDAMENTO", "COOLING"));
            }
            Fans(1654, 62, 1654, 140);
            Net(1660, 232);
            Add(PieceKind.Music, 1660, 386);
            Add(PieceKind.Volume, 1660, 448);
        }

        public void Planet(int w, int h)
        {
            switch (w, h)
            {
                case (1920, _):
                    Globe(827, 0);
                    Disks(100, (681, 60, true), (628, 173, true), (612, 298, true), (1393, 60, false), (1446, 173, false), (1462, 298, false));
                    Right();
                    break;
                case (1280, _):
                    Globe(240, 0);
                    Disks(100, (94, 60, true), (41, 173, true), (19, 298, true), (806, 60, false), (859, 173, false), (881, 298, false));
                    Fans(1070, 22, 1070, 92, 88);
                    Net(1076, 176, 88);
                    Add(PieceKind.Music, 1084, 318, 84);
                    Add(PieceKind.Volume, 1076, 400, 88);
                    break;
                case (1024, _):
                    Globe(202, 120);
                    Add(PieceKind.Clock, 24, 20, 85);
                    Fans(550, 26, 786, 26);
                    Disks(100, (10, 160, false), (10, 236, false), (10, 312, false), (816, 160, true), (816, 236, true), (816, 312, true));
                    break;
                case (480, 480):
                    Globe(2, 114, 76);
                    Add(PieceKind.Clock, 14, 12, 66);
                    Fans(300, 6, 300, 64, 74);
                    Disks(80, (8, 98, false), (312, 122, true));
                    break;
                case (480, 800):
                    Add(PieceKind.Clock, 90, 24);
                    Disks(100, (32, 146, false), (256, 146, false), (32, 220, false), (256, 220, false), (32, 294, false), (256, 294, false));
                    Fans(28, 374, 252, 374, 96);
                    Globe(2, 432, 76);
                    break;
                default:
                    Add(PieceKind.Clock, 90, 50);
                    Disks(105, (30, 200, false), (256, 200, false), (30, 280, false), (256, 280, false), (30, 360, false), (256, 360, false));
                    Fans(20, 470, 250, 470, 97);
                    Memory(30, 590, 56, 420);
                    Add(PieceKind.Graph, 30, 730, 100, p => (p.Sensor, p.Label, p.Width, p.Height) = (s.CpuTemperature, "CPU", 420, 160));
                    if (s.GpuTemperature != null)
                    {
                        Add(PieceKind.Graph, 30, 920, 100, p => (p.Sensor, p.Label, p.Width, p.Height) = (s.GpuTemperature, "GPU", 420, 160));
                    }
                    Net(75, 1120, 150);
                    Add(PieceKind.Music, 75, 1340, 150);
                    Add(PieceKind.Volume, 75, 1450, 150);
                    Globe(2, 1550, 76);
                    break;
            }
        }

        public void Gauges(int w, int h)
        {
            switch (w, h)
            {
                case (1920, _):
                    Add(PieceKind.Panel, 40, 24, 100, p => (p.Width, p.Height) = (1560, 432));
                    Dials(90, 60, 470, 60, 155);
                    Add(PieceKind.Clock, 890, 56);
                    Memory(890, 200, 62, 300);
                    Add(PieceKind.Graph, 890, 330, 100, p => (p.Sensor, p.Label, p.Width, p.Height) = (s.CpuTemperature, "CPU", 300, 100));
                    Disks(100, (1212, 72, false), (1413, 72, false), (1212, 196, false), (1413, 196, false), (1212, 320, false), (1413, 320, false));
                    Right();
                    break;
                case (1280, _):
                    Dials(16, 66, 364, 66, 155);
                    Add(PieceKind.Clock, 730, 40, 90);
                    Memory(730, 160, 58, 270);
                    Add(PieceKind.Graph, 730, 290, 100, p => (p.Sensor, p.Label, p.Width, p.Height) = (s.CpuTemperature, "CPU", 270, 130));
                    Fans(1040, 30, 1040, 112);
                    Disks(100, (1046, 206, false), (1046, 280, false), (1046, 354, false));
                    break;
                case (1024, _):
                    Dials(20, 14, 390, 14, 165);
                    Add(PieceKind.Clock, 776, 24, 76);
                    Memory(776, 122, 56, 224);
                    Fans(772, 240, 772, 322);
                    Disks(100, (40, 420, false), (280, 420, false), (520, 420, false), (40, 510, false), (280, 510, false), (520, 510, false));
                    Add(PieceKind.Music, 776, 430);
                    Add(PieceKind.Volume, 776, 524);
                    break;
                case (480, 480):
                    Dials(10, 6, 250, 6, 100);
                    Memory(24, 236, 48, 432);
                    Disks(90, (24, 336, false), (260, 336, false));
                    Fans(20, 404, 256, 404, 90);
                    break;
                case (480, 800):
                    Dials(6, 12, 244, 12, 104);
                    Add(PieceKind.Clock, 90, 256);
                    Memory(24, 376, 52, 432);
                    Disks(100, (30, 486, false), (258, 486, false), (30, 560, false), (258, 560, false), (30, 634, false), (258, 634, false));
                    Fans(24, 714, 252, 714, 95);
                    break;
                default:
                    Dials(20, 24, 20, 474, 200);
                    Add(PieceKind.Clock, 90, 940);
                    Memory(30, 1080, 58, 420);
                    Disks(105, (30, 1216, false), (256, 1216, false), (30, 1294, false), (256, 1294, false), (30, 1372, false), (256, 1372, false));
                    Fans(20, 1470, 250, 1470, 97);
                    Net(75, 1572, 150);
                    Add(PieceKind.Music, 75, 1774, 150);
                    Add(PieceKind.Volume, 75, 1870, 150);
                    break;
            }
        }

        public void Minimal(int w, int h)
        {
            switch (w, h)
            {
                case (1920, _):
                    Numbers(3, 100, 60, 290, 200, 120, 240);
                    Add(PieceKind.Clock, 1080, 60, 140);
                    Memory(1080, 260, 62, 380);
                    Right();
                    break;
                case (1280, _):
                    Numbers(3, 36, 50, 246, 200);
                    Add(PieceKind.Clock, 800, 40);
                    Memory(800, 170, 56, 440);
                    Fans(790, 290, 1030, 290);
                    Add(PieceKind.Music, 800, 390);
                    Add(PieceKind.Volume, 1036, 414);
                    break;
                case (1024, _):
                    Numbers(3, 36, 30, 246, 190);
                    Add(PieceKind.Clock, 780, 24, 76);
                    Memory(780, 130, 56, 220);
                    Fans(774, 250, 774, 332);
                    Net(36, 440);
                    Add(PieceKind.Music, 290, 460);
                    Add(PieceKind.Volume, 290, 540);
                    Disks(100, (540, 430, false), (776, 430, false), (540, 510, false), (776, 510, false));
                    break;
                case (480, 480):
                    Numbers(2, 24, 10, 230, 122, 82, 180);
                    List.RemoveAll(p => p.Y > 240);
                    Memory(24, 262, 48, 432);
                    Fans(20, 372, 250, 372, 92);
                    Add(PieceKind.Volume, 130, 446);
                    break;
                case (480, 800):
                    Add(PieceKind.Clock, 24, 14);
                    Numbers(2, 24, 130, 230, 146);
                    Memory(24, 576, 52, 432);
                    Fans(20, 690, 250, 690, 92);
                    Add(PieceKind.Volume, 130, 768);
                    break;
                default:
                    Add(PieceKind.Clock, 90, 40);
                    Numbers(1, 40, 180, 0, 214, 150, 400);
                    Memory(30, 1480, 56, 420);
                    Fans(20, 1600, 250, 1600, 97);
                    Add(PieceKind.Music, 75, 1710, 150);
                    Add(PieceKind.Volume, 75, 1830, 150);
                    break;
            }
        }
    }
}

/// <summary>Brings a dashboard already made to a monitor of another size or shape.</summary>
public static class BoardFit
{
    private const int Gap = 12;

    /// <summary>
    /// Keeps the drawing as it is, larger or smaller, when the shapes are alike; otherwise puts the pieces in rows, in the order they are read,
    /// as large as they fit. size: of a piece as it is now.
    /// </summary>
    public static void To(Board b, int width, int height, int taskbar, Func<Piece, (int Width, int Height)> size)
    {
        int room = height - taskbar;
        List<Piece> pieces = b.Pieces;
        if (pieces.Count > 0 && (width != b.Width || room != b.Floor))
        {
            double same = Math.Min(width / (double)b.Width, room / (double)b.Floor);
            bool desks = BoardModels.Desktop(width, height) && BoardModels.Desktop(b.Width, b.Height);
            Dictionary<Piece, (int W, int H)> sizes = pieces.ToDictionary(p => p, p => size(p));
            List<Block> real = Blocks(pieces.Where(p => p.Kind != PieceKind.Panel).ToList(), sizes);
            double rows = desks || real.Count == 0 ? 0 : Largest(real, width, room);
            if (rows > same * 1.35)
            {
                Rows(real, width, room, rows);
                pieces.RemoveAll(p => p is { Kind: PieceKind.Panel, Flip: true });
                foreach (Piece p in pieces.Where(p => p.Kind == PieceKind.Panel))
                {
                    (p.X, p.Y, p.Width, p.Height, p.Scale) = (4, 4, width - 8, room - 8, 100);
                }
            }
            else
            {
                double k = desks ? Math.Min(1, same) : same;
                int dx = (int)Math.Round((width - b.Width * k) / 2);
                int dy = (int)Math.Round(desks ? room - b.Floor * k : (room - b.Floor * k) / 2);
                foreach (Piece p in pieces)
                {
                    bool stands = p.Kind == PieceKind.Planet && Math.Abs(p.Y + sizes[p].H - b.Floor) < 12;
                    BoardModels.Resize(p, k);
                    (p.X, p.Y) = ((int)Math.Round(p.X * k) + dx, stands ? room - (int)Math.Ceiling(480 * p.Scale / 100.0) : (int)Math.Round(p.Y * k) + dy);
                }
            }
        }
        (b.Width, b.Height, b.Taskbar) = (width, height, taskbar);
        b.Clean();
    }

    /// <summary>Pieces that go together, with the room they take.</summary>
    private sealed record Block(List<Piece> Pieces, int X, int Y, int W, int H);

    /// <summary>A curve stays under its number, a title over what it names; then in the order they are read.</summary>
    private static List<Block> Blocks(List<Piece> pieces, Dictionary<Piece, (int W, int H)> sizes)
    {
        var owner = new Dictionary<Piece, Piece>();
        foreach (Piece p in pieces)
        {
            int middle = p.Y + sizes[p].H / 2;
            Piece? other = p switch
            {
                { Kind: PieceKind.Graph, Flip: true } => pieces.FirstOrDefault(o => o.Kind == PieceKind.Value && o.Sensor == p.Sensor && Math.Abs(o.X - p.X) < 40 && p.Y > o.Y && p.Y - o.Y - sizes[o].H < 40),
                { Kind: PieceKind.Text } => pieces.Where(o => o.Kind != PieceKind.Text && Math.Abs(o.X - p.X) < 40 && o.Y > p.Y && o.Y - middle < 60).MinBy(o => o.Y),
                _ => null,
            };
            if (other != null)
            {
                owner[p] = other;
            }
        }
        var blocks = new List<Block>();
        foreach (Piece p in pieces.Where(p => !owner.ContainsKey(p)))
        {
            List<Piece> all = [p, .. owner.Where(o => o.Value == p).Select(o => o.Key)];
            int x = all.Min(o => o.X);
            int y = all.Min(o => o.Y);
            blocks.Add(new Block(all, x, y, all.Max(o => o.X + sizes[o].W) - x, all.Max(o => o.Y + sizes[o].H) - y));
        }
        // the planet is cut at its foot: it goes last, to stand on the lower edge
        return blocks.OrderBy(b => b.Pieces[0].Kind == PieceKind.Planet).ThenBy(b => (b.Y + b.H / 2) / 90).ThenBy(b => b.X).ToList();
    }

    private static List<List<Block>> Lines(List<Block> blocks, int width, double k)
    {
        List<List<Block>> rows = [[]];
        double used = Gap;
        foreach (Block b in blocks)
        {
            double w = b.W * k + Gap;
            if (used + w > width && rows[^1].Count > 0)
            {
                rows.Add([]);
                used = Gap;
            }
            rows[^1].Add(b);
            used += w;
        }
        return rows;
    }

    private static double Largest(List<Block> blocks, int width, int height)
    {
        List<Piece> pieces = blocks.SelectMany(b => b.Pieces).ToList();
        double low = pieces.Max(p => 40.0 / p.Scale);
        double high = pieces.Min(p => 300.0 / p.Scale);
        for (double k = high; k >= low; k -= .02)
        {
            if (blocks.All(b => b.W * k + Gap * 2 <= width) && Lines(blocks, width, k).Sum(r => r.Max(b => b.H * k) + Gap) + Gap <= height)
            {
                return k;
            }
        }
        return 0;
    }

    private static void Rows(List<Block> blocks, int width, int height, double k)
    {
        List<List<Block>> rows = Lines(blocks, width, k);
        double free = height - rows.Sum(r => r.Max(b => b.H * k));
        bool stands = rows[^1].Any(b => b.Pieces[0].Kind == PieceKind.Planet);
        double between = free / (rows.Count + (stands ? 0 : 1));
        double y = between;
        foreach (List<Block> row in rows)
        {
            double tall = row.Max(b => b.H * k);
            double gap = (width - row.Sum(b => b.W * k)) / (row.Count + 1);
            double x = gap;
            if (row == rows[^1] && row.Any(b => b.Pieces[0].Kind == PieceKind.Planet))
            {
                y = height - tall;
            }
            foreach (Block b in row)
            {
                foreach (Piece p in b.Pieces)
                {
                    BoardModels.Resize(p, k);
                    (p.X, p.Y) = ((int)(x + (p.X - b.X) * k), (int)(y + (tall - b.H * k) / 2 + (p.Y - b.Y) * k));
                }
                x += b.W * k + gap;
            }
            y += tall + between;
        }
    }
}

public static class Displays
{
    /// <summary>
    /// The monitor of a dashboard among the ones connected now: same place and size; or the only one of that size, when Windows has moved it.
    /// Null: it is not connected.
    /// </summary>
    public static Area? Find(Board b, IReadOnlyList<Area> now)
    {
        Area mine = b.Screen ?? new Area(b.Left, b.Top, b.Width, b.Height);
        if (now.Contains(mine))
        {
            return mine;
        }
        List<Area> alike = now.Where(a => (a.Width, a.Height) == (mine.Width, mine.Height)).ToList();
        return alike.Count == 1 ? alike[0] : null;
    }

    /// <summary>Follows the monitor to its new place. False: it is not connected.</summary>
    public static bool Follow(Board b, IReadOnlyList<Area> now)
    {
        if (Find(b, now) is not { } found)
        {
            return false;
        }
        Area mine = b.Screen ?? new Area(b.Left, b.Top, b.Width, b.Height);
        (b.Left, b.Top, b.Screen) = (b.Left + found.Left - mine.Left, b.Top + found.Top - mine.Top, found);
        return true;
    }

    /// <summary>The one most likely there for this: small, or of an unusual shape, and not the main one (the first).</summary>
    public static int Suggest(IReadOnlyList<Area> now)
    {
        int best = 0;
        double points = 0;
        for (int i = 1; i < now.Count; i++)
        {
            double shape = now[i].Width / (double)now[i].Height;
            double p = (BoardModels.Desktop(now[i].Width, now[i].Height) ? 0 : 2) + (shape is > 2.6 or < .5 ? 2 : 0) + 1 / (1 + now[i].Width * (double)now[i].Height / 1e6);
            if (p > points)
            {
                (best, points) = (i, p);
            }
        }
        return points >= 1.9 ? best : 0;
    }
}

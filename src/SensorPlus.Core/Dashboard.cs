using System.Text;
using System.Text.RegularExpressions;

namespace SensorPlus.Core;

/// <summary>The dashboard in Rainmeter's folders: one skin for each piece, and a layout that opens them.</summary>
public static class Dashboard
{
    public const string Layout = "Sensor Plus";
    public const string File = "Piece.ini";

    public static string Config(int slot) => $@"SensorPlus\Pieces\{slot:00}";

    public static string Folder(int slot) => $"Pieces/{slot:00}";

    /// <summary>
    /// The layout: everything open now stays, except skins that begin inside the area of the dashboard, on that monitor.
    /// </summary>
    public static (string Text, IReadOnlyList<string> Closed) MakeLayout(string rainmeterIni, Board board, Func<Piece, (int Width, int Height)> size, IReadOnlyList<Area> monitors,
        Func<string, int, string, string?>? own = null, bool close = true)
    {
        List<(string Name, List<string> Lines)> sections = [("", [])];
        foreach (string l in rainmeterIni.TrimStart('\uFEFF').ReplaceLineEndings("\n").Split('\n'))
        {
            if (l.StartsWith('[') && l.TrimEnd().EndsWith(']'))
            {
                sections.Add((l.Trim()[1..^1], []));
            }
            else
            {
                sections[^1].Lines.Add(l);
            }
        }
        sections.RemoveAll(s => s.Name.StartsWith("SensorPlus\\", StringComparison.OrdinalIgnoreCase));
        // the room the pieces take, all together
        var boxes = board.Pieces.Where(p => p is not { Kind: PieceKind.Panel, Flip: true }).Select(p => (p.X, p.Y, Size: size(p))).ToList();
        int fromX = boxes.Count == 0 ? 0 : boxes.Min(b => b.X) - 20;
        int fromY = boxes.Count == 0 ? 0 : boxes.Min(b => b.Y) - 20;
        int toX = boxes.Count == 0 ? 0 : boxes.Max(b => b.X + b.Size.Width);
        int toY = boxes.Count == 0 ? 0 : boxes.Max(b => b.Y + b.Size.Height);
        var closed = new List<string>();
        foreach ((string name, List<string> lines) in sections.Skip(1).Where(s => !s.Name.Equals("Rainmeter", StringComparison.OrdinalIgnoreCase)))
        {
            string? Get(string key) => Value(lines, key);
            // never moved by the user: the place is the one written in the skin itself
            string? Place(string key) => Get(key) ?? own?.Invoke(name, int.TryParse(Get("Active"), out int file) ? file : 0, "Default" + key);
            // held by its middle or its end, a skin begins before the place written
            int before = (Place("AnchorY") ?? "0").Trim('0', '%', 'R', 'r') == "" ? 0 : 150;
            int active = lines.FindIndex(l => l.StartsWith("Active=", StringComparison.OrdinalIgnoreCase));
            if (active < 0 || Get("Active") is null or "0" || Position(Place("WindowX"), monitors, false) is not { } x || Position(Place("WindowY"), monitors, true) is not { } y)
            {
                continue;
            }
            if (close && x >= board.Left + fromX && x < board.Left + toX && y >= board.Top + fromY && y < board.Top + toY + before)
            {
                lines[active] = "Active=0";
                closed.Add(name);
            }
        }
        var b = new StringBuilder();
        foreach ((string name, List<string> lines) in sections)
        {
            if (name.Length > 0)
            {
                b.Append('[').Append(name).Append("]\n");
            }
            string body = string.Join('\n', lines).Trim('\n');
            b.Append(body).Append(body.Length > 0 ? "\n\n" : name.Length > 0 ? "\n" : "");
        }
        foreach (Piece p in board.Pieces)
        {
            b.Append($"[{Config(p.Slot)}]\nActive=1\nWindowX={board.Left + p.X}\nWindowY={board.Top + p.Y}\nClickThrough=0\nDraggable={(board.Locked ? 0 : 1)}\nSnapEdges=0\nKeepOnScreen=0\nAlwaysOnTop={Level}\nLoadOrder={Order(p)}\n\n");
        }
        return (b.ToString().TrimEnd('\n').Replace("\n", "\r\n") + "\r\n", closed);
    }

    /// <summary>On the desktop: it stays there also when Windows shows the desktop.</summary>
    public const int Level = -2;

    /// <summary>
    /// The dashboard of before the editor, made of a few skins that could not be changed: the monitor it is on, when it is open and no
    /// piece of the new one is. The ready-made "planet" is the same drawing, piece by piece.
    /// </summary>
    public static Area? Fixed(string rainmeterIni, IReadOnlyList<Area> monitors)
    {
        Dictionary<string, SkinState> states = RainmeterSkins.States(rainmeterIni);
        if (states.Any(s => s.Value.Active > 0 && s.Key.StartsWith(@"SensorPlus\Pieces\", StringComparison.OrdinalIgnoreCase))
            || states.GetValueOrDefault(@"SensorPlus\Planet") is not { Active: > 0 })
        {
            return null;
        }
        return Places(rainmeterIni, monitors, null).Where(p => p.Config.Equals(@"SensorPlus\Planet", StringComparison.OrdinalIgnoreCase))
            .Select(p => monitors.FirstOrDefault(m => Holds(m, p.X, p.Y))).FirstOrDefault();
    }

    /// <summary>Open skins of others that begin on this monitor, with the number of their file.</summary>
    public static List<(string Config, int Number)> Others(string rainmeterIni, Area monitor, IReadOnlyList<Area> monitors, string skinsFolder) =>
        Places(rainmeterIni, monitors, (config, file, key) => InSkin(skinsFolder, config, file, key))
            .Where(p => !p.Config.StartsWith(@"SensorPlus\", StringComparison.OrdinalIgnoreCase) && Holds(monitor, p.X, p.Y)).Select(p => (p.Config, p.Number)).ToList();

    private static bool Holds(Area m, int x, int y) => x >= m.Left && x < m.Left + m.Width && y >= m.Top && y < m.Top + m.Height;

    private static IEnumerable<(string Config, int Number, int X, int Y)> Places(string rainmeterIni, IReadOnlyList<Area> monitors, Func<string, int, string, string?>? own)
    {
        foreach (Match m in Regex.Matches(rainmeterIni.TrimStart('\uFEFF').ReplaceLineEndings("\n"), @"^\[([^\]\n]+)\][ \t]*\n((?:(?!\[).*\n?)*)", RegexOptions.Multiline))
        {
            string config = m.Groups[1].Value;
            string[] lines = m.Groups[2].Value.Split('\n');
            if (int.TryParse(Value(lines, "Active"), out int number) && number > 0
                && Position(Value(lines, "WindowX") ?? own?.Invoke(config, number, "DefaultWindowX"), monitors, false) is { } x
                && Position(Value(lines, "WindowY") ?? own?.Invoke(config, number, "DefaultWindowY"), monitors, true) is { } y)
            {
                yield return (config, number, x, y);
            }
        }
    }

    /// <summary>Name of the file a skin was open with.</summary>
    public static string? FileOf(string skinsFolder, string config, int number)
    {
        string folder = Path.Combine(skinsFolder, config.Replace('\\', Path.DirectorySeparatorChar));
        return Directory.Exists(folder) ? Directory.GetFiles(folder, "*.ini").Order(StringComparer.OrdinalIgnoreCase).Select(f => Path.GetFileName(f)!).ElementAtOrDefault(number - 1) : null;
    }

    /// <summary>What is behind what, on the same level: panels, then the planet, then the rest.</summary>
    public static int Order(Piece p) => p.Kind switch { PieceKind.Panel => 0, PieceKind.Planet => 1, _ => 2 };

    /// <summary>Places of the pieces as Rainmeter has them now, for the ones dragged on the desktop. Points of the board.</summary>
    public static Dictionary<int, (int X, int Y)> ReadPlaces(string rainmeterIni, Board board)
    {
        var found = new Dictionary<int, (int X, int Y)>();
        int slot = 0;
        int? x = null;
        foreach (string l in rainmeterIni.TrimStart('\uFEFF').ReplaceLineEndings("\n").Split('\n'))
        {
            if (l.StartsWith('['))
            {
                Match m = Regex.Match(l, @"^\[SensorPlus\\Pieces\\(\d\d)\]", RegexOptions.IgnoreCase);
                slot = m.Success ? int.Parse(m.Groups[1].Value) : 0;
                x = null;
            }
            else if (slot > 0 && l.StartsWith("WindowX=", StringComparison.OrdinalIgnoreCase) && int.TryParse(l[8..].Trim(), out int left))
            {
                x = left;
            }
            else if (slot > 0 && x is { } known && l.StartsWith("WindowY=", StringComparison.OrdinalIgnoreCase) && int.TryParse(l[8..].Trim(), out int top))
            {
                found[slot] = (known - board.Left, top - board.Top);
            }
        }
        return found;
    }

    private static string? Value(IEnumerable<string> lines, string key) =>
        lines.FirstOrDefault(l => l.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))?[(key.Length + 1)..].Trim();

    /// <summary>An option written in the skin: "file" counts its .ini files in alphabetical order, from 1, as Rainmeter does.</summary>
    private static string? InSkin(string skinsFolder, string config, int file, string key)
    {
        string folder = Path.Combine(skinsFolder, config.Replace('\\', Path.DirectorySeparatorChar));
        if (!Directory.Exists(folder))
        {
            return null;
        }
        string[] files = Directory.GetFiles(folder, "*.ini").Order(StringComparer.OrdinalIgnoreCase).ToArray();
        return file >= 1 && file <= files.Length ? Value(System.IO.File.ReadLines(files[file - 1]), key) : null;
    }

    /// <summary>
    /// Rainmeter's ways to say where a skin is: "120", "50%", "20R" (from the right or the bottom), "(#SCREENAREAWIDTH#-200)", the first three with "@2" for a monitor that
    /// is not the main one. A skin at the very end is taken as just inside. Null: not understood, and the skin is left alone.
    /// </summary>
    private static int? Position(string? text, IReadOnlyList<Area> monitors, bool vertical)
    {
        if (text is ['(', .., ')'] && monitors.Count > 0)
        {
            // a sum with the size of the main monitor, as the skins that come with Rainmeter have
            string sum = Regex.Replace(text, @"#(SCREENAREA|WORKAREA)(WIDTH|HEIGHT|X|Y)#", x => (x.Groups[2].Value.ToUpperInvariant() switch
            {
                "WIDTH" => monitors[0].Width,
                "HEIGHT" => monitors[0].Height,
                "X" => monitors[0].Left,
                _ => monitors[0].Top,
            }).ToString(System.Globalization.CultureInfo.InvariantCulture), RegexOptions.IgnoreCase);
            if (!Regex.IsMatch(sum, @"^[0-9+\-*/(). ]{1,200}$"))
            {
                return null;
            }
            try
            {
                using var table = new System.Data.DataTable { Locale = System.Globalization.CultureInfo.InvariantCulture };
                double value = Convert.ToDouble(table.Compute(sum, ""), System.Globalization.CultureInfo.InvariantCulture);
                return double.IsFinite(value) ? (int)Math.Clamp(value, -1e6, 1e6) : null;
            }
            catch (Exception e) when (e is System.Data.DataException or DivideByZeroException or OverflowException or InvalidCastException)
            {
                return null;
            }
        }
        Match m = Regex.Match(text ?? "", @"^(-?\d+(?:\.\d+)?)(%?)([RB]?)(?:@(\d+))?$", RegexOptions.IgnoreCase);
        if (!m.Success)
        {
            return null;
        }
        double v = double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        int number = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : 1;
        if (m.Groups[2].Length == 0 && m.Groups[3].Length == 0 && !m.Groups[4].Success)
        {
            return (int)v;
        }
        if (number < 1 || number > monitors.Count)
        {
            return null;
        }
        Area a = monitors[number - 1];
        (int start, int size) = vertical ? (a.Top, a.Height) : (a.Left, a.Width);
        double from = m.Groups[2].Length > 0 ? size * v / 100 : v;
        return start + (int)Math.Clamp(m.Groups[3].Length > 0 ? size - from : from, 0, size - 1);
    }

    /// <summary>Writes only what changed: Rainmeter keeps the fonts it uses open, and they cannot be written over.</summary>
    public static int Write(string folder, Dictionary<string, byte[]> files)
    {
        int written = 0;
        foreach ((string name, byte[] data) in files)
        {
            string path = Path.GetFullPath(Path.Combine(folder, name));
            if (!path.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                throw new InvalidDataException(name);
            }
            if (System.IO.File.Exists(path) && System.IO.File.ReadAllBytes(path).AsSpan().SequenceEqual(data))
            {
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            System.IO.File.WriteAllBytes(path, data);
            written++;
        }
        return written;
    }

    /// <summary>
    /// The layout "Sensor Plus" as the editor has the dashboard now, with everything else as it is. The places come from the board:
    /// Rainmeter 5 writes the ones it is told only some seconds later.
    /// </summary>
    public static void Remember(string rainmeterData, Board board)
    {
        string folder = Path.Combine(rainmeterData, "Layouts", Layout);
        if (Directory.Exists(folder))
        {
            string text = System.IO.File.ReadAllText(Path.Combine(rainmeterData, "Rainmeter.ini"));
            System.IO.File.WriteAllText(Path.Combine(folder, "Rainmeter.ini"), MakeLayout(text, board, _ => (0, 0), [], null, false).Text, Encoding.Unicode);
        }
    }

    /// <summary>
    /// For the panel of Sensor Plus, which takes the same room: the open skins that would be under it, pieces included. The layout of
    /// now is saved first, when there is something to close that is not ours.
    /// </summary>
    public static (string? Saved, IReadOnlyList<string> Under) MakeRoom(string rainmeterData, string skinsFolder, Board board, Func<Piece, (int Width, int Height)> size,
        DateTime now, bool english, IReadOnlyList<Area> monitors)
    {
        string ini = Path.Combine(rainmeterData, "Rainmeter.ini");
        string text = System.IO.File.ReadAllText(ini);
        List<string> ours = RainmeterSkins.States(text).Where(s => s.Value.Active > 0 && s.Key.StartsWith(@"SensorPlus\", StringComparison.OrdinalIgnoreCase)).Select(s => s.Key).ToList();
        IReadOnlyList<string> closed = MakeLayout(text, board, size, monitors, (config, file, key) => InSkin(skinsFolder, config, file, key)).Closed;
        string? saved = closed.Count > 0 && ours.Count == 0 ? Save(rainmeterData, now, english) : null;
        return (saved, [.. ours, .. closed]);
    }

    private static string Save(string rainmeterData, DateTime now, bool english)
    {
        string saved = (english ? "Before Sensor Plus " : "Prima di Sensor Plus ") + now.ToString("yyyy-MM-dd HH.mm", System.Globalization.CultureInfo.InvariantCulture);
        string folder = Path.Combine(rainmeterData, "Layouts", saved);
        Directory.CreateDirectory(folder);
        System.IO.File.Copy(Path.Combine(rainmeterData, "Rainmeter.ini"), Path.Combine(folder, "Rainmeter.ini"), true);
        return saved;
    }

    /// <summary>
    /// Saves the layout of now under a name of its own, writes skins and layout. Returns the name of the saved one, or null when
    /// the dashboard was already open (what was there before it is saved already), and the skins it closes.
    /// </summary>
    public static (string? Saved, IReadOnlyList<string> Closed) Install(string rainmeterData, string skinsFolder, Dictionary<string, byte[]> files,
        Board board, Func<Piece, (int Width, int Height)> size, DateTime now, bool english, IReadOnlyList<Area> monitors)
    {
        string ini = Path.Combine(rainmeterData, "Rainmeter.ini");
        string text = System.IO.File.ReadAllText(ini);
        string? saved = null;
        if (!Regex.IsMatch(text, @"\[SensorPlus\\Pieces\\\d\d\]\s*Active=[1-9]", RegexOptions.IgnoreCase))
        {
            saved = Save(rainmeterData, now, english);
        }
        Write(Path.Combine(skinsFolder, "SensorPlus"), files);
        (string layout, IReadOnlyList<string> closed) = MakeLayout(text, board, size, monitors,
            (config, file, key) => InSkin(skinsFolder, config, file, key));
        string own = Path.Combine(rainmeterData, "Layouts", Layout);
        Directory.CreateDirectory(own);
        System.IO.File.WriteAllText(Path.Combine(own, "Rainmeter.ini"), layout, Encoding.Unicode);
        return (saved, closed);
    }
}

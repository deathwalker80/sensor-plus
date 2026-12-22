using System.Globalization;
using System.Text.RegularExpressions;
using SensorPlus.Core;
using SkiaSharp;

namespace SensorPlus.Boards;

/// <summary>Turns a piece into its scene.</summary>
public sealed class Maker
{
    private readonly Board _board;
    private readonly IReadOnlyList<SensorState> _all;
    private readonly bool _english;
    private readonly Palette _p;
    private readonly BoardSensors _usual;
    private Scene _s = null!;

    public Maker(Board board, IReadOnlyList<SensorState> all, bool english)
    {
        _board = board;
        _all = all;
        _english = english;
        _p = Palette.For(board.Theme, board.Hue);
        _usual = BoardSensors.For(all);
    }

    /// <summary>Size at 100% of a piece that cannot be stretched; for the others the one they start with.</summary>
    public static (int Width, int Height) Own(PieceKind k) => k switch
    {
        PieceKind.Planet => (620, 480),
        PieceKind.Gauge => (220, 220),
        PieceKind.Ring => (200, 64),
        PieceKind.Fan => (230, 76),
        PieceKind.Value => (210, 84),
        PieceKind.Bar => (220, 40),
        PieceKind.Graph => (240, 100),
        PieceKind.Network => (220, 126),
        PieceKind.Music => (220, 56),
        PieceKind.Volume => (220, 26),
        PieceKind.Clock => (300, 104),
        PieceKind.Text => (200, 24),
        _ => (300, 200),
    };

    public static bool Stretches(PieceKind k) => k is PieceKind.Bar or PieceKind.Graph or PieceKind.Panel;

    public Scene Make(Piece piece)
    {
        (int w, int h) = Own(piece.Kind);
        if (Stretches(piece.Kind))
        {
            w = piece.Width > 0 ? piece.Width : w;
            h = piece.Kind != PieceKind.Bar && piece.Height > 0 ? piece.Height : h;
        }
        if (piece.Kind == PieceKind.Text)
        {
            w = (int)Math.Ceiling(Ink.Width(Clean(piece.Label), 600, 13, 2.5f)) + 6;
        }
        _s = new Scene
        {
            Width = w,
            Height = h,
            Scale = piece.Scale / 100f,
            Palette = _p,
            Closed = _english ? "Sensor Plus closed" : "Sensor Plus chiuso",
            Free = _english ? "free" : "liberi",
            Alarm = _english ? "ALARM" : "ALLARME",
            Days = _english ? ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"]
                : ["domenica", "lunedì", "martedì", "mercoledì", "giovedì", "venerdì", "sabato"],
            Months = _english ? ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"]
                : ["gennaio", "febbraio", "marzo", "aprile", "maggio", "giugno", "luglio", "agosto", "settembre", "ottobre", "novembre", "dicembre"],
        };
        switch (piece.Kind)
        {
            case PieceKind.Planet:
                Planet(piece);
                break;
            case PieceKind.Gauge:
                Gauge(piece);
                break;
            case PieceKind.Ring:
                Ring(piece);
                break;
            case PieceKind.Fan:
                Fan(piece);
                break;
            case PieceKind.Value:
                Value(piece);
                break;
            case PieceKind.Bar:
                Bar(piece);
                break;
            case PieceKind.Graph:
                GraphOf(piece);
                break;
            case PieceKind.Network:
                Network(piece);
                break;
            case PieceKind.Music:
                _s.Elements.Add(new Spectrum("Music", new SKRect(0, 8, 220, 54), _p.Main, _p.Pale));
                break;
            case PieceKind.Volume:
                Volume(piece);
                break;
            case PieceKind.Clock:
                _s.Clock = true;
                Text("Time", "{time}", 0, 58, 300, 64, Palette.Text, spacing: -1);
                Text("Date", "{date}", 3, 88, 500, 16, _p.Title);
                break;
            case PieceKind.Text:
                Text("Title", Clean(piece.Label), 0, 16, 600, 13, _p.Title, spacing: 2.5f);
                break;
            case PieceKind.Panel:
                Panel(piece);
                break;
        }
        return _s;
    }

    private SensorState? Find(string? id) => id == null ? null : _all.FirstOrDefault(s => s.Raw.Id == id);

    /// <summary>Characters that mean something to Rainmeter, or to the scene, are taken out.</summary>
    public static string Clean(string? s) => Regex.Replace(s ?? "", @"[\[\]#%""${}|\r\n]", "").Trim();

    private string Name(Piece p, SensorState? s) => Clean(!string.IsNullOrWhiteSpace(p.Label) ? p.Label
        : p.Sensor == "ram" ? "RAM" : p.Sensor == "vram" ? "VRAM" : s?.Name ?? "");

    private void Text(string name, string text, float x, float y, int weight, float size, SKColor c, Side side = Side.Left, float spacing = 0,
        string? tint = null, string? glow = null, bool after = false) =>
        _s.Elements.Add(new Label(name, text, x, y, weight, size, c, side, spacing, tint, glow, after));

    private void Image(string name, SKRect place, Action<SKCanvas> draw, string? tint = null, Mask? mask = null, bool pulse = false) =>
        _s.Elements.Add(new Picture(name, place, draw, tint, mask, pulse));

    /// <summary>The feed of a sensor, with the scale of its kind unless the piece has one.</summary>
    private Feed Read(string name, string? id, double? min = null, double? max = null)
    {
        Feed f;
        if (id == "ram")
        {
            f = new Feed(name, Source.Ram, null, 0, 1, Tone.Full, 1, " GB");
        }
        else if (id == "vram")
        {
            f = new Feed(name, Source.Share, _usual.VramUsed, 0, 1, Tone.Full, 1, " GB", _usual.VramTotal);
        }
        else
        {
            SensorState? s = Find(id);
            SensorKind kind = s?.Raw.Kind ?? Guess(id);
            (double from, double to) = Range(kind, s);
            f = new Feed(name, Source.Sensor, id, min ?? from, max ?? to, kind == SensorKind.Temperature ? Tone.Heat : Tone.Calm,
                kind == SensorKind.Voltage ? 2 : kind == SensorKind.Other ? 1 : 0, Units(kind, s));
            if (f.Max <= f.Min)
            {
                f = f with { Max = f.Min + 1 };
            }
        }
        _s.Feeds.Add(f);
        return f;
    }

    /// <summary>A sensor that is not there now: its id says the kind.</summary>
    private static SensorKind Guess(string? id) => Enum.GetValues<SensorKind>().FirstOrDefault(k => id?.Contains("/" + k.ToString().ToLowerInvariant() + "/") == true, SensorKind.Other);

    private static string Units(SensorKind kind, SensorState? s) => kind switch
    {
        SensorKind.Temperature => "°",
        SensorKind.Load or SensorKind.Control => "%",
        SensorKind.Fan => " RPM",
        SensorKind.Power => " W",
        SensorKind.Voltage => " V",
        SensorKind.Clock => " MHz",
        _ => s == null || s.Raw.Unit.Length == 0 ? "" : " " + s.Raw.Unit,
    };

    public static (double Min, double Max) Range(SensorKind kind, SensorState? s)
    {
        double v = s?.Value ?? 0;
        double top = Math.Max(s?.Max ?? 0, v);
        return kind switch
        {
            SensorKind.Temperature => (20, 100),
            SensorKind.Load or SensorKind.Control => (0, 100),
            SensorKind.Fan => (0, Math.Max(2000, Math.Ceiling(top * 1.15 / 1000) * 1000)),
            SensorKind.Power => (0, s?.Raw.Class switch { HardwareClass.Cpu => 200, HardwareClass.Gpu => 450, _ => 100 }),
            SensorKind.Voltage => v > 0 ? (Math.Floor(v * 9) / 10, Math.Ceiling(v * 11) / 10) : (0, 15),
            SensorKind.Clock => (0, Math.Max(3000, Math.Ceiling(top * 1.1 / 1000) * 1000)),
            _ => (0, Math.Max(1, top * 1.25)),
        };
    }

    private static string V(string feed, char what) => "{" + feed + what + "}";

    private void Planet(Piece piece)
    {
        const float x = 310, y = 339, r = 243;
        SensorState? cpu = Find(piece.Sensor);
        SensorState? gpu = Find(piece.Second);
        bool two = piece.Second != null;
        Feed f1 = Read("f1", piece.Sensor);
        Read("f2", _usual.CpuLoad);
        Read("f3", _usual.CpuPower);
        Read("f4", "ram");
        _s.Hottest.Add(("f1", 0));
        if (two)
        {
            Read("f5", piece.Second);
            Read("f6", _usual.GpuLoad);
            Read("f7", _usual.GpuPower);
            Read("f8", "vram");
            _s.Hottest.Add(("f5", 8));
        }
        _s.Watch.Add((f1.Id ?? "", "CPU"));
        if (two)
        {
            _s.Watch.Add((piece.Second!, "GPU"));
        }
        foreach (Piece other in _board.Pieces.Where(o => o.Kind is not (PieceKind.Planet or PieceKind.Panel) && o.Sensor is not (null or "ram" or "vram")))
        {
            string label = other.Drive ?? Name(other, Find(other.Sensor));
            if (_s.Watch.All(o => o.Id != other.Sensor) && _s.Watch.Count < 16)
            {
                _s.Watch.Add((other.Sensor!, label.ToUpperInvariant()));
            }
        }

        // left arc clockwise from the bottom, right arc the other way round
        const float leftFrom = 157, rightFrom = 23, sweep = 110;
        var all = new SKRect(0, 0, 620, 480);
        float Left(double part) => leftFrom + sweep * (float)part;
        float Right(double part) => rightFrom - sweep * (float)part;
        void Segments(SKCanvas c, bool right, Func<int, SKPaint> paint)
        {
            for (int i = 0; i < 44; i++)
            {
                using SKPaint p = paint(i);
                float a = right ? Right((i + .88) / 44) : Left((i + .12) / 44);
                Ink.Arc(c, x, y, r + 18, a, sweep * .76f / 44, p);
            }
        }
        Image("Base", all, c =>
        {
            using (SKPaint p = Ink.Fill(_p.Dark))
            {
                SKColor d = _p.Dark;
                p.Shader = SKShader.CreateTwoPointConicalGradient(new SKPoint(x, y), r * .2f, new SKPoint(x, y), r,
                    [d.WithAlpha(204), d.WithAlpha(158), d.WithAlpha(140)], [0, .72f, 1], SKShaderTileMode.Clamp);
                c.DrawCircle(x, y, r, p);
            }
            foreach (bool right in two ? new[] { false, true } : [false])
            {
                Segments(c, right, _ => Ink.Line(_p.Off, 15, .13));
                using SKPaint thin = Ink.Line(_p.Off, 4, .14);
                Ink.Arc(c, x, y, r + 34, right ? Right(1) : Left(0), sweep, thin);
            }
            if (two)
            {
                using SKPaint div = Ink.Line(_p.Off, 1, .25);
                c.DrawLine(x + .5f, 214, x + .5f, 372, div);
            }
            foreach (float dx in two ? new[] { -104f, 104 } : [0f])
            {
                using SKPaint bar = Ink.Fill(_p.Off, .16);
                c.DrawRect(x + dx - 65, 409, 130, 5, bar);
            }
        });
        Image("Halo", all, c =>
        {
            using SKPaint p = Ink.Fill(SKColors.White);
            p.Shader = SKShader.CreateTwoPointConicalGradient(new SKPoint(x, y), r * .2f, new SKPoint(x, y), r,
                [SKColors.White.WithAlpha(0), SKColors.White.WithAlpha(0), SKColors.White.WithAlpha(13), SKColors.White.WithAlpha(107)], [0, .72f, .9f, 1], SKShaderTileMode.Clamp);
            c.DrawCircle(x, y, r, p);
        }, "hot", pulse: true);
        Image("Rim", all, c => Ink.Glow(c, 22, g =>
        {
            using SKPaint p = Ink.Line(SKColors.White, 2.2f, .85);
            g.DrawCircle(x, y, r, p);
        }), "rim", pulse: true);

        void Half(string n, bool right, string t, string l, string w, string m, SensorState? s, string name, float at)
        {
            Image(n + "Load", all, c => Ink.Glow(c, 12, g =>
            {
                using SKPaint p = Ink.Line(SKColors.White, 4);
                Ink.Arc(g, x, y, r + 34, right ? Right(1) : Left(0), sweep, p);
            }), t + "C", new Wedge(l, x, y, r + 26, r + 46, right ? rightFrom : leftFrom, right ? -sweep : sweep));
            Image(n + "Temp", all, c => Ink.Glow(c, 7, g => Segments(g, right, i => Ink.Line(_p.Heat(20 + i / 44.0 * 80), 15, .95))),
                null, new Wedge(t, x, y, r + 3, r + 32, right ? rightFrom : leftFrom, right ? -sweep : sweep));
            Text(n + "Title", n.ToUpperInvariant(), at + 1, 238, 700, 15, Palette.Text, Side.Center, 3, t + "N");
            Text(n + "Big", V(t, 'T'), at + 5, 308, 300, 74, Palette.Text, Side.Center, -2, glow: t + "C");
            Text(n + "Name", Clean(name).ToUpperInvariant(), at, 334, 500, 12.5f, _p.Grey, Side.Center, 1);
            Text(n + "Line", V(l, 'T') + "   " + V(w, 'T'), at, 360, 600, 17, Palette.Text, Side.Center);
            var bar = new SKRect(at - 75, 399, at + 75, 424);
            Image(n + "Memory", bar, c => Ink.Glow(c, 9, g =>
            {
                using SKPaint p = Ink.Fill(Palette.Mix(_p.Main, _p.Pale, .4));
                g.DrawRect(at - 65, 409, 130, 5, p);
            }), null, new Slide(m, at - 65, 409, 130, 5, 9));
            Text(n + "MemoryName", right ? "VRAM" : "RAM", at - 65, 400, 500, 12.5f, _p.Grey);
            Text(n + "MemoryText", V(m, 'T'), at + 65, 400, 600, 13.5f, Palette.Text, Side.Right);
        }
        Half("Cpu", false, "f1", "f2", "f3", "f4", cpu, _usual.CpuName, two ? x - 104 : x);
        if (two)
        {
            Half("Gpu", true, "f5", "f6", "f7", "f8", gpu, gpu == null ? _usual.GpuName : BoardSensors.Short(gpu.Raw.Hardware), x + 104);
        }
        Text("Host", "{title}", x + 3, 188, 800, 20, Palette.Text, Side.Center, 6, "rim");
    }

    private void Gauge(Piece piece)
    {
        const float x = 110, y = 112, r = 84;
        SensorState? s = Find(piece.Sensor);
        Feed f = Read("f1", piece.Sensor, piece.Min, piece.Max);
        bool two = piece.Second != null;
        const float from = 135, sweep = 270;
        var all = new SKRect(0, 0, 220, 220);
        void Segments(SKCanvas c, Func<int, SKPaint> paint)
        {
            for (int i = 0; i < 54; i++)
            {
                using SKPaint p = paint(i);
                Ink.Arc(c, x, y, r, from + sweep * (i + .14f) / 54, sweep * .72f / 54, p);
            }
        }
        Image("Base", all, c =>
        {
            using (SKPaint p = Ink.Fill(_p.Dark))
            {
                p.Shader = SKShader.CreateRadialGradient(new SKPoint(x, y), r + 16, [_p.Dark.WithAlpha(200), _p.Dark.WithAlpha(150), _p.Dark.WithAlpha(0)], [0, .82f, 1], SKShaderTileMode.Clamp);
                c.DrawCircle(x, y, r + 16, p);
            }
            Segments(c, _ => Ink.Line(_p.Off, 11, .16));
            if (two)
            {
                using SKPaint p = Ink.Line(_p.Off, 3, .16);
                Ink.Arc(c, x, y, r + 12, from, sweep, p);
            }
            using SKPaint ring = Ink.Line(_p.Off, 1, .22);
            c.DrawCircle(x, y, r - 15, ring);
        });
        Image("Scale", all, c => Ink.Glow(c, 8, g => Segments(g, i => Ink.Line(f.Tone == Tone.Heat ? _p.Heat(20 + i / 54.0 * 80) : Palette.Mix(_p.Main, _p.Pale, i / 54.0), 11, .97))),
            null, new Wedge("f1", x, y, r - 11, r + 9, from, sweep));
        if (two)
        {
            Read("f2", piece.Second);
            Image("Second", all, c => Ink.Glow(c, 8, g =>
            {
                using SKPaint p = Ink.Line(SKColors.White, 3);
                Ink.Arc(g, x, y, r + 12, from, sweep, p);
            }), "f2C", new Wedge("f2", x, y, r + 9.5f, r + 20, from, sweep));
        }
        bool wide = f.Unit.Length > 1;
        Text("Big", wide ? "{f1V}" : V("f1", 'T'), x + (wide ? 0 : 3), 124, 300, wide ? 36 : 48, Palette.Text, Side.Center, -1, glow: "f1C");
        Text("Under", two ? V("f2", 'T') : wide ? f.Unit.Trim() : "", x, 148, 600, 14, two ? Palette.Text : _p.Title, Side.Center);
        Text("Name", Name(piece, s).ToUpperInvariant(), x, 200, 600, 12.5f, _p.Grey, Side.Center, 1);
    }

    private void Ring(Piece piece)
    {
        SensorState? s = Find(piece.Sensor);
        float x = piece.Flip ? 168 : 32;
        const float y = 32;
        bool disk = piece.Drive != null;
        // colour from the temperature, turn from the room taken; without a disk both from the sensor
        Feed f = Read("f1", piece.Sensor, piece.Min, piece.Max);
        if (disk)
        {
            _s.Feeds.Add(new Feed("f2", Source.Drive, piece.Drive, 0, 1, Tone.Full, 0, ""));
        }
        var box = new SKRect(x - 32, 0, x + 32, 64);
        Image("Back", box, c =>
        {
            using SKPaint hole = Ink.Fill(_p.Dark, .85);
            c.DrawCircle(x, y, 19, hole);
            using SKPaint ring = Ink.Line(_p.Off, 4, .2);
            c.DrawCircle(x, y, 17, ring);
        });
        Image("Turn", box, c => Ink.Glow(c, 10, g =>
        {
            using SKPaint p = Ink.Line(SKColors.White, 4);
            g.DrawCircle(x, y, 17, p);
        }), disk ? "f2C" : "f1C", new Wedge(disk ? "f2" : "f1", x, y, 9, 31, -90, 360));
        if (disk)
        {
            Text("Letter", Clean(piece.Drive)[..Math.Min(1, Clean(piece.Drive).Length)], x, y + 5, 700, 14, Palette.Text, Side.Center);
        }
        else
        {
            Image("Dot", box, c =>
            {
                using SKPaint p = Ink.Fill(SKColors.White);
                c.DrawCircle(x, y, 4, p);
            }, "f1C");
        }
        float tx = piece.Flip ? x - 29 : x + 29;
        Side side = piece.Flip ? Side.Right : Side.Left;
        Text("Value", disk && piece.Sensor == null ? "{f2T}" : V("f1", 'T'), tx, y - 1, 600, 16, Palette.Text, side);
        Text("Name", !disk ? Name(piece, s) : piece.Sensor == null ? "" : V("f2", 'T'), tx, y + 17, 400, 12, _p.Grey, side);
        _ = f;
    }

    private void Fan(Piece piece)
    {
        SensorState? s = Find(piece.Sensor);
        Read("f1", piece.Sensor, piece.Min, piece.Max);
        bool pump = s != null && Defaults.IsPump(s.Raw.Name);
        SKColor k = pump ? _p.Main : Palette.Mix(_p.Main, _p.Pale, .5);
        Image("Ring", new SKRect(0, 0, 72, 72), c => Ink.Glow(c, 10, g =>
        {
            using SKPaint p = Ink.Line(SKColors.White, 2, .9);
            g.DrawCircle(36, 36, 28, p);
        }), "f1C");
        int blades = pump ? 5 : 7;
        _s.Elements.Add(new Rotor("Blades", 36, 36, 72, "f1", blades, c =>
        {
            const float r = 28;
            c.Save();
            c.Translate(36, 36);
            using SKPaint p = Ink.Fill(k, .62);
            for (int i = 0; i < blades; i++)
            {
                c.RotateDegrees(360f / blades);
                using var path = new SKPath();
                path.MoveTo(5, -2);
                path.QuadTo(r * .55f, -r * .5f, r * .88f, -r * .12f);
                path.QuadTo(r * .5f, -r * .05f, 5, 4);
                path.Close();
                c.DrawPath(path, p);
            }
            using SKPaint hub = Ink.Fill(Palette.Mix(_p.Pale, SKColors.White, .7));
            c.DrawCircle(0, 0, 4.5f, hub);
            c.Restore();
        }));
        Text("Name", Name(piece, s), 80, 28, 400, 13, _p.Grey);
        Text("Value", "{f1V}", 80, 55, 300, 28, Palette.Text);
        Text("Unit", "RPM", 6, 55, 500, 12, _p.Title.WithAlpha(204), after: true);
    }

    private void Value(Piece piece)
    {
        SensorState? s = Find(piece.Sensor);
        Feed f = Read("f1", piece.Sensor, piece.Min, piece.Max);
        Text("Name", Name(piece, s), 1, 16, 600, 13, _p.Title, spacing: 1.5f);
        bool one = f.Unit.Length == 1;
        Text("Value", one ? V("f1", 'T') : "{f1V}", -1, 70, 300, 54, Palette.Text, spacing: -1, glow: "f1C");
        if (!one)
        {
            Text("Unit", f.Unit.Trim(), 6, 70, 500, 17, _p.Title, after: true);
        }
    }

    private void Bar(Piece piece)
    {
        SensorState? s = Find(piece.Sensor);
        float w = _s.Width;
        Read("f1", piece.Sensor, piece.Min, piece.Max);
        Image("Track", new SKRect(0, 26, w, 33), c =>
        {
            using SKPaint p = Ink.Fill(_p.Off, .2);
            c.DrawRoundRect(0, 27, w, 5, 2.5f, 2.5f, p);
        });
        Image("Bar", new SKRect(-7, 20, w + 7, 40), c => Ink.Glow(c, 7, g =>
        {
            using SKPaint p = Ink.Fill(SKColors.White);
            g.DrawRoundRect(0, 27, w, 5, 2.5f, 2.5f, p);
        }), "f1C", new Slide("f1", 0, 27, w, 5, 7));
        Text("Name", Name(piece, s), 0, 16, 500, 13, _p.Grey);
        Text("Value", V("f1", 'T'), w, 16, 600, 14, Palette.Text, Side.Right);
    }

    private void GraphOf(Piece piece)
    {
        SensorState? s = Find(piece.Sensor);
        Feed f = Read("f1", piece.Sensor is "ram" or "vram" ? null : piece.Sensor, piece.Min, piece.Max);
        float top = piece.Flip ? 2 : 24;
        var place = new SKRect(0, top, _s.Width, Math.Max(top + 10, _s.Height - 3));
        if (!piece.Flip)
        {
            Text("Name", Name(piece, s), 0, 14, 500, 13, _p.Grey);
            Text("Value", V("f1", 'T'), _s.Width, 14, 600, 14, Palette.Text, Side.Right);
        }
        Image("Lines", new SKRect(0, top - 1, _s.Width, _s.Height), c =>
        {
            using SKPaint p = Ink.Line(_p.Off, 1, .2);
            for (int i = 0; i < 3; i++)
            {
                float y = (float)Math.Round(place.Top + (place.Height - 1) * i / 2) + .5f;
                c.DrawLine(0, y, _s.Width, y, p);
            }
        });
        SKColor high = f.Tone == Tone.Heat ? _p.Warm : _p.Pale;
        _s.Elements.Add(new Graph("Past", place, "f1", c =>
        {
            using SKPaint p = Ink.Fill(SKColors.White);
            p.Shader = SKShader.CreateLinearGradient(new SKPoint(0, place.Top), new SKPoint(0, place.Bottom),
                [high.WithAlpha(190), _p.Main.WithAlpha(120), _p.Main.WithAlpha(24)], [0, .55f, 1], SKShaderTileMode.Clamp);
            c.DrawRect(place, p);
        }, Palette.Mix(_p.Main, _p.Pale, .65)));
    }

    private void Network(Piece piece)
    {
        Text("Title", string.IsNullOrWhiteSpace(piece.Label) ? (_english ? "NETWORK" : "RETE") : Clean(piece.Label), 0, 18, 600, 13, _p.Title, spacing: 2.5f);
        var down = new SKRect(0, 36, 220, 68);
        var up = new SKRect(0, 68, 220, 89);
        _s.Elements.Add(new Graph("In", down, "in", c =>
        {
            using SKPaint p = Ink.Fill(SKColors.White);
            p.Shader = Ink.Across(down, _p.Main.WithAlpha(13), _p.Main.WithAlpha(217));
            c.DrawRect(down, p);
        }, null));
        _s.Elements.Add(new Graph("Out", up, "out", c =>
        {
            using SKPaint p = Ink.Fill(SKColors.White);
            p.Shader = Ink.Across(up, _p.Pale.WithAlpha(13), _p.Pale.WithAlpha(217));
            c.DrawRect(up, p);
        }, null, true));
        Image("Axis", new SKRect(0, 67, 220, 68), c =>
        {
            using SKPaint p = Ink.Fill(_p.Main, .45);
            c.DrawRect(0, 67, 220, 1, p);
        });
        Text("InText", "↓ {in}", 0, 118, 600, 14, Palette.Text);
        Text("OutText", "↑ {out}", 220, 118, 600, 14, Palette.Text, Side.Right);
    }

    private void Volume(Piece piece)
    {
        Text("Name", string.IsNullOrWhiteSpace(piece.Label) ? "VOLUME" : Clean(piece.Label), 0, 18, 500, 12.5f, _p.Grey);
        _s.Elements.Add(new VolumeBar("Volume", new SKRect(66, 12, 176, 16), _english ? "muted" : "muto"));
    }

    private void Panel(Piece piece)
    {
        var all = new SKRect(0, 0, _s.Width, _s.Height);
        Image("Panel", all, c =>
        {
            if (piece.Flip)
            {
                using SKPaint p = Ink.Fill(_p.Dark);
                p.Shader = Ink.Across(new SKRect(0, 0, Math.Min(140, _s.Width / 2), 1), _p.Dark.WithAlpha(0), _p.Dark.WithAlpha(140));
                c.DrawRect(all, p);
                return;
            }
            using SKPaint body = Ink.Fill(_p.Dark);
            body.Shader = Ink.Down(all, _p.Dark.WithAlpha(150), _p.Dark.WithAlpha(185));
            c.DrawRoundRect(1, 1, all.Width - 2, all.Height - 2, 18, 18, body);
            using SKPaint edge = Ink.Line(_p.Off, 1, 1);
            edge.Shader = Ink.Down(all, _p.Pale.WithAlpha(90), _p.Main.WithAlpha(26));
            c.DrawRoundRect(1, 1, all.Width - 2, all.Height - 2, 18, 18, edge);
        });
    }

    /// <summary>"0.0" and the unit, as piece.lua writes them.</summary>
    public static string Format(double v, int decimals) => v.ToString("F" + decimals, CultureInfo.InvariantCulture);
}

using System.Globalization;
using System.Net.NetworkInformation;
using SensorPlus.Core;
using SkiaSharp;

namespace SensorPlus.Boards;

/// <summary>Paints the pieces for the preview, with the values of now. Same rules as piece.lua.</summary>
public sealed partial class Painter : IDisposable
{
    private sealed class Follow
    {
        public double? Now;
        public bool Still = true;
    }

    /// <summary>A scene between two frames: when it was last looked at, and what it showed.</summary>
    private sealed class Moment
    {
        public double At = -1;
        public int Shown;
        public bool Alarm;
        public Dictionary<string, State> Feeds = [];
    }

    private readonly Dictionary<Scene, Moment> _moments = [];
    private readonly List<NetworkInterface> _cards = [];
    private DateTime _cardsAt;
    private bool _net;
    private double _barsAt;
    private int _readings;

    private readonly Dictionary<(Scene, string), SKImage> _pictures = [];
    private readonly Dictionary<(Scene, string), Follow> _follow = [];
    private readonly Dictionary<Scene, double> _angle = [];
    private readonly List<double> _in = [];
    private readonly List<double> _out = [];
    private readonly Random _dice = new(4);
    private readonly double[] _bars = new double[Spectrum.Bars];
    private readonly Dictionary<string, SensorState> _sensors = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, SensorState> Sensors => _sensors;
    private long _received = -1;
    private long _sent;
    private DateTime _asked;
    private double _time;

    /// <summary>Invented network traffic and drives, for the pictures of the program.</summary>
    public bool Demo { get; set; }

    /// <summary>Last values of a sensor, oldest first.</summary>
    public Func<string, IReadOnlyList<double>> Past { get; set; } = _ => [];

    public DateTime? Clock { get; set; }

    /// <summary>What the PC is playing: a bar from 0 to 1 for each band. Null: an invented one.</summary>
    public Func<double[]?>? Music { get; set; }

    /// <summary>Volume of Windows from 0 to 1; null when there is no sound device.</summary>
    public Func<(double Level, bool Muted)?>? Volume { get; set; }

    public void Values(IReadOnlyList<SensorState> all)
    {
        _sensors.Clear();
        foreach (SensorState s in all)
        {
            _sensors.TryAdd(s.Raw.Id, s);
        }
        _readings++;
        if (_net || Demo)
        {
            Traffic();
        }
    }

    private void Traffic()
    {
        if (Demo)
        {
            for (int i = _in.Count == 0 ? 220 : 1; i > 0; i--)
            {
                double t = _in.Count + _time;
                _in.Add(2e5 * (1.3 + Math.Sin(t / 9) + .5 * Math.Sin(t / 3.1) + _dice.NextDouble() * .3));
                _out.Add(9e4 * (1.3 + Math.Sin(t / 7 + 2) + .5 * Math.Sin(t / 2.3) + _dice.NextDouble() * .3));
                Trim();
            }
            return;
        }
        DateTime now = DateTime.UtcNow;
        double seconds = (now - _asked).TotalSeconds;
        if (seconds < .9)
        {
            return;
        }
        long received = 0;
        long sent = 0;
        try
        {
            // the list of the network cards is long to make, their counters are not
            if (now - _cardsAt > TimeSpan.FromSeconds(30) || now < _cardsAt)
            {
                _cardsAt = now;
                _cards.Clear();
                _cards.AddRange(NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up
                    && n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.GetIPProperties().GatewayAddresses.Count > 0));
            }
            foreach (NetworkInterface n in _cards)
            {
                IPInterfaceStatistics s = n.GetIPStatistics();
                (received, sent) = (received + s.BytesReceived, sent + s.BytesSent);
            }
        }
        catch (Exception e) when (e is NetworkInformationException or PlatformNotSupportedException)
        {
            _cardsAt = default;
            return;
        }
        if (_received >= 0 && received >= _received && sent >= _sent)
        {
            _in.Add((received - _received) / seconds);
            _out.Add((sent - _sent) / seconds);
            Trim();
        }
        (_received, _sent, _asked) = (received, sent, now);

        void Trim()
        {
            foreach (List<double> l in new[] { _in, _out })
            {
                if (l.Count > 400)
                {
                    l.RemoveAt(0);
                }
            }
        }
    }

    private sealed record State(double Part, string Text, string Number, SKColor Colour, double Value, bool There);

    private static string Big(double v, string unit)
    {
        string[] steps = ["", "k", "M", "G", "T"];
        int i = 0;
        while (v >= 1000 && i < 4)
        {
            (v, i) = (v / 1000, i + 1);
        }
        return v.ToString(i == 0 ? "0" : "0.0", CultureInfo.InvariantCulture) + " " + steps[i] + unit;
    }

    private State Read(Scene s, Feed f, double seconds, Motion motion)
    {
        const double gb = 1024.0 * 1024 * 1024;
        double v = 0;
        double all = 0;
        bool there = false;
        SensorState? sensor = f.Id != null ? Sensors.GetValueOrDefault(f.Id) : null;
        switch (f.Source)
        {
            case Source.Sensor:
                there = sensor?.Value != null;
                v = sensor?.Value ?? 0;
                break;
            case Source.Share:
                v = sensor?.Value ?? 0;
                all = f.Total != null ? Sensors.GetValueOrDefault(f.Total)?.Value ?? 0 : 0;
                there = all > 0;
                break;
            case Source.Ram:
                (v, all) = Demo ? (21.4 * gb, 64 * gb) : Memory();
                there = all > 0;
                break;
            case Source.Drive:
                (v, all) = Demo ? ((180 + f.Id![0] % 7 * 210) * gb, 1863 * gb) : Room(f.Id!);
                there = all > 0;
                break;
        }
        if (!_follow.TryGetValue((s, f.Name), out Follow? w))
        {
            _follow[(s, f.Name)] = w = new Follow();
        }
        // a change too small to be seen is not worth an animation
        double near = f.Source == Source.Sensor ? (f.Max - f.Min) / 250 : gb / 20;
        double now = w.Now is { } a && Math.Abs(v - a) >= near && motion != Motion.Still ? a + (v - a) * (1 - Math.Exp(-5 * seconds)) : v;
        (w.Now, w.Still) = (now, now == v);
        double part;
        string number;
        string text;
        if (f.Source == Source.Sensor)
        {
            part = (now - f.Min) / (f.Max - f.Min);
            number = Maker.Format(now, f.Decimals);
            text = f.Unit is " B" or " B/s" ? Big(now, f.Unit[1..]) : number + f.Unit;
            number = f.Unit is " B" or " B/s" ? text.Split(' ')[0] : number;
        }
        else if (f.Source == Source.Drive)
        {
            part = all > 0 ? 1 - now / all : 0;
            number = Maker.Format(part * 100, 0) + "%";
            double g = now / gb;
            text = (g >= 1000 ? Maker.Format(g / 1024, 1) + " TB " : Maker.Format(g, 0) + " GB ") + s.Free;
        }
        else
        {
            part = all > 0 ? now / all : 0;
            number = Maker.Format(now / gb, 1);
            text = number + " GB";
        }
        part = there ? Math.Clamp(part, 0, 1) : 0;
        Palette p = s.Palette;
        SKColor c = f.Tone switch
        {
            Tone.Heat => p.Heat(20 + part * 80),
            Tone.Full => part >= .9 ? p.Warm : Palette.Mix(p.Main, p.Pale, .3),
            _ => Palette.Mix(p.Main, p.Pale, .15 + part * .6),
        };
        if (sensor?.Alarm == AlarmState.Alarm)
        {
            c = Palette.Mix(p.Hot, p.Pale, .25 + .25 * Math.Sin(_time * 6));
        }
        return new State(part, there ? text : "--", there ? number : "--", c, now, there);
    }

    private (double, double) _memory;
    private int _memoryAt = -1;

    private (double Used, double All) Memory()
    {
        if (_memoryAt == _readings)
        {
            return _memory;
        }
        _memoryAt = _readings;
        if (!OperatingSystem.IsWindows())
        {
            GCMemoryInfo g = GC.GetGCMemoryInfo();
            return _memory = (g.MemoryLoadBytes, g.TotalAvailableMemoryBytes);
        }
        var m = new MemoryStatus { Length = 64 };
        return _memory = GlobalMemoryStatusEx(ref m) ? (m.TotalPhysical - m.AvailablePhysical, m.TotalPhysical) : (0, 0);
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint Load;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong A, B, C, D, E;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus m);

    private readonly Dictionary<string, (DateTime At, (double, double) Room)> _rooms = [];

    private (double, double) Room(string drive)
    {
        DateTime now = DateTime.UtcNow;
        if (!_rooms.TryGetValue(drive, out (DateTime At, (double, double) Room) known) || now - known.At > TimeSpan.FromSeconds(10) || now < known.At)
        {
            _rooms[drive] = known = (now, Look(drive));
        }
        return known.Room;
    }

    private static (double, double) Look(string drive)
    {
        try
        {
            var d = new DriveInfo(drive);
            return d.IsReady ? (d.TotalFreeSpace, d.TotalSize) : (0, 0);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return (0, 0);
        }
    }

    /// <summary>The time goes on: blades, bars and lights move at the next look.</summary>
    public void Step(double seconds) => _time += seconds;

    /// <summary>Seconds to the next look worth taking at a scene; null: nothing moves until there are new readings.</summary>
    public double? Next(Scene s, Motion motion)
    {
        bool still = motion == Motion.Still;
        double calm = motion == Motion.Smooth ? .05 : .125;
        Moment? m = _moments.GetValueOrDefault(s);
        if (m == null)
        {
            return 0;
        }
        if (!still && s.Has<Spectrum>())
        {
            return motion == Motion.Smooth ? .04 : .05;
        }
        if (!still && s.Elements.OfType<Rotor>().Any(r => m.Feeds.GetValueOrDefault(r.Feed) is { Value: > 0 }))
        {
            return motion == Motion.Smooth ? .04 : .08;
        }
        if (!still && (m.Alarm || s.Feeds.Any(f => _follow.TryGetValue((s, f.Name), out Follow? w) && !w.Still)))
        {
            return calm;
        }
        return s.Has<VolumeBar>() ? still ? .5 : .2 : s.Clock ? 1 : null;
    }

    /// <summary>Looks at the values of now. True when the scene has something else to show than the last time.</summary>
    public bool Look(Scene s, Motion motion)
    {
        if (!_moments.TryGetValue(s, out Moment? m))
        {
            _moments[s] = m = new Moment();
        }
        double seconds = m.At < 0 ? 0 : Math.Min(.5, _time - m.At);
        m.At = _time;
        var hash = new HashCode();
        m.Feeds.Clear();
        foreach (Feed f in s.Feeds)
        {
            State t = m.Feeds[f.Name] = Read(s, f, seconds, motion);
            hash.Add(t.Text);
            hash.Add(t.Number);
            hash.Add((int)(t.Part * 500));
            hash.Add((uint)t.Colour);
            hash.Add(t.There);
        }
        m.Alarm = s.Feeds.Any(f => f.Id != null && _sensors.GetValueOrDefault(f.Id)?.Alarm == AlarmState.Alarm)
            || s.Watch.Any(w => _sensors.GetValueOrDefault(w.Id)?.Alarm == AlarmState.Alarm);
        hash.Add(m.Alarm ? _time : 0);
        if (s.Clock)
        {
            hash.Add((Clock ?? DateTime.Now).Ticks / TimeSpan.TicksPerMinute);
        }
        foreach (Element e in s.Elements)
        {
            switch (e)
            {
                case Graph:
                    hash.Add(_readings);
                    break;
                case Rotor r when motion != Motion.Still:
                    double turn = Math.Min(Math.Max(0, m.Feeds[r.Feed].Value) / 1000 * .3 * seconds, .4 / r.Blades);
                    hash.Add(_angle[s] = (_angle.GetValueOrDefault(s) + turn) % 1);
                    break;
                case Spectrum b:
                    Bars(motion);
                    foreach (double h in _bars)
                    {
                        hash.Add((int)(h * b.Place.Height * s.Scale));
                    }
                    break;
                case VolumeBar:
                    hash.Add(Demo || Volume == null ? null : Volume());
                    break;
            }
        }
        int now = hash.ToHashCode();
        bool other = now != m.Shown;
        m.Shown = now;
        return other;
    }

    private void Bars(Motion motion)
    {
        double seconds = Math.Min(.2, _time - _barsAt);
        _barsAt = _time;
        if (motion == Motion.Still)
        {
            Array.Clear(_bars);
            return;
        }
        if (Music != null && !Demo)
        {
            double[]? now = Music();
            for (int i = 0; i < _bars.Length; i++)
            {
                double to = now != null && i < now.Length ? now[i] : 0;
                // up at once, down slowly
                _bars[i] = Math.Max(to, _bars[i] - seconds * 2.2);
            }
            return;
        }
        for (int i = 0; i < _bars.Length; i++)
        {
            double wave = Math.Max(0, .5 + .5 * Math.Sin(_time * 2.2 + i * .55) * Math.Sin(_time * 1.3 + i * .17)) * (1 - i / 80.0);
            _bars[i] += (Math.Clamp(wave * (.6 + .4 * Math.Sin(i * 12.9 + _time * 5)), .03, 1) - _bars[i]) * Math.Min(1, seconds * 9);
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\{(\w+)\}")]
    private static partial System.Text.RegularExpressions.Regex Marks();

    /// <summary>Looks and paints. The canvas is already moved to the piece, in points of the monitor.</summary>
    public void Draw(SKCanvas c, Scene s)
    {
        Look(s, Motion.Smooth);
        Paint(c, s);
    }

    /// <summary>Paints what the last look saw.</summary>
    public void Paint(SKCanvas c, Scene s)
    {
        Dictionary<string, State> f = _moments[s].Feeds;
        Palette p = s.Palette;
        SKColor hot = p.Main;
        byte glow = 255;
        string title = "";
        if (s.Hottest.Count > 0)
        {
            hot = p.Heat(s.Hottest.Where(h => f[h.Feed].There).Select(h => f[h.Feed].Value + h.Plus).DefaultIfEmpty(0).Max());
            title = s.Feeds.Any(x => x.Source == Source.Sensor && f[x.Name].There) ? Demo ? "MY PC" : Environment.MachineName : s.Closed.ToUpperInvariant();
            foreach ((string id, string label) in s.Watch)
            {
                if (Sensors.GetValueOrDefault(id)?.Alarm == AlarmState.Alarm)
                {
                    (hot, title, glow) = (p.Hot, s.Alarm + " " + label, (byte)(150 + 105 * Math.Sin(_time * 6)));
                    break;
                }
            }
        }
        SKColor Colour(string name) => name switch
        {
            "hot" => hot,
            "rim" => Palette.Mix(hot, SKColors.White, .38),
            _ => name[^1] == 'N' ? Palette.Mix(f[name[..^1]].Colour, SKColors.White, .25) : f[name[..^1]].Colour,
        };
        string Fill(string text) => !text.Contains('{') ? text : Marks().Replace(text, m => m.Groups[1].Value switch
        {
            "title" => title,
            "time" => (Clock ?? DateTime.Now).ToString("HH:mm", CultureInfo.InvariantCulture),
            "date" => Date(s, Clock ?? DateTime.Now),
            "in" => Big(_in.LastOrDefault(), "B/s"),
            "out" => Big(_out.LastOrDefault(), "B/s"),
            var k => k[^1] == 'T' ? f[k[..^1]].Text : f[k[..^1]].Number,
        });

        c.Save();
        c.ClipRect(new SKRect(0, 0, s.PixelWidth, s.PixelHeight));
        c.Scale(s.Scale);
        float end = 0;
        foreach (Element e in s.Elements)
        {
            switch (e)
            {
                case Picture pic:
                    c.Save();
                    if (pic.Mask is Wedge w)
                    {
                        c.ClipPath(Slice(w, (float)f[w.Feed].Part), antialias: true);
                    }
                    else if (pic.Mask is Slide v)
                    {
                        float part = (float)f[v.Feed].Part;
                        c.ClipRect(new SKRect(v.X - v.Room, v.Y - v.Room, part > 0 ? v.X + part * (v.Width + v.Room * .6f) : v.X - v.Room, v.Y + v.Height + v.Room));
                    }
                    Put(c, s, pic.Name, pic.Place, pic.Draw, pic.Tint == null ? null : Colour(pic.Tint).WithAlpha(pic.Pulse ? glow : (byte)255));
                    c.Restore();
                    break;
                case Label t:
                    end = Write(c, t, Fill(t.Text), t.Tint != null ? Colour(t.Tint) : t.Color, t.Glow != null ? Colour(t.Glow) : null, end);
                    break;
                case Graph g:
                    Curve(c, s, g);
                    break;
                case Rotor r:
                    c.Save();
                    c.Translate(r.X, r.Y);
                    c.RotateDegrees((float)_angle.GetValueOrDefault(s) * 360);
                    c.Translate(-r.Size / 2, -r.Size / 2);
                    Put(c, s, r.Name, new SKRect(0, 0, r.Size, r.Size), r.Draw, null);
                    c.Restore();
                    break;
                case Spectrum m:
                    float step = m.Place.Width / Spectrum.Bars;
                    for (int i = 0; i < Spectrum.Bars; i++)
                    {
                        using SKPaint bar = Ink.Fill(Palette.Mix(m.From, m.To, i / (double)Spectrum.Bars), .75);
                        float h = Math.Max(2, (float)_bars[i] * m.Place.Height);
                        c.DrawRect(m.Place.Left + i * step, m.Place.Bottom - h, step * .6f, h, bar);
                    }
                    break;
                case VolumeBar v:
                    (double Level, bool Muted)? sound = Demo || Volume == null ? (.62, false) : Volume();
                    using (SKPaint off = Ink.Fill(p.Off, .2))
                    using (SKPaint on = Ink.Fill(Palette.Mix(p.Main, p.Pale, .4)))
                    {
                        c.DrawRect(v.Place, off);
                        c.DrawRect(v.Place.Left, v.Place.Top, v.Place.Width * (float)(sound is { Muted: false } on1 ? on1.Level : 0), v.Place.Height, on);
                    }
                    Write(c, new Label("", "", s.Width, 19, 600, 13.5f, SKColors.White, Side.Right), sound == null ? "--" : sound.Value.Muted ? v.Muted : Maker.Format(sound.Value.Level * 100, 0) + "%", SKColors.White, null, 0);
                    break;
            }
        }
        c.Restore();
    }

    private static string Date(Scene s, DateTime t) => $"{s.Days[(int)t.DayOfWeek]} {t.Day} {s.Months[t.Month - 1]} {t.Year}";

    private static SKPath Slice(Wedge w, float part)
    {
        var path = new SKPath();
        float sweep = w.Sweep * part + Math.Sign(w.Sweep) * .1f;
        var outer = new SKRect(w.X - w.Outer, w.Y - w.Outer, w.X + w.Outer, w.Y + w.Outer);
        var inner = new SKRect(w.X - w.Inner, w.Y - w.Inner, w.X + w.Inner, w.Y + w.Inner);
        if (Math.Abs(sweep) >= 359.9f)
        {
            path.FillType = SKPathFillType.EvenOdd;
            path.AddOval(outer);
            path.AddOval(inner);
            return path;
        }
        path.ArcTo(outer, w.Start, sweep, true);
        path.ArcTo(inner, w.Start + sweep, -sweep, false);
        path.Close();
        return path;
    }

    private void Put(SKCanvas c, Scene s, string name, SKRect place, Action<SKCanvas> draw, SKColor? tint)
    {
        if (!_pictures.TryGetValue((s, name), out SKImage? image))
        {
            using SKBitmap b = Ink.Bitmap(place.Width, place.Height, s.Scale, g =>
            {
                g.Translate(-place.Left, -place.Top);
                draw(g);
            });
            _pictures[(s, name)] = image = SKImage.FromBitmap(b);
        }
        using var p = new SKPaint { FilterQuality = SKFilterQuality.Medium, IsAntialias = true };
        using SKColorFilter? filter = tint is { } t ? SKColorFilter.CreateBlendMode(t, SKBlendMode.Modulate) : null;
        p.ColorFilter = filter;
        c.DrawImage(image, place, p);
    }

    private static float Write(SKCanvas c, Label t, string text, SKColor colour, SKColor? glow, float before)
    {
        using var font = new SKFont(Ink.Face(t.Weight), t.Size) { Subpixel = true, Edging = SKFontEdging.Antialias };
        float[] widths = t.Spacing == 0 ? [] : text.Select(ch => font.MeasureText(font.Typeface.GetGlyphs(ch.ToString())) + t.Spacing).ToArray();
        float width = t.Spacing == 0 ? font.MeasureText(font.Typeface.GetGlyphs(text)) : widths.Sum();
        float x = (t.After ? before : 0) + t.X - (t.Side == Side.Center ? width / 2 : t.Side == Side.Right ? width : 0);
        void All(SKPaint p)
        {
            if (t.Spacing == 0)
            {
                c.DrawText(text, x, t.Base, font, p);
                return;
            }
            float at = x;
            for (int i = 0; i < text.Length; i++)
            {
                c.DrawText(text[i].ToString(), at, t.Base, font, p);
                at += widths[i];
            }
        }
        if (glow is { } g)
        {
            using SKMaskFilter blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 6);
            using SKPaint light = Ink.Fill(g, .78);
            light.MaskFilter = blur;
            All(light);
        }
        using var ink = new SKPaint { Color = colour, IsAntialias = true };
        All(ink);
        return x + width;
    }

    private void Curve(SKCanvas c, Scene s, Graph g)
    {
        IReadOnlyList<double> all = g.Feed switch
        {
            "in" => _in,
            "out" => _out,
            _ => s.Feeds.First(f => f.Name == g.Feed).Id is { } id ? Past(id) : [],
        };
        int room = (int)g.Place.Width;
        List<double> v = all.Skip(Math.Max(0, all.Count - room)).ToList();
        if (v.Count < 2)
        {
            return;
        }
        (double min, double max) = (0, Math.Max(1, v.Max() * 1.1));
        if (g.Feed is not ("in" or "out"))
        {
            Feed f = s.Feeds.First(x => x.Name == g.Feed);
            (min, max) = (f.Min, f.Max);
        }
        using var line = new SKPath();
        using var body = new SKPath();
        float foot = g.Down ? g.Place.Top : g.Place.Bottom;
        float X(int i) => g.Place.Right - (v.Count - 1 - i);
        body.MoveTo(X(0), foot);
        for (int i = 0; i < v.Count; i++)
        {
            float h = (float)Math.Clamp((v[i] - min) / (max - min), 0, 1) * g.Place.Height;
            var at = new SKPoint(X(i), g.Down ? g.Place.Top + h : g.Place.Bottom - h);
            body.LineTo(at);
            if (i == 0)
            {
                line.MoveTo(at);
            }
            else
            {
                line.LineTo(at);
            }
        }
        body.LineTo(X(v.Count - 1), foot);
        body.Close();
        c.Save();
        c.ClipPath(body, antialias: true);
        Put(c, s, g.Name, g.Place, g.Fill, null);
        c.Restore();
        if (g.Line is { } k)
        {
            using SKPaint p = Ink.Line(k, 1.5f);
            p.StrokeJoin = SKStrokeJoin.Round;
            c.DrawPath(line, p);
        }
    }

    /// <summary>Lets go of the pictures of scenes no more in use.</summary>
    public void Keep(IReadOnlyCollection<Scene> used)
    {
        foreach ((Scene, string) key in _pictures.Keys.Where(k => !used.Contains(k.Item1)).ToList())
        {
            _pictures.Remove(key, out SKImage? image);
            image?.Dispose();
        }
        foreach ((Scene, string) key in _follow.Keys.Where(k => !used.Contains(k.Item1)).ToList())
        {
            _follow.Remove(key);
        }
        foreach (Scene key in _moments.Keys.Where(k => !used.Contains(k)).ToList())
        {
            _moments.Remove(key);
        }
        _net = used.Any(s => s.Elements.OfType<Graph>().Any(g => g.Feed is "in" or "out"));
        foreach (Scene key in _angle.Keys.Where(k => !used.Contains(k)).ToList())
        {
            _angle.Remove(key);
        }
    }

    public void Dispose() => Keep([]);
}

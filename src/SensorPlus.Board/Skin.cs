using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using SensorPlus.Core;
using SkiaSharp;

namespace SensorPlus.Boards;

/// <summary>Writes a scene as a skin of Rainmeter: the .ini and its pictures.</summary>
public static class Skin
{
    // height of Inter over the base line, as Rainmeter places it
    private const float Ascent = .96875f;

    private static string N(double v) => v.ToString("0.#####", CultureInfo.InvariantCulture);

    private static string N(SKColor c, bool alpha = true) => alpha && c.Alpha < 255 ? $"{c.Red},{c.Green},{c.Blue},{c.Alpha}" : $"{c.Red},{c.Green},{c.Blue}";

    /// <summary>{f1T} for the scene, #f1T# for Rainmeter.</summary>
    private static string Words(string text) => Regex.Replace(text, @"\{(\w+)\}", "#$1#");

    /// <summary>What Rainmeter reads without mistakes: UTF-16 with its mark, Windows line ends.</summary>
    public static byte[] Unicode(string text) => [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(text.TrimStart('\uFEFF').ReplaceLineEndings("\r\n"))];

    /// <summary>What every piece needs: fonts, scripts, and an empty skin for each place, so that Rainmeter knows them all from the start.</summary>
    public static Dictionary<string, byte[]> Shared()
    {
        var files = new Dictionary<string, byte[]>();
        foreach (string f in Ink.FontFiles)
        {
            files["@Resources/" + f] = Ink.Resource(f);
        }
        foreach (string f in new[] { "piece.lua", "rotor.lua", "music.lua" })
        {
            files["@Resources/Scripts/" + f] = Unicode(Encoding.UTF8.GetString(Ink.Resource("Scripts/" + f)));
        }
        for (int slot = 1; slot <= Piece.Most; slot++)
        {
            files[Dashboard.Folder(slot) + "/" + Dashboard.File] = Unicode("[Rainmeter]\nUpdate=-1\n\n[Metadata]\nName=Sensor Plus\nInformation=Free place: made by the editor of Sensor Plus\n\n[Empty]\nMeter=Image\nW=1\nH=1\n");
        }
        return files;
    }

    /// <summary>All the files of a dashboard, from the folder SensorPlus of the skins.</summary>
    public static Dictionary<string, byte[]> Files(Board board, IReadOnlyList<SensorState> all, bool english)
    {
        Dictionary<string, byte[]> files = Shared();
        var maker = new Maker(board, all, english);
        foreach (Piece p in board.Pieces)
        {
            foreach ((string name, byte[] data) in Files(p, maker.Make(p)))
            {
                files[name] = data;
            }
        }
        return files;
    }

    /// <summary>
    /// Pictures are named after what they show: a changed one is a new file, because Rainmeter keeps the ones it uses in memory.
    /// </summary>
    public static Dictionary<string, byte[]> Files(Piece piece, Scene scene)
    {
        var files = new Dictionary<string, byte[]>();
        string folder = Dashboard.Folder(piece.Slot) + "/";
        string Store(string name, float w, float h, Action<SKCanvas> draw)
        {
            byte[] png = Ink.Png(w, h, scene.Scale, draw);
            string file = name.ToLowerInvariant() + "-" + Convert.ToHexString(SHA256.HashData(png))[..10].ToLowerInvariant() + ".png";
            files[folder + file] = png;
            return file;
        }
        files[folder + Dashboard.File] = Unicode(Ini(piece, scene, Store));
        return files;
    }

    /// <summary>Pictures of a piece no more in use.</summary>
    public static void Sweep(string folder, IEnumerable<string> kept)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }
        HashSet<string> names = kept.Select(k => Path.GetFileName(k)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string f in Directory.GetFiles(folder, "*.png").Where(f => !names.Contains(Path.GetFileName(f))))
        {
            try
            {
                File.Delete(f);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // still shown by Rainmeter: it goes away the next time
            }
        }
    }

    private static string Ini(Piece piece, Scene s, Func<string, float, float, Action<SKCanvas>, string> store)
    {
        float k = s.Scale;
        int Px(float v) => (int)Math.Round(v * k);
        bool turning = s.Has<Rotor>();
        bool music = s.Has<Spectrum>();
        bool script = s.Feeds.Count > 0 || s.Clock;
        // milliseconds between two updates, and how many of them make a second
        int update = music ? 40 : turning ? 80 : script ? 200 : s.Has<VolumeBar>() ? 200 : s.Has<Graph>() ? 1000 : -1;
        int second = update <= 0 ? 1 : Math.Max(1, 1000 / update);
        var b = new StringBuilder();
        void Section(string name, params string[] lines)
        {
            b.Append('[').Append(name).Append("]\n");
            foreach (string l in lines)
            {
                b.Append(l).Append('\n');
            }
            b.Append('\n');
        }
        string divider = "UpdateDivider=" + second;
        const string still = "UpdateDivider=-1";
        const string live = "MeterStyle=Live";

        // the group lets the program calm every piece with one word, while a game runs
        Section("Rainmeter", ["Update=" + update, "Group=SensorPlus", "AccurateText=1", "SkinWidth=" + s.PixelWidth, "SkinHeight=" + s.PixelHeight,
            .. script ? new[] { "OnRefreshAction=[!UpdateMeter *][!Redraw]" } : []]);
        Section("Metadata", "Name=Sensor Plus", "Information=" + piece.Kind + ": made by the editor of Sensor Plus, which writes this file again at every change",
            "Author=DeathWalkeR", "License=MIT");
        if (script)
        {
            List<string> variables = ["Calm=0", "; Written by the script"];
            foreach (Feed f in s.Feeds)
            {
                variables.AddRange([$"{f.Name}P=0", $"{f.Name}T=--", $"{f.Name}V=--", $"{f.Name}C={N(s.Palette.Main)}", $"{f.Name}N={N(s.Palette.Main)}"]);
            }
            if (s.Hottest.Count > 0)
            {
                variables.AddRange(["hot=" + N(s.Palette.Main), "rim=" + N(s.Palette.Pale), "glow=255", "title="]);
            }
            if (s.Clock)
            {
                variables.AddRange(["time=", "date="]);
            }
            Section("Variables", [.. variables]);
        }
        else
        {
            Section("Variables", "Calm=0");
        }
        void Plugin(string name, string? id, string value, params string[] more) =>
            Section(name, ["Measure=Plugin", "Plugin=SensorPlus", "Sensor=" + (id ?? "-"), "Value=" + value, divider, .. more]);
        foreach (Feed f in s.Feeds)
        {
            string[] range = ["MinValue=" + N(f.Min), "MaxValue=" + N(f.Max)];
            switch (f.Source)
            {
                case Source.Ram:
                    Section("M" + f.Name, "Measure=PhysicalMemory", divider);
                    Section("T" + f.Name, "Measure=PhysicalMemory", "Total=1", divider);
                    break;
                case Source.Drive:
                    Section("M" + f.Name, "Measure=FreeDiskSpace", "Drive=" + f.Id, "IgnoreRemovable=0", "UpdateDivider=" + second * 10);
                    Section("T" + f.Name, "Measure=FreeDiskSpace", "Drive=" + f.Id, "Total=1", "IgnoreRemovable=0", "UpdateDivider=" + second * 10);
                    break;
                default:
                    Plugin("M" + f.Name, f.Id, "Current", range);
                    Plugin("A" + f.Name, f.Id, "Alarm");
                    Plugin("N" + f.Name, f.Id, "Name");
                    if (f.Total != null)
                    {
                        Plugin("T" + f.Name, f.Total, "Current");
                    }
                    break;
            }
        }
        for (int i = 0; i < s.Watch.Count; i++)
        {
            Plugin("W" + (i + 1), s.Watch[i].Id, "Alarm");
        }
        if (script)
        {
            Palette p = s.Palette;
            // the numbers move five times a second, also in a piece whose fan moves more often
            int every = Math.Max(1, (int)Math.Round(200.0 / update));
            List<string> lines = ["Measure=Script", "UpdateDivider=" + every, @"ScriptFile=#@#Scripts\piece.lua", "Period=" + every * update, "Main=" + N(p.Main), "Pale=" + N(p.Pale), "Warm=" + N(p.Warm), "Hot=" + N(p.Hot),
                "Free=" + s.Free, "Closed=" + s.Closed, "Alarm=" + s.Alarm];
            // a unit begins with a space, which Rainmeter would take away
            lines.AddRange(s.Feeds.Select((f, i) => $"Feed{i + 1}={f.Name}|{f.Source.ToString().ToLowerInvariant()}|{N(f.Min)}|{N(f.Max)}|{f.Tone.ToString().ToLowerInvariant()}|{f.Decimals}|{f.Unit.Replace(' ', '_')}"));
            lines.AddRange(s.Watch.Select((w, i) => $"Watch{i + 1}={w.Label}"));
            if (s.Hottest.Count > 0)
            {
                lines.Add("Hottest=" + string.Join(';', s.Hottest.Select(h => h.Feed + "|" + N(h.Plus))));
            }
            if (s.Clock)
            {
                lines.AddRange(["Clock=1", "Days=" + string.Join('|', s.Days), "Months=" + string.Join('|', s.Months)]);
            }
            Section("Script", [.. lines]);
        }
        Section("Live", "DynamicVariables=1", still, "Group=Live");

        foreach (Element e in s.Elements)
        {
            switch (e)
            {
                case Picture p:
                {
                    string file = store(p.Name, p.Place.Width, p.Place.Height, c =>
                    {
                        c.Translate(-p.Place.Left, -p.Place.Top);
                        p.Draw(c);
                    });
                    List<string> l = ["Meter=Image", @"ImageName=#CURRENTPATH#" + file];
                    float x = p.Place.Left;
                    float y = p.Place.Top;
                    if (p.Mask is Wedge w)
                    {
                        float left = w.X - w.Outer;
                        float top = w.Y - w.Outer;
                        string sweep = $"(({N(w.Sweep / Math.Abs(w.Sweep) * .002)})+#{w.Feed}P#*{N(w.Sweep * Math.PI / 180)})";
                        Section(p.Name + "Mask", "Meter=Roundline", live, "X=" + Px(left), "Y=" + Px(top), "W=" + Px(w.Outer * 2), "H=" + Px(w.Outer * 2),
                            "StartAngle=" + N(w.Start * Math.PI / 180), "RotationAngle=" + sweep, "LineStart=" + N(w.Inner * k), "LineLength=" + N(w.Outer * k),
                            "Solid=1", "LineColor=255,255,255", "AntiAlias=1");
                        (x, y) = (x - left, y - top);
                        l.Add($"Container={p.Name}Mask");
                    }
                    else if (p.Mask is Slide v)
                    {
                        Section(p.Name + "Mask", "Meter=Image", live, "X=" + Px(v.X - v.Room), "Y=" + Px(v.Y - v.Room),
                            $"W=(#{v.Feed}P# > 0 ? {N(v.Room * k)} + #{v.Feed}P# * {N((v.Width + v.Room * .6) * k)} : 1)", "H=" + Px(v.Height + v.Room * 2), "SolidColor=255,255,255");
                        (x, y) = (x - v.X + v.Room, y - v.Y + v.Room);
                        l.Add($"Container={p.Name}Mask");
                    }
                    l.AddRange(["X=" + Px(x), "Y=" + Px(y)]);
                    if (p.Tint != null)
                    {
                        l.AddRange([live, $"ImageTint=#{p.Tint}#" + (p.Pulse ? ",#glow#" : "")]);
                    }
                    else
                    {
                        l.Add(p.Mask != null ? live : still);
                    }
                    Section(p.Name, [.. l]);
                    break;
                }
                case Label t:
                {
                    bool moving = t.Text.Contains('{') || t.Tint != null || t.Glow != null;
                    List<string> l = ["Meter=String", "X=" + (t.After ? Px(t.X) + "R" : Px(t.X).ToString(CultureInfo.InvariantCulture)), "Y=" + (int)Math.Round((t.Base - Ascent * t.Size) * k),
                        "FontFace=Inter", "FontWeight=" + t.Weight, "FontSize=" + N(t.Size * k * .75), "FontColor=" + (t.Tint != null ? $"#{t.Tint}#" : N(t.Color)),
                        "StringAlign=" + t.Side, "AntiAlias=1"];
                    int inline = 1;
                    void Inline(string text) => l.Add("InlineSetting" + (inline++ == 1 ? "" : (inline - 1).ToString(CultureInfo.InvariantCulture)) + "=" + text);
                    if (t.Spacing != 0)
                    {
                        Inline($"CharacterSpacing | 0 | {N(t.Spacing * k * .75)}");
                    }
                    if (t.Glow != null)
                    {
                        Inline($"Shadow | 0 | 0 | {N(7 * k)} | #{t.Glow}#,200");
                    }
                    string text = Words(t.Text);
                    if (text.Contains("#in#") || text.Contains("#out#"))
                    {
                        string net = text.Contains("#in#") ? "In" : "Out";
                        l.AddRange(["MeasureName=Net" + net, "AutoScale=1", "NumOfDecimals=1", "Text=" + text.Replace("#in#", "%1B/s").Replace("#out#", "%1B/s")]);
                    }
                    else
                    {
                        l.AddRange(["Text=" + text, moving || t.After ? live : still]);
                    }
                    Section(t.Name, [.. l]);
                    break;
                }
                case Graph g:
                {
                    bool net = g.Feed is "in" or "out";
                    string measure = net ? "Net" + (g.Down ? "Out" : "In") : "M" + g.Feed;
                    if (net)
                    {
                        Section(measure, "Measure=" + measure, "Interface=Best", divider);
                    }
                    string file = store(g.Name, g.Place.Width, g.Place.Height, c =>
                    {
                        c.Translate(-g.Place.Left, -g.Place.Top);
                        g.Fill(c);
                    });
                    string[] box = ["X=" + Px(g.Place.Left), "Y=" + Px(g.Place.Top), "W=" + Px(g.Place.Width), "H=" + Px(g.Place.Height), divider];
                    Section(g.Name, ["Meter=Histogram", "MeasureName=" + measure, .. box, "PrimaryColor=255,255,255", "AutoScale=" + (net ? 1 : 0), "Flip=" + (g.Down ? 1 : 0), "AntiAlias=0"]);
                    Section(g.Name + "Fill", "Meter=Image", "ImageName=#CURRENTPATH#" + file, "X=0", "Y=0", divider, $"Container={g.Name}");
                    if (g.Line is { } line)
                    {
                        Section(g.Name + "Line", ["Meter=Line", "MeasureName=" + measure, .. box, "LineCount=1", "LineColor=" + N(line), "LineWidth=" + N(Math.Max(1, 1.5 * k)), "AntiAlias=1"]);
                    }
                    break;
                }
                case Rotor r:
                {
                    string file = store(r.Name, r.Size, r.Size, r.Draw);
                    Section(r.Name + "Turn", "Measure=Script", @"ScriptFile=#@#Scripts\rotor.lua", "Speed=M" + r.Feed, "Meter=" + r.Name, "Blades=" + r.Blades, "MinValue=0", "MaxValue=1");
                    int half = Px(r.Size / 2);
                    Section(r.Name, "Meter=Rotator", "ImageName=#CURRENTPATH#" + file, $"MeasureName={r.Name}Turn", "X=" + Px(r.X - r.Size / 2), "Y=" + Px(r.Y - r.Size / 2),
                        "W=" + Px(r.Size), "H=" + Px(r.Size), "OffsetX=" + half, "OffsetY=" + half, "AntiAlias=1", still);
                    break;
                }
                case Spectrum m:
                {
                    // measured and drawn again by the script, and only while something plays
                    Section("Music", "Measure=Script", @"ScriptFile=#@#Scripts\music.lua", "Bars=" + Spectrum.Bars);
                    Section("Audio", "Measure=Plugin", "Plugin=AudioLevel", still, "Group=Audio", "Port=Output", "FFTSize=2048", "FFTOverlap=1024", "FFTAttack=0", "FFTDecay=180", "FreqMin=60", "FreqMax=16000",
                        "Sensitivity=32", "Bands=" + (Spectrum.Bars + 1));
                    float step = m.Place.Width / Spectrum.Bars;
                    for (int i = 0; i < Spectrum.Bars; i++)
                    {
                        string c = N(Palette.Mix(m.From, m.To, i / (double)Spectrum.Bars));
                        int x = Px(m.Place.Left + i * step);
                        int w = Math.Max(1, Px(step * .6f));
                        Section("Band" + (i + 1), "Measure=Plugin", "Plugin=AudioLevel", "Parent=Audio", "Type=Band", "BandIdx=" + (i + 1), still, "Group=Audio");
                        Section("Bar" + (i + 1), "Meter=Bar", "MeasureName=Band" + (i + 1), "X=" + x, "Y=" + Px(m.Place.Top), "W=" + w, "H=" + Px(m.Place.Height), "BarOrientation=Vertical", $"BarColor={c},191", still, "Group=Bars");
                        Section("Foot" + (i + 1), "Meter=Image", "X=" + x, "Y=" + Px(m.Place.Bottom - 2), "W=" + w, "H=" + Math.Max(1, Px(2)), $"SolidColor={c},150", still);
                    }
                    break;
                }
                case VolumeBar v:
                {
                    string[] wheel = ["MouseScrollUpAction=[!CommandMeasure Level \"ChangeVolume 2\"]", "MouseScrollDownAction=[!CommandMeasure Level \"ChangeVolume -2\"]"];
                    string[] bar = ["X=" + Px(v.Place.Left), "Y=" + Px(v.Place.Top), "W=" + Px(v.Place.Width), "H=" + Px(v.Place.Height)];
                    Section("Level", "Measure=Plugin", "Plugin=Win7AudioPlugin", "MinValue=0", "MaxValue=100");
                    Section("LevelNumber", "Measure=Calc", "Formula=Level", "OnChangeAction=[!UpdateMeterGroup Level][!Redraw]", "IfCondition=LevelNumber < 0", $"IfTrueAction=[!SetOption LevelText Text \"{v.Muted}\"]",
                        "IfFalseAction=[!SetOption LevelText Text \"%1%\"]");
                    Section(v.Name + "Track", ["Meter=Image", .. bar, "SolidColor=" + N(s.Palette.Off.WithAlpha(50)), still]);
                    Section(v.Name + "Bar", ["Meter=Bar", "MeasureName=Level", .. bar, "BarOrientation=Horizontal", "BarColor=" + N(Palette.Mix(s.Palette.Main, s.Palette.Pale, .4)), still, "Group=Level"]);
                    Section(v.Name + "Mute", ["Meter=Image", "X=0", "Y=0", "W=" + Px(v.Place.Left - 4), "H=" + s.PixelHeight, "SolidColor=0,0,0,1", still,
                        "LeftMouseUpAction=[!CommandMeasure Level \"ToggleMute\"]", .. wheel]);
                    Section(v.Name + "Area", ["Meter=Image", "X=" + Px(v.Place.Left), "Y=0", "W=" + Px(v.Place.Width), "H=" + s.PixelHeight, "SolidColor=0,0,0,1", still,
                        "LeftMouseUpAction=[!CommandMeasure Level \"SetVolume $MouseX:%$\"]", .. wheel]);
                    Section("LevelText", "Meter=String", "MeasureName=LevelNumber", "X=" + s.PixelWidth, "Y=" + (int)Math.Round((19 - Ascent * 13.5) * k), "FontFace=Inter", "FontWeight=600",
                        "FontSize=" + N(13.5 * k * .75), "FontColor=255,255,255", "StringAlign=Right", "AntiAlias=1", "NumOfDecimals=0", "Text=%1%", still, "Group=Level");
                    break;
                }
            }
        }
        return b.ToString();
    }
}

using System.Collections.Concurrent;
using SkiaSharp;

namespace SensorPlus.Boards;

/// <summary>Drawing helpers, and the fonts: the same files Rainmeter gets.</summary>
public static class Ink
{
    private static readonly ConcurrentDictionary<int, SKTypeface> Faces = new();
    private static readonly (int Weight, string Name)[] Files = [(300, "Light"), (400, "Regular"), (500, "Medium"), (600, "SemiBold"), (700, "Bold"), (800, "ExtraBold")];

    public static byte[] Resource(string name)
    {
        using Stream s = typeof(Ink).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException(name);
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    public static IEnumerable<string> FontFiles => typeof(Ink).Assembly.GetManifestResourceNames().Where(n => n.StartsWith("Fonts/", StringComparison.Ordinal));

    public static SKTypeface Face(int weight) => Faces.GetOrAdd(weight, w =>
        SKTypeface.FromData(SKData.CreateCopy(Resource("Fonts/Inter-" + Files.MinBy(f => Math.Abs(f.Weight - w)).Name + ".otf"))));

    public static float Width(string text, int weight, float size, float spacing)
    {
        using var font = new SKFont(Face(weight), size) { Subpixel = true };
        return font.MeasureText(font.Typeface.GetGlyphs(text)) + spacing * text.Length;
    }

    public static SKPaint Fill(SKColor c, double alpha = 1) => new() { Color = c.WithAlpha((byte)Math.Round(255 * alpha)), IsAntialias = true };

    public static SKPaint Line(SKColor c, float width, double alpha = 1, bool round = false) => new()
    {
        Color = c.WithAlpha((byte)Math.Round(255 * alpha)),
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeWidth = width,
        StrokeCap = round ? SKStrokeCap.Round : SKStrokeCap.Butt,
    };

    /// <summary>Draws with a soft light around: the drawing itself, over a blurred copy of it.</summary>
    public static void Glow(SKCanvas c, float size, Action<SKCanvas> draw)
    {
        using SKImageFilter blur = SKImageFilter.CreateBlur(size / 2, size / 2);
        using var p = new SKPaint { ImageFilter = blur };
        c.SaveLayer(p);
        draw(c);
        c.Restore();
        draw(c);
    }

    public static void Arc(SKCanvas c, float x, float y, float r, float start, float sweep, SKPaint p)
    {
        if (Math.Abs(sweep) >= 360)
        {
            c.DrawCircle(x, y, r, p);
            return;
        }
        using var path = new SKPath();
        path.AddArc(new SKRect(x - r, y - r, x + r, y + r), start, sweep);
        c.DrawPath(path, p);
    }

    public static SKShader Across(SKRect place, SKColor from, SKColor to) =>
        SKShader.CreateLinearGradient(new SKPoint(place.Left, 0), new SKPoint(place.Right, 0), [from, to], SKShaderTileMode.Clamp);

    public static SKShader Down(SKRect place, SKColor from, SKColor to) =>
        SKShader.CreateLinearGradient(new SKPoint(0, place.Top), new SKPoint(0, place.Bottom), [from, to], SKShaderTileMode.Clamp);

    public static byte[] Png(float width, float height, float scale, Action<SKCanvas> draw)
    {
        using SKBitmap b = Bitmap(width, height, scale, draw);
        using SKData d = b.Encode(SKEncodedImageFormat.Png, 100);
        return d.ToArray();
    }

    public static SKBitmap Bitmap(float width, float height, float scale, Action<SKCanvas> draw)
    {
        // not premultiplied in the file, premultiplied while drawing
        var b = new SKBitmap(new SKImageInfo(Math.Max(1, (int)Math.Ceiling(width * scale)), Math.Max(1, (int)Math.Ceiling(height * scale)), SKColorType.Bgra8888, SKAlphaType.Premul));
        b.Erase(SKColors.Transparent);
        using var c = new SKCanvas(b);
        c.Scale(scale);
        draw(c);
        c.Flush();
        return b;
    }
}

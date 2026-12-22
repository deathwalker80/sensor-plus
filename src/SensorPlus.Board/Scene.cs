using SkiaSharp;

namespace SensorPlus.Boards;

public enum Source
{
    Sensor,
    Ram,

    /// <summary>A sensor against another that says how much there is in all.</summary>
    Share,

    /// <summary>Free room of a drive.</summary>
    Drive,
}

public enum Tone
{
    /// <summary>As a temperature, from the lowest to the highest value of the scale.</summary>
    Heat,

    /// <summary>Brighter as it grows.</summary>
    Calm,

    /// <summary>Warm when nearly full.</summary>
    Full,
}

/// <summary>
/// A value that moves something in a piece. Its name gives the variables: {f1T} text, {f1C} colour, {f1N} lighter colour, and the
/// part of the scale (0 to 1) that masks use.
/// </summary>
public sealed record Feed(string Name, Source Source, string? Id, double Min, double Max, Tone Tone, int Decimals, string Unit, string? Total = null);

public enum Side
{
    Left,
    Center,
    Right,
}

public abstract record Element(string Name);

/// <summary>What shows a picture only in part.</summary>
public abstract record Mask(string Feed);

/// <summary>From Start, for a part of Sweep (degrees, clockwise when positive).</summary>
public sealed record Wedge(string Feed, float X, float Y, float Inner, float Outer, float Start, float Sweep) : Mask(Feed);

/// <summary>From the left, for a part of Width; Room is the glow around the bar.</summary>
public sealed record Slide(string Feed, float X, float Y, float Width, float Height, float Room) : Mask(Feed);

/// <summary>Tint: name of a colour variable, for pictures drawn in white.</summary>
public sealed record Picture(string Name, SKRect Place, Action<SKCanvas> Draw, string? Tint = null, Mask? Mask = null, bool Pulse = false) : Element(Name);

/// <summary>After: begins where the label before ends.</summary>
public sealed record Label(string Name, string Text, float X, float Base, int Weight, float Size, SKColor Color, Side Side = Side.Left,
    float Spacing = 0, string? Tint = null, string? Glow = null, bool After = false) : Element(Name);

/// <summary>The last minutes of a sensor; or of the network, "in" and "out", each with a scale of its own.</summary>
public sealed record Graph(string Name, SKRect Place, string Feed, Action<SKCanvas> Fill, SKColor? Line, bool Down = false) : Element(Name);

public sealed record Rotor(string Name, float X, float Y, float Size, string Feed, int Blades, Action<SKCanvas> Draw) : Element(Name);

public sealed record Spectrum(string Name, SKRect Place, SKColor From, SKColor To) : Element(Name)
{
    public const int Bars = 44;
}

public sealed record VolumeBar(string Name, SKRect Place, string Muted) : Element(Name);

/// <summary>
/// A piece as a list of things to draw: the preview paints it, and the skin of Rainmeter is written from it, so that the two look the same.
/// Sizes are the ones at 100%.
/// </summary>
public sealed class Scene
{
    public float Width { get; init; }
    public float Height { get; init; }
    public float Scale { get; init; } = 1;
    public required Palette Palette { get; init; }
    public List<Feed> Feeds { get; } = [];
    public List<Element> Elements { get; } = [];

    /// <summary>Sensors whose alarm takes the title of the piece: {title}, {hot}, {rim}.</summary>
    public List<(string Id, string Label)> Watch { get; } = [];

    /// <summary>The planet: its glow follows the hottest of these feeds, each with something added.</summary>
    public List<(string Feed, double Plus)> Hottest { get; } = [];
    public required string Closed { get; init; }
    public required string Free { get; init; }
    public required string Alarm { get; init; }
    public required string[] Days { get; init; }
    public required string[] Months { get; init; }
    public bool Clock { get; set; }

    public int PixelWidth => (int)Math.Ceiling(Width * Scale);
    public int PixelHeight => (int)Math.Ceiling(Height * Scale);

    public bool Has<T>() where T : Element => Elements.OfType<T>().Any();
}

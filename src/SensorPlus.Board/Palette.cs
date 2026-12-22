using SkiaSharp;

namespace SensorPlus.Boards;

/// <summary>Colours of a theme: calm, bright, warm, hot. Everything else is made from these four.</summary>
public sealed record Palette(SKColor Main, SKColor Pale, SKColor Warm, SKColor Hot)
{
    public static readonly string[] Names = ["ice", "neon", "amber", "green", "red", "mono", "own"];

    public static readonly SKColor White = SKColors.White;
    public static readonly SKColor Text = SKColors.White;

    /// <summary>Second line of texts.</summary>
    public SKColor Grey => Mix(Pale, new SKColor(215, 220, 228), .75f).WithAlpha(217);

    /// <summary>Titles.</summary>
    public SKColor Title => Pale.WithAlpha(230);

    /// <summary>What is switched off: empty bars, empty rings.</summary>
    public SKColor Off => Mix(Mix(Main, Pale, .5f), new SKColor(200, 210, 220), .35f);

    public SKColor Dark => Mix(new SKColor(3, 7, 14), Main, .02f);

    public static Palette For(string name, double hue) => name switch
    {
        "neon" => new(C(176, 64, 255), C(96, 232, 255), C(255, 96, 190), C(255, 48, 84)),
        "amber" => new(C(240, 130, 28), C(255, 216, 146), C(255, 98, 40), C(255, 44, 52)),
        "green" => new(C(24, 184, 112), C(172, 246, 196), C(255, 184, 60), C(255, 70, 60)),
        "red" => new(C(214, 38, 54), C(255, 170, 156), C(255, 146, 40), C(255, 226, 90)),
        "mono" => new(C(128, 146, 170), C(236, 241, 248), C(255, 184, 92), C(255, 78, 66)),
        "own" => new(SKColor.FromHsl((float)hue, 88, 54), SKColor.FromHsl((float)hue, 100, 80), C(255, 170, 60), C(255, 70, 60)),
        _ => new(C(33, 150, 243), C(150, 225, 255), C(255, 170, 60), C(255, 70, 60)),
    };

    private static SKColor C(byte r, byte g, byte b) => new(r, g, b);

    public static SKColor Mix(SKColor a, SKColor b, double t)
    {
        byte M(byte x, byte y) => (byte)Math.Clamp(Math.Round(x + (y - x) * t), 0, 255);
        return new SKColor(M(a.Red, b.Red), M(a.Green, b.Green), M(a.Blue, b.Blue));
    }

    /// <summary>Colour of a temperature. The same rule is in piece.lua.</summary>
    public SKColor Heat(double t) => t < 60 ? Mix(Main, Pale, Math.Max(0, t - 30) / 60) : t < 78 ? Mix(Pale, Warm, (t - 60) / 18) : Mix(Warm, Hot, Math.Min(1, (t - 78) / 14));
}

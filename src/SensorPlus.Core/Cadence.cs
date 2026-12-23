namespace SensorPlus.Core;

/// <summary>How long a part takes to answer (ms), and every how many seconds it is asked.</summary>
public sealed record PartCost(string Name, double Milliseconds, double Every);

/// <param name="Pause">Seconds between two readings: slow parts are read less often than this.</param>
/// <param name="Fans">The program drives the fans: the temperatures they follow are read every time.</param>
/// <param name="Playing">A game runs: only what matters is read, and the rest nearly never.</param>
public readonly record struct Pace(double Pause, bool Fans = false, bool Playing = false);

/// <summary>Every how many seconds each part of the PC is read.</summary>
public static class Cadence
{
    /// <summary>The state of a disk changes slowly, and asking it often can keep it awake.</summary>
    public const double Disks = 20;

    /// <summary>RAM modules are asked over a slow bus, and their temperature moves slowly.</summary>
    public const double Modules = 10;

    /// <summary>The same two while a game runs: they share the buses the game loads its files from.</summary>
    public const double DisksPlaying = 300;
    public const double ModulesPlaying = 120;

    /// <summary>A part may take this share of the time of one core: one that is slow to answer is asked less often.</summary>
    public const double Share = .02;

    /// <summary>With the fans in the hands of the program, the temperatures they follow never wait longer than this.</summary>
    public const double Fans = 2;

    /// <param name="milliseconds">Time the part takes to answer.</param>
    public static double Pause(HardwareClass c, bool module, double milliseconds, Pace pace)
    {
        double pause = pace.Pause;
        double worth = milliseconds / 1000 / Share;
        return c switch
        {
            // a longer pause for the others is a longer one for these too
            HardwareClass.Storage => Math.Max(pace.Playing ? DisksPlaying : Disks, pause * 4),
            _ when module => Math.Max(pace.Playing ? ModulesPlaying : Modules, Math.Max(pause * 2, Math.Min(worth, 30))),
            HardwareClass.Cpu or HardwareClass.Gpu or HardwareClass.Motherboard when pace.Fans => pause,
            _ => Math.Max(pause, Math.Min(worth, 3)),
        };
    }

    /// <summary>Seconds between two readings: the usual ones, or the ones chosen for when a game runs.</summary>
    public static double Between(int usual, bool playing, int game, bool fans) =>
        !playing ? usual : Math.Max(usual, fans ? Math.Min(game, Fans) : game);
}

namespace SensorPlus.Core;

/// <summary>How long a part takes to answer (ms), and every how many seconds it is asked.</summary>
public sealed record PartCost(string Name, double Milliseconds, double Every);

/// <summary>Every how many seconds each part of the PC is read.</summary>
public static class Cadence
{
    /// <summary>The state of a disk changes slowly, and asking it often can keep it awake.</summary>
    public const double Disks = 20;

    /// <summary>RAM modules are asked over a slow bus, and their temperature moves slowly.</summary>
    public const double Modules = 10;

    /// <summary>A part may take this share of the time of one core: one that is slow to answer is asked less often.</summary>
    public const double Share = .02;

    /// <summary>With the fans in the hands of the program, the temperatures they follow never wait longer than this.</summary>
    public const double Fans = 2;

    /// <param name="milliseconds">Time the part takes to answer.</param>
    /// <param name="pause">Seconds between two readings.</param>
    /// <param name="fans">The program drives the fans: what they follow is read every time.</param>
    public static double Pause(HardwareClass c, bool module, double milliseconds, double pause, bool fans)
    {
        double worth = milliseconds / 1000 / Share;
        return c switch
        {
            // a longer pause for the others is a longer one for these too
            HardwareClass.Storage => Math.Max(Disks, pause * 4),
            _ when module => Math.Max(Modules, Math.Max(pause * 2, Math.Min(worth, 30))),
            HardwareClass.Cpu or HardwareClass.Gpu or HardwareClass.Motherboard when fans => pause,
            _ => Math.Max(pause, Math.Min(worth, 3)),
        };
    }

    /// <summary>Seconds between two readings: the usual ones, or the ones chosen for when a game runs.</summary>
    public static double Between(int usual, bool playing, int game, bool fans) =>
        !playing ? usual : Math.Max(usual, fans ? Math.Min(game, Fans) : game);
}

using SensorPlus.Boards;
using SensorPlus.Core;

namespace SensorPlus;

/// <summary>The pieces that Rainmeter shows are files: those written by an earlier version are written again, once, as this one makes them.</summary>
internal static class Pieces
{
    public static void Renew(Engine engine, IReadOnlyList<SensorState> all)
    {
        (Board? board, string? of) = engine.Ask(s => (s.Panel ? null : s.Board?.Copy(), s.PiecesOf));
        if (board == null || of == AppInfo.Version || !OperatingSystem.IsWindows())
        {
            return;
        }
        Task.Run(() =>
        {
            try
            {
                string folder = Path.Combine(WindowsTools.SkinsFolder(), "SensorPlus");
                if (WindowsTools.RainmeterFound() && Directory.Exists(Path.Combine(folder, "Pieces")))
                {
                    Dictionary<string, byte[]> files = Skin.Files(board, all, L.English);
                    if (Core.Dashboard.Write(folder, files) > 0)
                    {
                        foreach (Piece p in board.Pieces)
                        {
                            RainmeterLink.Send($"!Refresh \"{Core.Dashboard.Config(p.Slot)}\"");
                        }
                    }
                }
                engine.Change(s => s.PiecesOf = AppInfo.Version);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // tried again at the next start
            }
        });
    }
}

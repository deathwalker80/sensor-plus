using System.Text.Json;
using SensorPlus.Core;

namespace SensorPlus.Boards;

/// <summary>Scenes of a board. One is made again only when what it shows changes, not when it moves.</summary>
public sealed class Scenery
{
    private readonly Dictionary<int, (string Signature, Scene Scene)> _scenes = [];

    public Scene this[int slot] => _scenes[slot].Scene;

    public void Make(Board board, IReadOnlyList<SensorState> all, bool english, Painter painter)
    {
        var maker = new Lazy<Maker>(() => new Maker(board, all, english));
        string common = board.Theme + board.Hue + english + string.Join(',', all.Select(s => s.Raw.Id + s.Name));
        foreach (Piece p in board.Pieces)
        {
            Piece still = p.Copy();
            (still.X, still.Y) = (0, 0);
            string signature = JsonSerializer.Serialize(still) + common.GetHashCode()
                + (p.Kind == PieceKind.Planet ? string.Join(',', board.Pieces.Select(o => o.Sensor + o.Label + o.Drive)) : "");
            if (!_scenes.TryGetValue(p.Slot, out (string Signature, Scene Scene) old) || old.Signature != signature)
            {
                _scenes[p.Slot] = (signature, maker.Value.Make(p));
            }
        }
        foreach (int gone in _scenes.Keys.Where(k => board.Pieces.All(p => p.Slot != k)).ToList())
        {
            _scenes.Remove(gone);
        }
        painter.Keep(_scenes.Values.Select(s => s.Scene).ToHashSet());
    }
}

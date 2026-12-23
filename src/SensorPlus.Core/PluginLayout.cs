using System.Buffers.Binary;
using System.Text;

namespace SensorPlus.Core;

/// <summary>
/// Layout read by the Rainmeter plugin (src/plugin/SensorPlus.c: keep the two in step). Header of 32 bytes: magic "SPLS",
/// version, sequence (odd while it is being written), number of entries, entry size, 4 unused bytes, Unix time in ms.
/// Entry: id[128], name[64], hardware[64], unit[16] (UTF-16, zero-terminated), value, min, max (double), kind, flags (uint).
/// </summary>
public static class PluginLayout
{
    public const string MapName = "SensorPlus_Data_v1";
    public const uint Magic = 0x534C5053;
    public const int Capacity = 1024;
    public const int HeaderSize = 32;
    public const int IdChars = 128;
    public const int NameChars = 64;
    public const int UnitChars = 16;
    public const int EntrySize = (IdChars + NameChars * 2 + UnitChars) * 2 + 3 * 8 + 8;
    public const int Size = HeaderSize + Capacity * EntrySize;
    public const int SequenceAt = 8;

    public const uint FlagValid = 1;
    public const uint FlagAlarm = 2;

    /// <summary>Everything but the sequence, which belongs to who writes the block.</summary>
    public static byte[] Build(IReadOnlyList<SensorState> sensors, long unixMs)
    {
        var w = new Writer();
        return w.Build(sensors, unixMs)[..w.Length];
    }

    /// <summary>Keeps its bytes from one reading to the next: names and units are written only when they change.</summary>
    public sealed class Writer
    {
        private readonly List<(string Id, string Name, string Hardware, string Unit)> _texts = [];
        private byte[] _bytes = new byte[HeaderSize];

        /// <summary>How many bytes of the block are in use.</summary>
        public int Length { get; private set; }

        public byte[] Build(IReadOnlyList<SensorState> sensors, long unixMs)
        {
            int n = Math.Min(sensors.Count, Capacity);
            Length = HeaderSize + n * EntrySize;
            if (_bytes.Length < Length)
            {
                _bytes = new byte[Length];
                _texts.Clear();
            }
            Span<byte> b = _bytes;
            BinaryPrimitives.WriteUInt32LittleEndian(b, Magic);
            BinaryPrimitives.WriteUInt32LittleEndian(b[4..], 1);
            BinaryPrimitives.WriteUInt32LittleEndian(b[12..], (uint)n);
            BinaryPrimitives.WriteUInt32LittleEndian(b[16..], EntrySize);
            BinaryPrimitives.WriteInt64LittleEndian(b[24..], unixMs);
            for (int i = 0; i < n; i++)
            {
                SensorState s = sensors[i];
                int at = HeaderSize + i * EntrySize;
                (string, string, string, string) texts = (s.Raw.Id, s.Name, s.Raw.Hardware, s.Raw.Unit);
                if (i >= _texts.Count || _texts[i] != texts)
                {
                    b.Slice(at, EntrySize).Clear();
                    int text = Text(_bytes, at, s.Raw.Id, IdChars);
                    text = Text(_bytes, text, s.Name, NameChars);
                    text = Text(_bytes, text, s.Raw.Hardware, NameChars);
                    Text(_bytes, text, s.Raw.Unit, UnitChars);
                    if (i < _texts.Count)
                    {
                        _texts[i] = texts;
                    }
                    else
                    {
                        _texts.Add(texts);
                    }
                }
                at += (IdChars + NameChars * 2 + UnitChars) * 2;
                BinaryPrimitives.WriteDoubleLittleEndian(b[at..], s.Value ?? 0);
                BinaryPrimitives.WriteDoubleLittleEndian(b[(at + 8)..], s.Min ?? 0);
                BinaryPrimitives.WriteDoubleLittleEndian(b[(at + 16)..], s.Max ?? 0);
                BinaryPrimitives.WriteUInt32LittleEndian(b[(at + 24)..], (uint)s.Raw.Kind);
                BinaryPrimitives.WriteUInt32LittleEndian(b[(at + 28)..], (s.Value.HasValue ? FlagValid : 0) | (s.Alarm == AlarmState.Alarm ? FlagAlarm : 0));
            }
            return _bytes;
        }
    }

    private static int Text(byte[] b, int at, string s, int chars)
    {
        int n = Math.Min(s.Length, chars - 1);
        if (n > 0 && char.IsHighSurrogate(s[n - 1]))
        {
            n--;
        }
        Encoding.Unicode.GetBytes(s, 0, n, b, at);
        return at + chars * 2;
    }
}

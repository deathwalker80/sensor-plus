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
        int n = Math.Min(sensors.Count, Capacity);
        byte[] b = new byte[HeaderSize + n * EntrySize];
        BinaryPrimitives.WriteUInt32LittleEndian(b, Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(12), (uint)n);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(16), EntrySize);
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(24), unixMs);
        for (int i = 0; i < n; i++)
        {
            SensorState s = sensors[i];
            int at = HeaderSize + i * EntrySize;
            at = Text(b, at, s.Raw.Id, IdChars);
            at = Text(b, at, s.Name, NameChars);
            at = Text(b, at, s.Raw.Hardware, NameChars);
            at = Text(b, at, s.Raw.Unit, UnitChars);
            foreach (double? v in new[] { s.Value, s.Min, s.Max })
            {
                BinaryPrimitives.WriteDoubleLittleEndian(b.AsSpan(at), v ?? 0);
                at += 8;
            }
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at), (uint)s.Raw.Kind);
            uint flags = (s.Value.HasValue ? FlagValid : 0) | (s.Alarm == AlarmState.Alarm ? FlagAlarm : 0);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at + 4), flags);
        }
        return b;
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

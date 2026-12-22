using System.Buffers.Binary;

namespace SensorPlus.Core;

/// <summary>
/// Shared memory layout that programs written for SpeedFan read (publicly documented, e.g. in Rainmeter's
/// MeasureSpeedFan.cpp and GKrellM): packed, version 1, 32 places per kind, temperatures and voltages x 100.
/// </summary>
public static class SpeedFanLayout
{
    public const string MapName = "SFSharedMemory_ALM";
    public const int Slots = 32;
    public const int Size = 2 + 2 + 4 + 4 + 2 + 2 + 2 + 3 * Slots * 4;

    private const int CountsAt = 12;
    private const int TempsAt = 18;
    private const int FansAt = TempsAt + Slots * 4;
    private const int VoltsAt = FansAt + Slots * 4;

    public static bool HasSlots(SensorKind kind) =>
        kind is SensorKind.Temperature or SensorKind.Fan or SensorKind.Voltage;

    public static byte[] Build(IEnumerable<SensorState> sensors)
    {
        byte[] b = new byte[Size];
        BinaryPrimitives.WriteUInt16LittleEndian(b, 1);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), Size);
        int temps = 0;
        int fans = 0;
        int volts = 0;
        foreach (SensorState s in sensors)
        {
            if (s.Config.Slot is not { } slot || slot < 0 || slot >= Slots || !HasSlots(s.Raw.Kind))
            {
                continue;
            }
            double v = s.Value ?? 0;
            switch (s.Raw.Kind)
            {
                case SensorKind.Temperature:
                    Put(b, TempsAt + slot * 4, v * 100);
                    temps = Math.Max(temps, slot + 1);
                    break;
                case SensorKind.Fan:
                    Put(b, FansAt + slot * 4, v);
                    fans = Math.Max(fans, slot + 1);
                    break;
                case SensorKind.Voltage:
                    Put(b, VoltsAt + slot * 4, v * 100);
                    volts = Math.Max(volts, slot + 1);
                    break;
            }
        }
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(CountsAt), (ushort)temps);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(CountsAt + 2), (ushort)fans);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(CountsAt + 4), (ushort)volts);
        return b;
    }

    private static void Put(byte[] b, int at, double v)
    {
        int i = double.IsFinite(v) ? (int)Math.Clamp(Math.Round(v), int.MinValue, int.MaxValue) : 0;
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(at), i);
    }
}

using System.Globalization;
using System.Text;

namespace SensorPlus.Core;

/// <summary>Ready-made pieces for Rainmeter skins.</summary>
public static class RainmeterText
{
    public static string PluginMeasure(SensorState s) =>
        $"[{Section(s)}]\r\nMeasure=Plugin\r\nPlugin=SensorPlus\r\nSensor={s.Raw.Id}\r\nValue=Current\r\n";

    /// <summary>Null when the sensor has no number in the SpeedFan-compatible block.</summary>
    public static string? SpeedFanMeasure(SensorState s)
    {
        if (s.Config.Slot is not { } slot || !SpeedFanLayout.HasSlots(s.Raw.Kind))
        {
            return null;
        }
        string scale = s.Raw.Kind == SensorKind.Temperature ? "SpeedFanScale=C\r\n" : "";
        return $"[{Section(s)}]\r\nMeasure=Plugin\r\nPlugin=SpeedFanPlugin\r\nSpeedFanType={s.Raw.Kind}\r\n"
            + $"SpeedFanNumber={slot}\r\n{scale}";
    }

    private static string Section(SensorState s)
    {
        string name = string.Concat(s.Name.Where(char.IsAsciiLetterOrDigit));
        return "Measure" + (name.Length == 0 ? "Sensor" : name);
    }

    /// <summary>A small skin with the given sensors, in the colours of Sensor Plus.</summary>
    public static string Skin(IReadOnlyList<SensorState> sensors, string version)
    {
        const int row = 26;
        int height = 44 + sensors.Count * row + 10;
        var b = new StringBuilder();
        b.Append("[Rainmeter]\r\nUpdate=1000\r\nAccurateText=1\r\n\r\n");
        b.Append("[Metadata]\r\nName=Sensor Plus\r\nAuthor=DeathWalkeR\r\nVersion=").Append(version).Append("\r\n");
        b.Append("Information=Made by Sensor Plus with the pinned sensors.\r\n\r\n");
        b.Append("[Text]\r\nFontFace=Segoe UI\r\nFontSize=10\r\nFontColor=230,232,235\r\nAntiAlias=1\r\n\r\n");
        for (int i = 0; i < sensors.Count; i++)
        {
            b.Append(CultureInfo.InvariantCulture,
                $"[MeasureName{i + 1}]\r\nMeasure=Plugin\r\nPlugin=SensorPlus\r\nSensor={sensors[i].Raw.Id}\r\nValue=Name\r\n\r\n");
            b.Append(CultureInfo.InvariantCulture,
                $"[MeasureValue{i + 1}]\r\nMeasure=Plugin\r\nPlugin=SensorPlus\r\nSensor={sensors[i].Raw.Id}\r\nValue=Current\r\n\r\n");
        }
        b.Append(CultureInfo.InvariantCulture,
            $"[MeterBack]\r\nMeter=Shape\r\nShape=Rectangle 0.5,0.5,259,{height - 1},8 | Fill Color 20,23,28,235 | StrokeWidth 1 | Stroke Color 55,63,75\r\n\r\n");
        b.Append("[MeterTitle]\r\nMeter=String\r\nMeterStyle=Text\r\nX=14\r\nY=10\r\nFontWeight=600\r\nFontColor=45,127,249\r\nText=Sensor Plus\r\n\r\n");
        for (int i = 0; i < sensors.Count; i++)
        {
            int y = 40 + i * row;
            int decimals = Decimals(sensors[i].Raw.Kind);
            string unit = sensors[i].Raw.Unit;
            b.Append(CultureInfo.InvariantCulture,
                $"[MeterName{i + 1}]\r\nMeter=String\r\nMeterStyle=Text\r\nMeasureName=MeasureName{i + 1}\r\nX=14\r\nY={y}\r\nW=150\r\nH=20\r\nClipString=1\r\nFontColor=154,164,178\r\n\r\n");
            b.Append(CultureInfo.InvariantCulture,
                $"[MeterValue{i + 1}]\r\nMeter=String\r\nMeterStyle=Text\r\nMeasureName=MeasureValue{i + 1}\r\nX=246\r\nY={y}\r\nStringAlign=Right\r\nNumOfDecimals={decimals}\r\nText=%1 {unit}\r\n\r\n");
        }
        return b.ToString();
    }

    public static int Decimals(SensorKind kind) => kind switch
    {
        SensorKind.Voltage => 3,
        SensorKind.Fan or SensorKind.Clock => 0,
        _ => 1,
    };
}

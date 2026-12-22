using SensorPlus.Core;

namespace SensorPlus.Demo;

/// <summary>
/// Invented values for previews and tests, with the names LibreHardwareMonitor gives on a ROG Crosshair X870E Hero.
/// </summary>
public sealed class DemoSource : ISensorSource
{
    /// <summary>To false: as on a PC without PawnIO.</summary>
    public bool DriverReady { get; set; } = true;

    private int _turn;

    public void Open()
    {
    }

    public IReadOnlyList<Reading> Read()
    {
        _turn++;
        var l = new List<Reading>();
        void Add(string id, string hardware, HardwareClass c, string name, SensorKind kind, string unit, double? value, double swing)
        {
            double wave = Math.Sin((_turn + l.Count * 7) / 9.0) * 0.6 + Math.Sin((_turn + l.Count * 3) / 2.7) * 0.4;
            if (!DriverReady && (c == HardwareClass.Motherboard || (c == HardwareClass.Cpu && kind != SensorKind.Load)))
            {
                value = null;
            }
            l.Add(new Reading(id, hardware, c, name, kind, unit, value is { } v ? v + wave * swing : null));
        }

        const string cpu = "AMD Ryzen 9 9900X";
        Add("/amdcpu/0/voltage/2", cpu, HardwareClass.Cpu, "Core (SVI2 TFN)", SensorKind.Voltage, "V", 1.21, 0.04);
        Add("/amdcpu/0/power/0", cpu, HardwareClass.Cpu, "Package", SensorKind.Power, "W", 58, 14);
        Add("/amdcpu/0/clock/1", cpu, HardwareClass.Cpu, "Cores (Average)", SensorKind.Clock, "MHz", 4900, 400);
        Add("/amdcpu/0/temperature/2", cpu, HardwareClass.Cpu, "Core (Tctl/Tdie)", SensorKind.Temperature, "°C", 52, 6);
        Add("/amdcpu/0/temperature/3", cpu, HardwareClass.Cpu, "CCD1 (Tdie)", SensorKind.Temperature, "°C", 46, 5);
        Add("/amdcpu/0/temperature/4", cpu, HardwareClass.Cpu, "CCD2 (Tdie)", SensorKind.Temperature, "°C", 43, 4);
        Add("/amdcpu/0/load/0", cpu, HardwareClass.Cpu, "CPU Total", SensorKind.Load, "%", 14, 10);

        const string board = "ASUS ROG CROSSHAIR X870E HERO";
        string[] volts = ["Vcore", "+5V", "AVSB", "+3.3V", "+12V", "+3V Standby", "CMOS Battery"];
        double[] v0 = [1.2, 5.04, 3.36, 3.34, 12.1, 3.36, 3.1];
        for (int i = 0; i < volts.Length; i++)
        {
            Add("/lpc/nct6701d/0/voltage/" + i, board, HardwareClass.Motherboard, volts[i], SensorKind.Voltage, "V", v0[i], 0.01);
        }
        Add("/lpc/nct6701d/0/temperature/0", board, HardwareClass.Motherboard, "CPU Package", SensorKind.Temperature, "°C", 52, 5);
        Add("/lpc/nct6701d/0/temperature/2", board, HardwareClass.Motherboard, "Motherboard", SensorKind.Temperature, "°C", 36, 0.6);
        Add("/lpc/ec/temperature/3", board, HardwareClass.Motherboard, "VRM", SensorKind.Temperature, "°C", 44, 1);
        Add("/lpc/ec/temperature/2", board, HardwareClass.Motherboard, "Motherboard", SensorKind.Temperature, "°C", 36, 0.6);
        Add("/lpc/ec/temperature/4", board, HardwareClass.Motherboard, "T Sensor", SensorKind.Temperature, "°C", null, 0);
        string[] fans = ["Chassis Fan #1", "CPU Fan", "Chassis Fan #2", "Chassis Fan #3", "Chassis Fan #4", "Water Pump", "AIO Pump"];
        double[] rpm = [812, 1105, 798, 0, 0, 0, 2710];
        for (int i = 0; i < fans.Length; i++)
        {
            Add("/lpc/nct6701d/0/fan/" + i, board, HardwareClass.Motherboard, fans[i], SensorKind.Fan, "RPM", rpm[i], rpm[i] * 0.03);
        }

        const string inside = "AMD Radeon(TM) Graphics";
        Add("/gpu-amd/0/temperature/0", inside, HardwareClass.Gpu, "GPU Core", SensorKind.Temperature, "°C", 47, 1);
        Add("/gpu-amd/0/temperature/4", inside, HardwareClass.Gpu, "GPU VR SoC", SensorKind.Temperature, "°C", 55, 0.5);

        const string gpu = "NVIDIA GeForce RTX 4090";
        Add("/gpu-nvidia/0/temperature/0", gpu, HardwareClass.Gpu, "GPU Core", SensorKind.Temperature, "°C", 33, 1.5);
        Add("/gpu-nvidia/0/temperature/2", gpu, HardwareClass.Gpu, "GPU Hot Spot", SensorKind.Temperature, "°C", 42, 2);
        Add("/gpu-nvidia/0/temperature/3", gpu, HardwareClass.Gpu, "GPU Memory Junction", SensorKind.Temperature, "°C", 46, 1);
        Add("/gpu-nvidia/0/fan/1", gpu, HardwareClass.Gpu, "GPU Fan 1", SensorKind.Fan, "RPM", 0, 0);
        Add("/gpu-nvidia/0/power/0", gpu, HardwareClass.Gpu, "GPU Package", SensorKind.Power, "W", 29, 5);

        Disk("ata", "wd-blue-sa510-2.5-4tb", "WD Blue SA510 2.5 4TB", 34);
        Disk("ata", "samsung-ssd-870-qvo-8tb", "Samsung SSD 870 QVO 8TB", 33);
        Disk("ata", "ct2000bx500ssd1", "CT2000BX500SSD1", 35);
        Disk("nvme", "sabrent-rocket-4.0-1tb", "Sabrent Rocket 4.0 1TB", 56);
        Disk("nvme", "lexar-ssd-nm790-2tb", "Lexar SSD NM790 2TB", 60);
        Disk("nvme", "kingston-snv2s2000g", "KINGSTON SNV2S2000G", 51);
        return l;

        void Disk(string family, string slug, string name, double t)
        {
            string id = "/" + family + "/" + slug;
            Add(id + "/temperature/0", name, HardwareClass.Storage, "Temperature", SensorKind.Temperature, "°C", t, 0.7);
            if (family == "nvme")
            {
                Add(id + "/temperature/1", name, HardwareClass.Storage, "Temperature #1", SensorKind.Temperature, "°C", t + 8, 0.7);
                Add(id + "/temperature/10", name, HardwareClass.Storage, "Warning Temperature", SensorKind.Temperature, "°C", 83, 0);
            }
            Add(id + "/level/20", name, HardwareClass.Storage, "Life", SensorKind.Other, "%", 98, 0);
            Add(id + "/throughput/54", name, HardwareClass.Storage, "Read Rate", SensorKind.Other, "B/s", 2.4e6, 1e6);
        }
    }

    public string Report() => "demo";

    public void Dispose()
    {
    }
}

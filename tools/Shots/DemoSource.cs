using SensorPlus.Core;

namespace SensorPlus.Demo;

/// <summary>
/// Invented values for previews and tests, with the names LibreHardwareMonitor gives on a ROG Crosshair X870E Hero.
/// </summary>
public sealed class DemoSource : ISensorSource
{
    /// <summary>To false: as on a PC without PawnIO.</summary>
    public bool DriverReady { get; set; } = true;

    public bool PumpStopped { get; set; }

    /// <summary>Without the disk that shows its age.</summary>
    public bool Healthy { get; set; }

    /// <summary>One more disk, behind an adapter that tells nothing of its state.</summary>
    public bool UsbDisk { get; set; }

    private int _turn;

    public IReadOnlyList<DiskState> Disks { get; private set; } = [];

    public void Open()
    {
    }

    public IReadOnlyList<Reading> Read(Pace pace)
    {
        _turn++;
        var l = new List<Reading>();
        var disks = new List<DiskState>();
        void Sensor(string id, string hardware, HardwareClass c, string name, SensorKind kind, string unit, double? value, double swing, string? drive)
        {
            double wave = Math.Sin((_turn + l.Count * 7) / 9.0) * 0.6 + Math.Sin((_turn + l.Count * 3) / 2.7) * 0.4;
            if (!DriverReady && (c == HardwareClass.Motherboard || (c == HardwareClass.Cpu && kind != SensorKind.Load)))
            {
                value = null;
            }
            l.Add(new Reading(id, hardware, c, name, kind, unit, value is { } v ? v + wave * swing : null, drive));
        }

        void Add(string id, string hardware, HardwareClass c, string name, SensorKind kind, string unit, double? value, double swing) =>
            Sensor(id, hardware, c, name, kind, unit, value, swing, null);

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
            Add("/lpc/nct6701d/0/fan/" + i, board, HardwareClass.Motherboard, fans[i], SensorKind.Fan, "RPM", fans[i] == "AIO Pump" && PumpStopped ? 0 : rpm[i], fans[i] == "AIO Pump" && PumpStopped ? 0 : rpm[i] * 0.03);
            Add("/lpc/nct6701d/0/control/" + i, board, HardwareClass.Motherboard, fans[i], SensorKind.Control, "%", rpm[i] > 0 ? 48 : 60, 2);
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
        Add("/gpu-nvidia/0/load/0", gpu, HardwareClass.Gpu, "GPU Core", SensorKind.Load, "%", 6, 4);
        Add("/gpu-nvidia/0/data/1", gpu, HardwareClass.Gpu, "GPU Memory Used", SensorKind.Other, "B", 3.8e9, 1e8);
        Add("/gpu-nvidia/0/data/2", gpu, HardwareClass.Gpu, "GPU Memory Total", SensorKind.Other, "B", 25.7e9, 0);

        Disk("ata", "wd-blue-sa510-2.5-4tb", "WD Blue SA510 2.5 4TB", 34, "D:", 55, 97, 41e12, 9800);
        Disk("ata", "samsung-ssd-870-qvo-8tb", "Samsung SSD 870 QVO 8TB", 33, "F:", 93, 88, 160e12, 21400);
        Disk("ata", "ct2000bx500ssd1", "CT2000BX500SSD1", 35, "H:", 90, 61, 212e12, 26100, Healthy ? DiskHealth.Good : DiskHealth.Caution, Healthy ? null : "Reallocated sectors: 12");
        Disk("nvme", "sabrent-rocket-4.0-1tb", "Sabrent Rocket 4.0 1TB", 56, "C:", 46, 79, 118e12, 17300);
        Disk("nvme", "lexar-ssd-nm790-2tb", "Lexar SSD NM790 2TB", 60, "G:", 48, 99, 12e12, 3100);
        Disk("nvme", "kingston-snv2s2000g", "KINGSTON SNV2S2000G", 51, "E:", 81, 93, 54e12, 8700);
        if (UsbDisk)
        {
            const string usb = "KINGSTON OM3PDP3512B-A01";
            disks.Add(new DiskState("/usb/kingston-om3pdp3512b-a01", usb, "J:", DiskHealth.Unknown, null, true));
            Sensor("/usb/kingston-om3pdp3512b-a01/load/30", usb, HardwareClass.Storage, "Used Space", SensorKind.Load, "%", 0.02, 0, "J:");
            Sensor("/usb/kingston-om3pdp3512b-a01/data/32", usb, HardwareClass.Storage, "Total Space", SensorKind.Other, "B", 5.12e11, 0, "J:");
        }
        Disks = disks;
        return l;

        void Disk(string family, string slug, string name, double t, string? drive, double used, double life, double written, double hours,
            DiskHealth health = DiskHealth.Good, string? reason = null)
        {
            string id = "/" + family + "/" + slug;
            disks.Add(new DiskState(id, name, drive, health, reason));
            void Add(string id, string hardware, HardwareClass c, string sensor, SensorKind kind, string unit, double? value, double swing) =>
                Sensor(id, hardware, c, sensor, kind, unit, value, swing, drive);
            Add(id + "/temperature/0", name, HardwareClass.Storage, "Temperature", SensorKind.Temperature, "°C", t, 0.7);
            if (family == "nvme")
            {
                Add(id + "/temperature/1", name, HardwareClass.Storage, "Temperature #1", SensorKind.Temperature, "°C", t + 8, 0.7);
                Add(id + "/temperature/10", name, HardwareClass.Storage, "Warning Temperature", SensorKind.Temperature, "°C", 83, 0);
            }
            Add(id + "/load/30", name, HardwareClass.Storage, "Used Space", SensorKind.Load, "%", used, 0);
            Add(id + "/data/32", name, HardwareClass.Storage, "Total Space", SensorKind.Other, "B", slug switch { "wd-blue-sa510-2.5-4tb" => 4.0e12, "samsung-ssd-870-qvo-8tb" => 8.0e12, "sabrent-rocket-4.0-1tb" => 1.0e12, _ => 2.0e12 }, 0);
            Add(id + "/level/20", name, HardwareClass.Storage, "Life", SensorKind.Other, "%", life, 0);
            Add(id + "/data/22", name, HardwareClass.Storage, "Data Written", SensorKind.Other, "B", written, 0);
            Add(id + "/factor/23", name, HardwareClass.Storage, "Power On Count", SensorKind.Other, "", 1240, 0);
            Add(id + "/factor/24", name, HardwareClass.Storage, "Power On Hours", SensorKind.Other, "", hours, 0);
            Add(id + "/throughput/54", name, HardwareClass.Storage, "Read Rate", SensorKind.Other, "B/s", 2.4e6, 1e6);
        }
    }

    public string Report() => "demo";

    public void Dispose()
    {
    }
}

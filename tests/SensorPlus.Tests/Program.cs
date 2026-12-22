using System.Buffers.Binary;
using System.Text;
using SensorPlus.Core;
using SensorPlus.Demo;

// Tests [speedfansens.cfg] [folder for the plugin test]
int failed = 0;
void Check(string what, bool ok)
{
    Console.WriteLine((ok ? "ok    " : "FAIL  ") + what);
    failed += ok ? 0 : 1;
}

string folder = Path.Combine(Path.GetTempPath(), "sp-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(folder);
string file = Path.Combine(folder, "settings.json");

string[] cfg =
[
    "xxx version 2.03", "xxx Sensor UniqueID=GeForce268410DE010000", "Name=GeForce Video Card", "xxx end",
    "xxx Temp 1 from GeForce268410DE010000", "name=GPU", "active=true", "wanted=40", "warning=50", "offset=0", "xxx end",
    "xxx Temp 1 from CT2000BX500SSD10000AAAA0000", "name=HD2", "active=false", "wanted=40", "warning=50", "offset=-2", "xxx end",
    "xxx Temp 1 from Samsung SSD 870 QVO 8TB0000BBBB", "name=HD1", "active=true", "wanted=45", "warning=55", "offset=0", "xxx end",
    "xxx Temp 1 from NVMe Sabrent Rocket 4", "name=HD3", "active=true", "wanted=40", "warning=50", "offset=0", "xxx end",
    "xxx Temp 1 from W83782D@$290", "name=CPU", "active=true", "wanted=40", "warning=50", "offset=0", "xxx end",
    "xxx Fan 1 from W83782D@$290", "name=Front", "active=true", "xxx end",
];

{
    var settings = new Settings();
    var engine = new Engine(new DemoSource(), settings, file);
    Snapshot s = engine.Tick();
    Check("every sensor has its settings", s.Sensors.All(x => settings.Sensors.ContainsKey(x.Raw.Id)));
    foreach (SensorKind k in new[] { SensorKind.Temperature, SensorKind.Fan, SensorKind.Voltage })
    {
        List<int> places = s.Sensors.Where(x => x.Raw.Kind == k && x.Config.Slot.HasValue).Select(x => x.Config.Slot!.Value).ToList();
        Check($"{k}: numbers from 0, one each", places.Order().SequenceEqual(Enumerable.Range(0, places.Count)) && places.Count > 0);
    }
    Check("factory limits: hidden and without number", s.Sensors.Where(x => x.Raw.Name == "Warning Temperature").All(x => x.Config is { Hidden: true, Slot: null }));
    Check("6 pins, CPU first", s.Sensors.Count(x => x.Config.Pinned) == 6 && settings.TraySensor == "/amdcpu/0/temperature/2");

    var before = settings.Sensors.ToDictionary(x => x.Key, x => x.Value.Slot);
    Settings again = Settings.Load(file);
    Check("settings come back equal", again.Sensors.Count == settings.Sensors.Count && again.Sensors.All(x => x.Value.Slot == before[x.Key]));
    new Engine(new DemoSource(), again, file).Tick();
    Check("numbers do not move at the next start", again.Sensors.All(x => x.Value.Slot == before[x.Key]));

    byte[] b = SpeedFanLayout.Build(s.Sensors);
    Check("SpeedFan block: 402 bytes, version 1", b.Length == 402 && b[0] == 1 && b[1] == 0 && BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(4)) == 402);
    Check("SpeedFan block: values as Rainmeter reads them", s.Sensors.Where(x => x.Config.Slot.HasValue).All(x =>
    {
        (int at, int count, double scale) = x.Raw.Kind switch
        {
            SensorKind.Temperature => (18, 12, 100.0),
            SensorKind.Fan => (18 + 128, 14, 1.0),
            _ => (18 + 256, 16, 100.0),
        };
        int slot = x.Config.Slot!.Value;
        double read = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at + slot * 4)) / scale;
        return slot < BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(count)) && Math.Abs(read - x.Value!.Value) <= 0.5 / scale + 1e-9;
    }));

    engine.Change(x => x.Sensors["/amdcpu/0/temperature/2"].Offset = 10);
    SensorState cpu = engine.Tick().Sensors.First(x => x.Raw.Id == "/amdcpu/0/temperature/2");
    Check("offset on value, min and max", Math.Abs(cpu.Value!.Value - cpu.Raw.Value!.Value - 10) < 1e-9 && cpu.Min >= 10 + 40 && cpu.Min <= cpu.Value && cpu.Value <= cpu.Max);

    engine.Change(x => (x.Sensors[cpu.Raw.Id].Wanted, x.Sensors[cpu.Raw.Id].Warning) = (20, 30));
    Check("above the alarm threshold: alarm", engine.Tick().Sensors.First(x => x.Raw.Id == cpu.Raw.Id).Alarm == AlarmState.Alarm);
}

{
    var settings = new Settings();
    var engine = new Engine(new DemoSource(), settings, file);
    engine.Tick();
    IReadOnlyList<SpeedFanImport.Entry> entries = SpeedFanImport.Parse(cfg);
    SpeedFanImport.Result r = SpeedFanImport.Match(entries, engine.LastReadings);
    Check("import: 6 entries, 4 recognised", entries.Count == 6 && r.Matched == 4);
    engine.Change(x => SpeedFanImport.Apply(r, x, engine.LastReadings));
    SensorConfig C(string id) => settings.Sensors[id];
    Check("import: numbers of SpeedFan kept", C("/gpu-nvidia/0/temperature/0").Slot == 0 && C("/ata/ct2000bx500ssd1/temperature/0").Slot == 1
        && C("/ata/samsung-ssd-870-qvo-8tb/temperature/0").Slot == 2 && C("/nvme/sabrent-rocket-4.0-1tb/temperature/0").Slot == 3);
    Check("import: names, hidden, offset", C("/ata/ct2000bx500ssd1/temperature/0") is { Alias: "HD2", Hidden: true, Offset: -2 });
    Check("import: only changed thresholds", C("/ata/samsung-ssd-870-qvo-8tb/temperature/0") is { Wanted: 45, Warning: 55 }
        && C("/nvme/sabrent-rocket-4.0-1tb/temperature/0") is { Wanted: 65, Warning: 75 });
    List<int> places = engine.LastReadings.Where(x => x.Kind == SensorKind.Temperature).Select(x => settings.Sensors[x.Id].Slot).OfType<int>().ToList();
    Check("import: no number used twice", places.Distinct().Count() == places.Count);
    if (args.Length > 0 && File.Exists(args[0]))
    {
        SpeedFanImport.Result real = SpeedFanImport.Match(SpeedFanImport.Parse(args[0]), engine.LastReadings);
        Check($"import of the real file: {real.Matched} of {real.Lines.Count}", real.Matched == real.Lines.Count && real.Lines.Count > 0);
        foreach (SpeedFanImport.Line l in real.Lines)
        {
            Console.WriteLine($"        {l.Entry.Index} {l.Entry.Name} -> {l.Match?.Hardware}");
        }
    }
}

{
    File.WriteAllText(file, "{ broken");
    Settings s = Settings.Load(file);
    Check("broken settings: copy kept, defaults used", s.LoadProblem != null && File.ReadAllText(file + ".bad") == "{ broken" && s.IntervalSeconds == 2);
}

{
    var many = new List<Reading>();
    for (int i = 0; i < 40; i++)
    {
        many.Add(new Reading("/x/temperature/" + i, "X", HardwareClass.Other, "T" + i, SensorKind.Temperature, "°C", i));
    }
    var s = new Settings();
    foreach (Reading r in many)
    {
        s.Sensors[r.Id] = Defaults.For(r, 0);
    }
    Defaults.AssignSlots(s, many);
    Check("more than 32 temperatures: the first 32 have a number", s.Sensors.Values.Count(c => c.Slot.HasValue) == 32 && s.Sensors["/x/temperature/31"].Slot == 31);
}

{
    var engine = new Engine(new DemoSource(), new Settings(), file);
    engine.Change(x => x.IntervalSeconds = 2);
    engine.Tick();
    engine.Change(x => x.Sensors["/amdcpu/0/temperature/2"].Alias = "Processore è €");
    Snapshot s = engine.Tick();
    byte[] b = PluginLayout.Build(s.Sensors, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    Check("plugin block: size", b.Length == 32 + s.Sensors.Count * 576 && PluginLayout.EntrySize == 576);
    if (args.Length > 1)
    {
        File.WriteAllBytes(Path.Combine(args[1], "block.bin"), b);
        SensorState cpu = s.Sensors.First(x => x.Raw.Id == "/amdcpu/0/temperature/2");
        File.WriteAllText(Path.Combine(args[1], "expected.txt"), cpu.Value!.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
    }
    string skin = RainmeterText.Skin(s.Sensors.Where(x => x.Config.Pinned).ToList(), "0.1.0");
    string[] sections = skin.Split("\r\n").Where(l => l.StartsWith('[')).ToArray();
    Check("skin: no section twice", sections.Distinct().Count() == sections.Length && sections.Length > 10);
    if (args.Length > 1)
    {
        File.WriteAllText(Path.Combine(args[1], "SensorPlus.ini"), skin);
    }
}

Directory.Delete(folder, true);
Console.WriteLine(failed == 0 ? "all passed" : failed + " failed");
return failed;

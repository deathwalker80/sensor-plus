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

    Check("the graphics card before the one inside the CPU, one temperature per disk", settings.Sensors["/gpu-nvidia/0/temperature/0"].Pinned
        && !settings.Sensors["/gpu-amd/0/temperature/0"].Pinned && settings.Sensors.Values.Count(c => c.Pinned && c.Id.EndsWith("/temperature/1")) == 0);
    Check("second temperature of a disk: name of the disk", s.Sensors.First(x => x.Raw.Id == "/nvme/lexar-ssd-nm790-2tb/temperature/1").Name == "Lexar SSD NM790 2TB #1");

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
    engine.Change(x => SpeedFanImport.Apply(r, x, engine.LastReadings, true));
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
    // as on the first PC: numbers given by build 2, with the secondary sensors in, and a skin that uses 1 and 8
    var settings = new Settings();
    var engine = new Engine(new DemoSource(), settings, file);
    engine.Tick();
    var before = settings.Sensors.Values.Where(c => c.Slot.HasValue).ToDictionary(c => c.Id, c => c.Slot);
    SensorConfig extra = settings.Sensors["/nvme/lexar-ssd-nm790-2tb/temperature/1"];
    (extra.Slot, extra.NoSlot, settings.SlotRules) = (31, false, 0);
    Snapshot s = engine.Tick();
    Check("new rules: secondary sensor out, every other number still", extra.Slot == null && before.All(b => settings.Sensors[b.Key].Slot == b.Value));
    string Name(string id) => s.Sensors.First(x => x.Raw.Id == id).Name;
    Check("the two graphics cards have different names", Name("/gpu-nvidia/0/temperature/0") == "RTX 4090" && Name("/gpu-amd/0/temperature/0") == "Radeon Graphics"
        && Name("/gpu-nvidia/0/temperature/2") == "RTX 4090 Hot Spot");
    Check("the two \"Motherboard\" have different names", Name("/lpc/ec/temperature/2") == "Motherboard (EC)" && Name("/lpc/nct6701d/0/temperature/2") == "Motherboard");
    SpeedFanImport.Result r = SpeedFanImport.Match(SpeedFanImport.Parse(cfg), engine.LastReadings);
    Check("import: says which numbers would move, and moves none", SpeedFanImport.Moves(r, settings, engine.LastReadings).Count > 0
        && before.All(b => settings.Sensors[b.Key].Slot == b.Value));
    engine.Change(x => SpeedFanImport.Apply(r, x, engine.LastReadings, false));
    Check("import of the names only: numbers still", before.All(b => settings.Sensors[b.Key].Slot == b.Value) && settings.Sensors["/gpu-nvidia/0/temperature/0"].Alias == "GPU");
}

{
    // first start without the driver, as on the first PC: then PawnIO is installed
    var source = new DemoSource { DriverReady = false };
    var settings = new Settings();
    var engine = new Engine(source, settings, file);
    Snapshot s = engine.Tick();
    Check("no driver: CPU without value, not 0", !s.DriverReady && s.Sensors.First(x => x.Raw.Id == "/amdcpu/0/temperature/2").Value == null);
    Check("no driver: no empty tile", s.Sensors.Where(x => x.Config.Pinned).All(x => x.Value.HasValue) && settings.TraySensor == "/gpu-nvidia/0/temperature/0");
    source.DriverReady = true;
    engine.Tick();
    Check("driver installed later: CPU and fans among the tiles", settings.Sensors["/amdcpu/0/temperature/2"].Pinned
        && settings.TraySensor == "/amdcpu/0/temperature/2" && settings.Sensors.Values.Count(c => c.Pinned && c.Id.Contains("/fan/")) == 2);
    engine.Change(x => (x.Sensors["/amdcpu/0/temperature/2"].Pinned, x.PinsByHand) = (false, true));
    source.DriverReady = false;
    engine.Tick();
    source.DriverReady = true;
    engine.Tick();
    Check("tiles chosen by hand: left alone", !settings.Sensors["/amdcpu/0/temperature/2"].Pinned);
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

{
    const string home = "https://github.com/deathwalker80/sensor-plus/";
    string sum = new('a', 64);
    string Json(string tag, string file, string url, string digest) =>
        $$"""{"tag_name":"{{tag}}","assets":[{"name":"SHA256SUMS.txt","browser_download_url":"x"},{"name":"{{file}}","browser_download_url":"{{url}}","digest":"{{digest}}"}]}""";
    var now = new Version(0, 1, 0, 0);
    bool Refused(string json)
    {
        try
        {
            Updates.Newer(json, now, true);
            return false;
        }
        catch (Exception e) when (e is FormatException or FileNotFoundException)
        {
            return true;
        }
    }
    string good = Json("v0.2.0", "Sensor-Plus-0.2.0.msi", home + "releases/download/v0.2.0/Sensor-Plus-0.2.0.msi", "sha256:" + sum);
    Check("update: newer version offered", Updates.Newer(good, now, true) is { File: "Sensor-Plus-0.2.0.msi" } u && u.Sha256 == sum && u.Version == new Version(0, 2, 0));
    Check("update: 0.10.0 is newer than 0.9.0", Updates.Newer(good.Replace("0.2.0", "0.10.0"), new Version(0, 9, 0), true) != null);
    Check("update: same or older version, nothing", Updates.Newer(good.Replace("0.2.0", "0.1.0"), now, true) == null && Updates.Newer(good, new Version(0, 3, 0), true) == null);
    Check("update: file from elsewhere, without SHA-256 or missing, refused", Refused(good.Replace(home, "https://example.com/"))
        && Refused(good.Replace("sha256:", "md5:")) && Refused(good.Replace(".msi", ".exe")) && Refused(good.Replace("v0.2.0", "next")));

    // a small server on this PC: the file is kept only if its SHA-256 is the one announced
    byte[] content = new byte[300_000];
    Random.Shared.NextBytes(content);
    using var listener = new System.Net.HttpListener();
    int port = 20000 + Random.Shared.Next(20000);
    listener.Prefixes.Add($"http://127.0.0.1:{port}/");
    listener.Start();
    Task serving = Task.Run(async () =>
    {
        for (int i = 0; i < 2; i++)
        {
            System.Net.HttpListenerContext c = await listener.GetContextAsync();
            c.Response.ContentLength64 = content.Length;
            await c.Response.OutputStream.WriteAsync(content);
            c.Response.Close();
        }
    });
    using var http = new HttpClient();
    string real = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content));
    int last = 0;
    var file1 = new Update(new Version(0, 2, 0), "", "a.msi", $"http://127.0.0.1:{port}/a", real);
    string saved = await Updates.Download(http, file1, folder, p => last = p);
    Check("update: download whole, 100%", File.ReadAllBytes(saved).SequenceEqual(content) && last == 100);
    bool refused = false;
    try
    {
        await Updates.Download(http, file1 with { File = "b.msi", Sha256 = sum }, folder, _ => { });
    }
    catch (InvalidDataException)
    {
        refused = !File.Exists(Path.Combine(folder, "b.msi"));
    }
    Check("update: wrong SHA-256, file deleted", refused);
    await serving;
}

Directory.Delete(folder, true);
Console.WriteLine(failed == 0 ? "all passed" : failed + " failed");
return failed;

using System.Buffers.Binary;
using System.Text;
using SensorPlus.Core;
using SensorPlus.Demo;

// Tests [speedfansens.cfg] [folder for the plugin test]
if (args.Length == 4 && args[0] == "--guard")
{
    // the tests start themselves as the process that holds the fans, with a file in place of the motherboard
    return new FanGuard(new FilePort(args[2]), Console.In, Console.Out, args[1], TimeSpan.FromSeconds(double.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture))).Run();
}
if (args.Length == 4 && args[0] == "--holder")
{
    // a program with a fan under control, to be killed by the test
    var control = new FanControl(() => GuardProcess(args[1], args[2], args[3]));
    var fans = new Dictionary<string, (string, List<FanPoint>)> { ["/x/control/0"] = ("/x/temperature/0", FanCurve.Usual()) };
    while (true)
    {
        control.Update([State("/x/temperature/0", SensorKind.Temperature, 60)], fans, 1);
        Thread.Sleep(200);
    }
}

if (args.Length == 4 && args[0] == "--dashboard")
{
    // on Windows, with Rainmeter open: invented sensors published for real, the dashboard installed and loaded. After "Enter" the pump stops.
    var source = new DemoSource();
    string path = Path.Combine(Path.GetTempPath(), "sp-dashboard.json");
    File.Delete(path);
    using var engine = new Engine(source, new Settings { IntervalSeconds = 1 }, path);
    IReadOnlyList<SensorState> all = engine.Tick().Sensors;
    using var models = new MemoryStream();
    System.IO.Compression.ZipFile.CreateFromDirectory(args[3], models);
    models.Position = 0;
    (string? saved, _) = Dashboard.Install(args[1], args[2], Dashboard.Files(models, all, DashboardChoice.For(all, null, true), true), 0, 0, DateTime.Now, true,
        [new Area(0, 0, 1920, 1080)]);
    Console.WriteLine("saved: " + saved);
    engine.Start();
    Console.ReadLine();
    source.PumpStopped = true;
    Console.ReadLine();
    return 0;
}

static System.Diagnostics.ProcessStartInfo GuardProcess(string note, string port, string silence) => Myself("--guard", note, port, silence);

static System.Diagnostics.ProcessStartInfo Myself(params string[] args)
{
    var i = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!);
    foreach (string a in args)
    {
        i.ArgumentList.Add(a);
    }
    return i;
}

static SensorState State(string id, SensorKind kind, double? value, SensorConfig? config = null) => new()
{
    Raw = new Reading(id, "X", HardwareClass.Motherboard, id, kind, "", value),
    Config = config ?? new SensorConfig { Id = id },
    Value = value,
};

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
    Check("second temperature of a disk: name of the disk", s.Sensors.First(x => x.Raw.Id == "/nvme/lexar-ssd-nm790-2tb/temperature/1").Name == "G: Lexar SSD NM790 2TB #1");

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

{
    var start = new DateTime(2026, 12, 22, 20, 0, 0, DateTimeKind.Utc);
    var watch = new AlarmWatch();
    var pump = new SensorConfig { Low = 500 };
    IReadOnlyList<AlarmEvent> At(double seconds, double? rpm) => watch.Look([State("/x/fan/5", SensorKind.Fan, rpm, pump)], start.AddSeconds(seconds));
    Check("alarm: pump that turns, nothing", At(0, 4700).Count == 0);
    Check("alarm: one odd reading, nothing", At(2, 0).Count == 0 && At(4, 4700).Count == 0 && At(20, 4700).Count == 0);
    bool early = At(22, 0).Count + At(24, 0).Count > 0;
    IReadOnlyList<AlarmEvent> begin = At(28, 0);
    Check("alarm: pump stopped for 5 seconds", !early && begin is [{ Begins: true, TooLow: true, Limit: 500, Value: 0 }] && watch.Active.Count() == 1);
    Check("alarm: told once, and a lost reading does not end it", At(30, 0).Count == 0 && At(32, null).Count == 0 && At(60, null).Count == 0 && watch.Active.Count() == 1);
    Check("alarm: ends after 15 seconds back to normal", At(62, 4700).Count == 0 && At(70, 4700).Count == 0 && At(78, 4700) is [{ Begins: false }] && !watch.Active.Any());

    var source = new DemoSource();
    var settings = new Settings();
    var engine = new Engine(source, settings, file);
    Snapshot s = engine.Tick();
    SensorConfig c = settings.Sensors["/lpc/nct6701d/0/fan/6"];
    Check("alarm: proposed for the pump that turns, not for the empty connector", c.Low == 500 && settings.Sensors["/lpc/nct6701d/0/fan/5"].Low == null
        && settings.Sensors["/lpc/nct6701d/0/fan/0"].Low == null);
    engine.Change(x => x.Sensors[c.Id].Low = null);
    engine.Tick();
    Check("alarm: taken away by the user, it does not come back", c.Low == null);
    Check("disks: state and letters", s.Disks.Count == 6 && s.Sensors.First(x => x.Raw.Id == "/nvme/sabrent-rocket-4.0-1tb/temperature/0").Name == "C: Sabrent Rocket 4.0 1TB");
}

{
    string place = Path.Combine(folder, "history");
    var store = new HistoryStore(place);
    DateTime now = DateTime.Now;
    DateTime begin = now.AddDays(-3);
    begin = begin.AddTicks(-(begin.Ticks % TimeSpan.TicksPerMinute));
    var pinned = new SensorConfig { Pinned = true };
    List<SensorState> Both(double v) => [State("/x/temperature/0", SensorKind.Temperature, v), State("/x/clock/0", SensorKind.Clock, v), State("/x/voltage/0", SensorKind.Voltage, v, pinned)];
    int minutes = 3 * 1440;
    for (int i = 0; i < minutes; i++)
    {
        foreach (int second in new[] { 0, 30 })
        {
            store.Add(Both(i % 100 + (second == 0 ? 0 : 1)), begin.AddMinutes(i).AddSeconds(second), 30);
        }
    }
    store.Flush(30);
    Dictionary<string, List<HistoryPoint>> all = store.Read(["/x/temperature/0", "/x/clock/0", "/x/voltage/0"], begin, now, int.MaxValue);
    Check("history: every minute, average, min and max", all["/x/temperature/0"].Count == minutes
        && all["/x/temperature/0"].Select((p, i) => p.Average == i % 100 + 0.5 && p.Min == i % 100 && p.Max == i % 100 + 1).All(x => x));
    Check("history: what is not worth it is not written, what is pinned is", all["/x/clock/0"].Count == 0 && all["/x/voltage/0"].Count == minutes);
    List<HistoryPoint> few = store.Read(["/x/temperature/0"], begin, now, 500)["/x/temperature/0"];
    Check("history: put together for the chart without losing the peaks", few.Count is > 300 and <= 500 && few.Max(p => p.Max) == 100 && few.Min(p => p.Min) == 0);
    var again = new HistoryStore(place);
    again.Add(Both(50), now.AddMinutes(1), 30);
    again.Flush(30);
    Check("history: goes on after a restart", again.Read(["/x/voltage/0"], begin, now.AddMinutes(2), int.MaxValue)["/x/voltage/0"].Count == minutes + 1);
    string csv = store.Export([("/x/temperature/0", "CPU \"a\"")], begin, begin.AddMinutes(1), new System.Globalization.CultureInfo("it-IT"));
    Check("history: file for the Italian Excel", csv.Split("\r\n") is [var head, var first, ..] && head == "\"\";\"CPU \"\"a\"\"\"" && first.EndsWith(";0,5"));
    File.WriteAllText(Path.Combine(place, "2020-01-01.csv"), "");
    var fresh = new HistoryStore(place);
    fresh.Add(Both(50), now.AddMinutes(2), 30);
    fresh.Flush(30);
    Check("history: old days deleted, the others kept", !File.Exists(Path.Combine(place, "2020-01-01.csv")) && Directory.GetFiles(place).Length >= 4);
    var e = new AlarmEvent(now, true, "/x/fan/5", "Water; Pump", SensorKind.Fan, "RPM", 0, 500, true);
    store.Write(e);
    store.Write(e with { Begins = false, Value = null });
    Check("history: alarms come back, newest first", store.Alarms(10) is [{ Begins: false, Value: null }, { Begins: true, Name: "Water; Pump", Limit: 500, TooLow: true }]);
}

{
    List<FanPoint> usual = FanCurve.Usual();
    Check("curve: straight lines, minimum, full speed", FanCurve.At(usual, 20) == 30 && FanCurve.At(usual, 62.5) == 50 && FanCurve.At(usual, 90) == 100 && FanCurve.At(usual, 200) == 100);
    List<FanPoint> odd = FanCurve.Clean([new() { Temperature = 80, Percent = 5 }, new() { Temperature = 40, Percent = 60 }]);
    Check("curve: never slower when hotter, never under the minimum", odd[0].Temperature == 40 && odd[1].Percent == 60
        && FanCurve.Clean([new() { Temperature = 40, Percent = 0 }, new() { Temperature = 50, Percent = 0 }]).All(p => p.Percent == FanCurve.MinPercent));
    Check("curve: not a curve, the usual one", FanCurve.Clean([new() { Temperature = double.NaN }, new()]).Count == 5 && FanCurve.Clean(null).Count == 5);
    var m = new FanMotion();
    double? first = m.Step(usual, 60, 2);
    Check("motion: a wave of one degree does not move the fan", Enumerable.Range(0, 20).All(i => m.Step(usual, 60 - i % 2, 2) == first));
    double? hot = m.Step(usual, 80, 1);
    Check("motion: up quickly, down slowly", hot == first + 25 && m.Step(usual, 95, 0.1) == 100 && m.Step(usual, 40, 2) == 96);
    Check("motion: temperature lost, back to the BIOS", m.Step(usual, null, 2) != null && m.Step(usual, null, 2) != null && m.Step(usual, null, 2) == null);
}

{
    // real processes, killed for real
    string note = Path.Combine(folder, "fans.active");
    string port = Path.Combine(folder, "port.txt");
    string Fan() => File.Exists(port) ? File.ReadAllText(port) : "";
    bool Soon(Func<bool> what, double seconds = 10)
    {
        for (DateTime end = DateTime.UtcNow.AddSeconds(seconds); DateTime.UtcNow < end; Thread.Sleep(50))
        {
            try
            {
                if (what())
                {
                    return true;
                }
            }
            catch (IOException)
            {
                // being written
            }
        }
        return false;
    }
    int Guard() => int.Parse(File.ReadAllText(port + ".pid"));
    var fans = new Dictionary<string, (string, List<FanPoint>)> { ["/x/control/0"] = ("/x/temperature/0", FanCurve.Usual()) };
    var none = new Dictionary<string, (string, List<FanPoint>)>();
    SensorState hot = State("/x/temperature/0", SensorKind.Temperature, 70);
    using (var control = new FanControl(() => GuardProcess(note, port, "3")))
    {
        control.Update([hot], none, 1);
        Check("fans: nothing asked, no guard", control.State == FanState.Off && !File.Exists(port + ".pid"));
        Check("fans: follow the curve, and a note says so", Soon(() =>
        {
            control.Update([hot], fans, 1);
            return Fan() == "60" && File.Exists(note) && control.State == FanState.On && control.Asked("/x/control/0") == 60;
        }));
        control.Update([hot], none, 1);
        Check("fans: turned off, back to the BIOS", Soon(() => Fan() == "bios" && !File.Exists(note) && control.State == FanState.Off));
        Soon(() =>
        {
            control.Update([hot], fans, 1);
            return Fan() == "60";
        });
        SensorState lost = State("/x/temperature/0", SensorKind.Temperature, null);
        for (int i = 0; i < 4; i++)
        {
            control.Update([lost], fans, 1);
        }
        Check("fans: temperature lost, back to the BIOS", Soon(() => Fan() == "bios" && !File.Exists(note)));
    }
    Check("fans: the program closes, no guard left", Soon(() => !Alive(Guard())));

    System.Diagnostics.Process holder = System.Diagnostics.Process.Start(Myself("--holder", note, port, "3"))!;
    bool held = Soon(() => Fan() == "46" || Fan() == "47");
    holder.Kill();
    Check("fans: the program is killed, back to the BIOS", held && Soon(() => Fan() == "bios" && !File.Exists(note)));

    // hung: no word any more, with the pipe still open
    var info = GuardProcess(note, port, "1");
    (info.RedirectStandardInput, info.RedirectStandardOutput) = (true, true);
    System.Diagnostics.Process mute = System.Diagnostics.Process.Start(info)!;
    mute.StandardInput.WriteLine("set 70 /x/control/0");
    mute.StandardInput.Flush();
    held = Soon(() => Fan() == "70");
    Check("fans: the program hangs, back to the BIOS", held && Soon(() => Fan() == "bios" && !File.Exists(note)) && mute.WaitForExit(3000) && mute.ExitCode == FanGuard.Silent);

    using (var control = new FanControl(() => GuardProcess(note, port, "3")))
    {
        Soon(() =>
        {
            control.Update([hot], fans, 1);
            return Fan() == "60";
        });
        System.Diagnostics.Process.GetProcessById(Guard()).Kill();
        Check("fans: the guard is killed, fans at 100% and it is said", Soon(() =>
        {
            control.Update([hot], fans, 1);
            return Fan() == "100" && control.State == FanState.Lost;
        }) && File.Exists(note));
    }
    Thread.Sleep(500);
    Check("fans: after that nothing touches them until the PC restarts", Fan() == "100");
    string[] lines = File.ReadAllLines(note);
    lines[0] = DateTime.UtcNow.AddDays(-1).ToString("O");
    File.WriteAllLines(note, lines);
    using (var control = new FanControl(() => GuardProcess(note, port, "3")))
    {
        Check("fans: PC restarted, control possible again", Soon(() =>
        {
            control.Update([hot], fans, 1);
            return Fan() == "60" && control.State == FanState.On;
        }));
    }
    static bool Alive(int pid)
    {
        try
        {
            return !System.Diagnostics.Process.GetProcessById(pid).HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}

{
    string root = AppContext.BaseDirectory;
    while (!File.Exists(Path.Combine(root, "build.sh")))
    {
        root = Path.GetDirectoryName(root)!;
    }
    using var models = new MemoryStream();
    System.IO.Compression.ZipFile.CreateFromDirectory(Path.Combine(root, "src", "dashboard"), models);
    var engine = new Engine(new DemoSource(), new Settings(), file);
    IReadOnlyList<SensorState> all = engine.Tick().Sensors;
    DashboardChoice choice = DashboardChoice.For(all, null, false);
    Check("dashboard: right sensors by itself", choice is { CpuTemperature: "/amdcpu/0/temperature/2", GpuTemperature: "/gpu-nvidia/0/temperature/0",
        Fan1: "/lpc/nct6701d/0/fan/0", Fan2: "/lpc/nct6701d/0/fan/6", Fan2Name: "Pompa" });
    Check("dashboard: what the user chose stays", DashboardChoice.For(all, new DashboardChoice { CpuTemperature = "/lpc/nct6701d/0/temperature/0", Fan1Name = "Radiatore" }, false)
        is { CpuTemperature: "/lpc/nct6701d/0/temperature/0", Fan1Name: "Radiatore" });
    string Read(Dictionary<string, byte[]> f, string name) => System.Text.Encoding.Unicode.GetString(f[name])[1..];
    models.Position = 0;
    Dictionary<string, byte[]> files = Dashboard.Files(models, all, choice, false);
    foreach (string name in files.Keys.Where(k => k.EndsWith(".ini")))
    {
        string[] sections = Read(files, name).Split("\r\n").Where(l => l.StartsWith('[') && l.EndsWith(']')).ToArray();
        Check("dashboard: " + name + " filled in, no section twice", !Read(files, name).Contains('{') && !Read(files, name).Contains(";<") && sections.Distinct().Count() == sections.Length);
    }
    string planet = Read(files, "Planet/Planet.ini");
    Check("dashboard: disks in the order of their letters", planet.Contains("Disk1=C:\r\nDisk1Temp=/nvme/sabrent-rocket-4.0-1tb/temperature/0") && planet.Contains("CpuName=RYZEN 9 9900X"));
    // a small PC: one disk, no graphics card, no fan
    List<SensorState> few = all.Where(s => s.Raw.Class is HardwareClass.Cpu or HardwareClass.Memory || s.Raw.Drive == "C:").ToList();
    models.Position = 0;
    Dictionary<string, byte[]> small = Dashboard.Files(models, few, DashboardChoice.For(few, null, true), true);
    Check("dashboard: small PC, only what is there", !small.ContainsKey("Cooling/Cooling.ini") && !Read(small, "Planet/Planet.ini").Contains("[GpuBig]")
        && Read(small, "Planet/Planet.ini").Contains("[Disk1Letter]") && !Read(small, "Planet/Planet.ini").Contains("[Disk2Letter]"));

    Area[] screens = [new(0, 0, 3440, 1440), new(1517, 1440, 1920, 480)];
    string Closed(string x, string y, int left, int top) => string.Join(',', Dashboard.MakeLayout($"[A]\nActive=1\nWindowX={x}\nWindowY={y}\n", left, top, new HashSet<string>(), screens).Closed);
    Check("dashboard: places written as Rainmeter does", Closed("100%", "0", 0, 0) == "" && Closed("50%", "10%", 1000, 0) == "A" && Closed("20R@2", "5@2", 1517, 1440) == "A"
        && Closed("100%@2", "50%@2", 1517, 1440) == "A" && Closed("5@2", "5@2", 1517, 1440) == "" && Closed("odd", "5", 0, 0) == ""
        && Closed("(#SCREENAREAWIDTH#-200)", "68", 1520, 0) == "A" && Closed("(#SCREENAREAWIDTH#-200)", "68", 0, 0) == "" && Closed("(1/", "5", 0, 0) == "" && Closed("(#CURRENTCONFIGWIDTH#)", "5", 0, 0) == "");
    Check("dashboard: a skin never moved, by its own place", Dashboard.MakeLayout("[A]\nActive=2\n", 0, 0, new HashSet<string>(), [new(0, 0, 1920, 1080)],
        (config, n, key) => (config, n, key) switch { ("A", 2, "DefaultWindowX") => "50%", ("A", 2, "DefaultWindowY") => "50%", ("A", 2, "DefaultAnchorY") => "50%", _ => null }).Closed is ["A"]);
    string data = Path.Combine(folder, "Rainmeter");
    string skins = Path.Combine(folder, "Skins");
    Directory.CreateDirectory(data);
    string ini = "[Rainmeter]\r\nSkinPath=X\r\n\r\n[Ageo\\Date]\r\nActive=1\r\nWindowX=1517\r\nWindowY=1449\r\n\r\n[Sys\\CPU]\r\nActive=1\r\nWindowX=2182\r\nWindowY=1440\r\n\r\n"
        + "[Sys\\Old]\r\nActive=0\r\nWindowX=2200\r\nWindowY=1500\r\n\r\n[Robik\\Clock]\r\nActive=1\r\nWindowX=3588\r\nWindowY=-470\r\n";
    File.WriteAllText(Path.Combine(data, "Rainmeter.ini"), ini, System.Text.Encoding.Unicode);
    (string? saved, IReadOnlyList<string> closed) = Dashboard.Install(data, skins, files, 1517, 1440, new DateTime(2026, 12, 22, 21, 0, 0), false, screens);
    string made = File.ReadAllText(Path.Combine(data, "Layouts", "Sensor Plus", "Rainmeter.ini"));
    Check("dashboard: layout of now saved, bit by bit", saved == "Prima di Sensor Plus 2026-12-22 21.00"
        && File.ReadAllBytes(Path.Combine(data, "Rainmeter.ini")).SequenceEqual(File.ReadAllBytes(Path.Combine(data, "Layouts", saved, "Rainmeter.ini"))));
    Check("dashboard: only the skins under it are closed", closed is ["Sys\\CPU"] && made.Contains("[Ageo\\Date]\r\nActive=1") && made.Contains("[Robik\\Clock]\r\nActive=1")
        && made.Contains("[Sys\\CPU]\r\nActive=0") && made.Contains("[SensorPlus\\Planet]\r\nActive=1\r\nWindowX=2174\r\nWindowY=1440"));
    File.WriteAllText(Path.Combine(data, "Rainmeter.ini"), made, System.Text.Encoding.Unicode);
    Check("dashboard: installed again, nothing to save and nothing twice", Dashboard.Install(data, skins, files, 1517, 1440, DateTime.Now, false, screens) is (null, { Count: 0 })
        && File.ReadAllText(Path.Combine(data, "Layouts", "Sensor Plus", "Rainmeter.ini")) == made && Dashboard.Write(Path.Combine(skins, "SensorPlus"), files) == 0);
}

Directory.Delete(folder, true);
Console.WriteLine(failed == 0 ? "all passed" : failed + " failed");
return failed;


/// <summary>A motherboard made of one file: what the fan was told last.</summary>
sealed class FilePort(string path) : IFanPort
{
    public void Open() => File.WriteAllText(path + ".pid", Environment.ProcessId.ToString());

    public bool Set(string id, double percent)
    {
        File.WriteAllText(path, percent.ToString("0"));
        return true;
    }

    public void Restore(string id) => File.WriteAllText(path, "bios");
}

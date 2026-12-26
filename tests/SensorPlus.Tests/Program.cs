using System.Buffers.Binary;
using System.Text;
using SensorPlus.Boards;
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

if (args.Length == 1 && args[0] == "--windows")
{
    // on Windows: a line written in the log is heard at once, and the shutdown is taken and stopped
    int heard = 0;
    using var log = new EventLog.Watch("*[System[Provider[@Name='SensorPlusTrial']]]", () => Interlocked.Increment(ref heard));
    using var real = new EventLog.Watch(HardwareErrors.Query, () => { });
    var write = System.Diagnostics.Process.Start("eventcreate.exe", ["/L", "SYSTEM", "/T", "WARNING", "/SO", "SensorPlusTrial", "/ID", "17", "/D", "trial"]);
    write.WaitForExit();
    for (int i = 0; i < 50 && heard == 0; i++)
    {
        Thread.Sleep(100);
    }
    List<Trouble> written = HardwareErrors.Group(EventLog.Read("*[System[Provider[@Name='SensorPlusTrial']]]"));
    var clock = System.Diagnostics.Stopwatch.StartNew();
    int errors = HardwareErrors.Group(EventLog.Read(HardwareErrors.LastMonth)).Count;
    Console.WriteLine($"heard {heard}, read {written.Count}, hardware errors of the month {errors} in {clock.ElapsedMilliseconds} ms");
    string? off = Power.Off(600, "Sensor Plus: trial");
    string? again = Power.Cancel();
    string? nothing = Power.Cancel();
    Console.WriteLine($"shutdown: {off ?? "taken"}, stopped: {again ?? "yes"}, nothing left to stop: {nothing ?? "?"}");
    return log.Works && real.Works && heard > 0 && written is [{ Code: "whea-pcie", Severe: false }] && off == null && again == null && nothing != null ? 0 : 1;
}

if (args.Length == 3 && args[0] == "--dashboard")
{
    // on Windows, with Rainmeter open: invented sensors published for real, the dashboard installed, then changed live by the words read
    var source = new DemoSource();
    string path = Path.Combine(Path.GetTempPath(), "sp-dashboard.json");
    File.Delete(path);
    using var engine = new Engine(source, new Settings { IntervalSeconds = 1 }, path);
    IReadOnlyList<SensorState> all = engine.Tick().Sensors;
    var board = new Board { Width = 1920, Height = 1080, Taskbar = 48 };
    void Fill(string model)
    {
        foreach (Piece p in BoardModels.Make(model, BoardSensors.For(all), true, board.Width, board.Floor))
        {
            board.Add(p);
        }
    }
    Fill("planet");
    (int, int) Size(Piece p) => (new Maker(board, all, true).Make(p).PixelWidth, new Maker(board, all, true).Make(p).PixelHeight);
    (string? saved, _) = Dashboard.Install(args[1], args[2], Skin.Files(board, all, true), board, Size, DateTime.Now, true, [new Area(0, 0, 1920, 1080)]);
    Console.WriteLine("saved: " + saved);
    engine.Start();
    using var live = new LiveBoard(args[1], args[2], RainmeterLink.Send);
    void Show(Piece p, bool isNew) => live.Show(board, p, new Maker(board, all, true).Make(p), isNew);
    while (Console.ReadLine() is { Length: > 0 } word)
    {
        switch (word)
        {
            case "open":
                Console.WriteLine(RainmeterLink.Send("!LoadLayout \"Sensor Plus\""));
                continue;
            case "calm" or "awake":
                Console.WriteLine(RainmeterLink.Send($"!SetVariableGroup Calm {(word == "calm" ? 5 : 0)} SensorPlus"));
                continue;
            case "alarm":
                source.PumpStopped = true;
                break;
            case "move":
                // as a drag does: many places, one after the other
                Piece planet = board.Pieces.First(p => p.Kind == PieceKind.Planet);
                for (int i = 0; i < 100; i++)
                {
                    planet.X -= 3;
                    live.Move(board, planet);
                    Thread.Sleep(10);
                }
                break;
            case "theme":
                source.PumpStopped = false;
                board.Theme = "neon";
                board.Pieces.ForEach(p => Show(p, false));
                break;
            case "gauges":
                foreach (Piece p in board.Pieces.ToList())
                {
                    live.Remove(board, p.Slot);
                }
                board.Pieces.Clear();
                board.Theme = "amber";
                Fill("gauges");
                board.Pieces.ForEach(p => Show(p, true));
                break;
            case "minimal":
                board.Pieces.ForEach(p => live.Remove(board, p.Slot));
                while (!live.Idle)
                {
                    Thread.Sleep(50);
                }
                board.Pieces.Clear();
                board.Theme = "green";
                Fill("minimal");
                board.Pieces.ForEach(p =>
                {
                    p.Y -= 300;
                    Show(p, true);
                });
                break;
        }
        do
        {
            Thread.Sleep(100);
        }
        while (!live.Idle);
        Piece first = board.Pieces.First(p => p.Kind != PieceKind.Panel);
        Console.WriteLine($"{live.Problem ?? "done"} {first.Slot} {first.X} {first.Y} {board.Pieces.Count}");
    }
    return 0;
}

if (args.Length == 1 && args[0] == "--reopen")
{
    return Reopening.Run();
}
if (args.Length == 4 && args[0] == "--settings")
{
    // settings with a dashboard on the panel, to weigh the program with it
    using var engine = new Engine(new DemoSource(), new Settings(), args[1]);
    IReadOnlyList<SensorState> all = engine.Tick().Sensors;
    var board = new Board { Width = int.Parse(args[2]), Height = int.Parse(args[3]), Taskbar = 48 };
    foreach (Piece p in BoardModels.Make("planet", BoardSensors.For(all), true, board.Width, board.Floor))
    {
        board.Add(p);
    }
    new Settings { Board = board, Panel = true, CheckUpdates = false, Language = "en" }.Save(args[1]);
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
    // as on the first PC: numbers given by an early version, with the secondary sensors in, and a skin that uses 1 and 8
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
    Check("broken settings: copy kept, defaults used", s.LoadProblem != null && File.ReadAllText(file + ".bad") == "{ broken" && s.IntervalSeconds == 1);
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
        $$"""{"tag_name":"{{tag}}","assets":[{"name":"SHA256SUMS.txt","browser_download_url":"https://github.com/deathwalker80/sensor-plus/s"},{"name":"SHA256SUMS.txt.sig","browser_download_url":"https://github.com/deathwalker80/sensor-plus/s.sig"},{"name":"{{file}}","browser_download_url":"{{url}}","digest":"{{digest}}"}]}""";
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

    Check("update: a release without its signature is refused", Refused(good.Replace("SHA256SUMS.txt.sig", "other")));
    {
        // made with ssh-keygen: ecdsa key "a" signs, key "b" is another one
        string at = Path.Combine(AppContext.BaseDirectory, "signed");
        byte[] sums = File.ReadAllBytes(Path.Combine(at, "sums.txt"));
        string by(string f) => File.ReadAllText(Path.Combine(at, f));
        IReadOnlyList<byte[]> a = ReleaseKey.Keys("# x\nsensor-plus " + by("a.pub")), b = ReleaseKey.Keys("sensor-plus " + by("b.pub"));
        Check("signature: many of them, all taken", Enumerable.Range(1, 12).All(i => ReleaseKey.Signed(sums, by($"{i}.sig"), a)));
        Check("signature: of another key, or on another text, refused", !ReleaseKey.Signed(sums, by("1.sig"), b) && !ReleaseKey.Signed([.. sums, 10], by("1.sig"), a) && !ReleaseKey.Signed(sums, by("1.sig"), []));
        Check("signature: made for something else, refused", !ReleaseKey.Signed(sums, by("other.sig"), a));
        string whole = by("1.sig");
        Check("signature: spoiled anywhere, refused and never an error", Enumerable.Range(0, whole.Length).All(i => whole[i] == '\n' || !ReleaseKey.Signed(sums, whole[..i] + (whole[i] == 'A' ? 'B' : 'A') + whole[(i + 1)..], a))
            && Enumerable.Range(0, whole.Length - 2).All(i => !ReleaseKey.Signed(sums, whole[..i], a)) && !ReleaseKey.Signed(sums, "", a));
        Check("signature: this program has its key", ReleaseKey.Own.Count > 0);
        var next = new Update(new Version(0, 2, 0), "", "Sensor-Plus-0.2.0.msi", "", new string('a', 64));
        Updates.Trust(next, sums, by("1.sig"), a);
        bool No(Update u, IReadOnlyList<byte[]> keys)
        {
            try
            {
                Updates.Trust(u, sums, by("1.sig"), keys);
                return false;
            }
            catch (InvalidDataException)
            {
                return true;
            }
        }
        Check("update: only what is in the signed list, by name and SHA-256", No(next, b) && No(next with { File = "Sensor-Plus-0.3.0.msi" }, a) && No(next with { Sha256 = new string('b', 64) }, a));
    }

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
    DateTime t0 = new(2026, 12, 25);
    List<HistoryPoint> Line(int n, Func<int, double> v) => Enumerable.Range(0, n).Select(i => new HistoryPoint(t0.AddMinutes(i), v(i), v(i) - 5, v(i) + 5)).ToList();
    List<HistoryPoint> Flat(int n, double v) => Enumerable.Range(0, n).Select(i => new HistoryPoint(t0.AddMinutes(i), v, v, v)).ToList();
    Check("habits: a fan that never stops gets an alarm at half of its slowest", Habits.Low(Line(480, i => 588 + i % 60)) == 250 && Habits.Low(Line(2000, i => i < 1500 ? 5 : 1010)) == 500);
    Check("habits: not a fan that stops by itself, nor one seen for a short time", Habits.Low(Line(480, i => i == 200 ? 5 : 900)) == null && Habits.Low(Line(479, _ => 900)) == null);
    Check("habits: a probe that never moves", Habits.Still(Flat(600, 68.85), Line(600, i => 30 + i / 60)) && !Habits.Still(Line(600, i => 30 + i / 60), Line(600, i => 30 + i / 60))
        && !Habits.Still(Flat(600, 68.85), Flat(600, 40)));
    Reading Of(string id, HardwareClass c, string name, SensorKind k, double v) => new(id, "Part", c, name, k, "", v, null);
    Reading[] those = [Of("/lpc/x/0/fan/0", HardwareClass.Motherboard, "Chassis Fan", SensorKind.Fan, 600), Of("/gpu/0/fan/1", HardwareClass.Gpu, "GPU Fan", SensorKind.Fan, 900),
        Of("/nvme/k/temperature/0", HardwareClass.Storage, "Temperature", SensorKind.Temperature, 40), Of("/nvme/k/temperature/2", HardwareClass.Storage, "Temperature #2", SensorKind.Temperature, 68.85),
        Of("/memory/dimm/0/temperature/0", HardwareClass.Memory, "DIMM #0", SensorKind.Temperature, 45), Of("/lpc/x/0/temperature/3", HardwareClass.Motherboard, "Temperature #3", SensorKind.Temperature, 45),
        Of("/lpc/ec/temperature/3", HardwareClass.Motherboard, "VRM", SensorKind.Temperature, 50)];
    var s = new Settings();
    foreach (Reading r in those)
    {
        s.Sensors[r.Id] = new SensorConfig { Id = r.Id };
    }
    s.Sensors["/lpc/ec/temperature/3"].Warning = 70;
    bool first = Defaults.AddThresholds(s, those);
    Check("thresholds: RAM gets them, a probe without a name does not, the ones of the user stay", first && s.Sensors["/memory/dimm/0/temperature/0"] is { Wanted: 65, Warning: 80 }
        && s.Sensors["/lpc/x/0/temperature/3"].Warning == null && s.Sensors["/lpc/ec/temperature/3"] is { Wanted: null, Warning: 70 });
    s.Sensors["/memory/dimm/0/temperature/0"].Warning = s.Sensors["/memory/dimm/0/temperature/0"].Wanted = null;
    Check("thresholds: taken away, they do not come back", !Defaults.AddThresholds(s, those) && s.Sensors["/memory/dimm/0/temperature/0"].Warning == null);
    int reads = 0;
    Action<Settings>? change = Habits.Look([.. those.Select(r => State2(r, s.Sensors[r.Id]))], t0, (ids, _, _) =>
    {
        reads++;
        return ids.ToDictionary(id => id, id => id.EndsWith("/2") ? Flat(600, 68.85) : id.Contains("fan") ? Line(600, _ => 600) : Line(600, i => 30 + i / 60));
    });
    change!(s);
    Check("habits: applied to the right sensors", s.Sensors["/lpc/x/0/fan/0"] is { Low: 250, LowProposed: true } && s.Sensors["/gpu/0/fan/1"].Low == null
        && s.Sensors["/nvme/k/temperature/2"] is { Hidden: true, StillJudged: true } && !s.Sensors["/nvme/k/temperature/0"].Hidden);
    Check("habits: nothing left to judge, no file read", Habits.Look([.. those.Select(r => State2(r, s.Sensors[r.Id]))], t0, (_, _, _) => throw new InvalidOperationException()) == null && reads == 1);
    SensorState State2(Reading r, SensorConfig c) => new() { Raw = r, Config = c, Value = r.Value };
    Check("readings: what a missing probe says is not a temperature", LhmSource.NoProbe(HardwareClass.Motherboard, SensorKind.Temperature, -1) && LhmSource.NoProbe(HardwareClass.Gpu, SensorKind.Temperature, 0)
        && !LhmSource.NoProbe(HardwareClass.Storage, SensorKind.Temperature, -5) && !LhmSource.NoProbe(HardwareClass.Motherboard, SensorKind.Fan, 0) && !LhmSource.NoProbe(HardwareClass.Gpu, SensorKind.Temperature, 31));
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
    var engine = new Engine(new DemoSource(), new Settings(), file);
    IReadOnlyList<SensorState> all = engine.Tick().Sensors;
    BoardSensors usual = BoardSensors.For(all);
    Check("dashboard: right sensors by itself", usual is { CpuTemperature: "/amdcpu/0/temperature/2", GpuTemperature: "/gpu-nvidia/0/temperature/0",
        Fan: "/lpc/nct6701d/0/fan/0", Pump: "/lpc/nct6701d/0/fan/6", CpuName: "Ryzen 9 9900X" } && usual.Disks[0] is { Drive: "C:", Temperature: "/nvme/sabrent-rocket-4.0-1tb/temperature/0" });
    Check("dashboard: a CPU sensor already chosen stays", BoardSensors.For(all, "/lpc/nct6701d/0/temperature/0").CpuTemperature == "/lpc/nct6701d/0/temperature/0");
    Board Made(string model, IReadOnlyList<SensorState> sensors, bool english)
    {
        var made = new Board { Left = 1517, Top = 1440 };
        foreach (Piece p in BoardModels.Make(model, BoardSensors.For(sensors), english, 1920, 480))
        {
            made.Add(p);
        }
        return made;
    }
    string Read(Dictionary<string, byte[]> f, string name) => System.Text.Encoding.Unicode.GetString(f[name])[1..];
    // a small PC: one disk, no graphics card, no fan
    List<SensorState> few = all.Where(s => s.Raw.Class is HardwareClass.Cpu or HardwareClass.Memory || s.Raw.Drive == "C:").ToList();
    foreach (string model in BoardModels.Names)
    {
        foreach ((IReadOnlyList<SensorState> sensors, string pc) in new[] { (all, "whole PC"), ((IReadOnlyList<SensorState>)few, "small PC") })
        {
            Board plan = Made(model, sensors, false);
            Dictionary<string, byte[]> of = Skin.Files(plan, sensors, false);
            bool good = plan.Pieces.Select(p => p.Slot).Distinct().Count() == plan.Pieces.Count;
            foreach (Piece p in plan.Pieces)
            {
                string skin = Read(of, Dashboard.Folder(p.Slot) + "/Piece.ini");
                string[] lines = skin.Split("\r\n");
                string[] sections = lines.Where(l => l.StartsWith('[') && l.EndsWith(']')).ToArray();
                bool pictures = lines.Where(l => l.StartsWith("ImageName=")).All(l => of.ContainsKey(Dashboard.Folder(p.Slot) + "/" + l["ImageName=#CURRENTPATH#".Length..]));
                Scene scene = new Maker(plan, sensors, false).Make(p);
                bool inside = p.X >= 0 && p.Y >= 0 && p.X + scene.PixelWidth <= 1920 && p.Y + scene.PixelHeight <= 480;
                if (sections.Distinct(StringComparer.OrdinalIgnoreCase).Count() != sections.Length || skin.Contains('{') || !pictures || !inside)
                {
                    Console.WriteLine($"      {p.Kind} {p.X},{p.Y} {scene.PixelWidth}x{scene.PixelHeight}");
                    good = false;
                }
            }
            Check($"dashboard: {model}, {pc}: no section twice, every picture there, all inside the monitor", good);
        }
    }
    // every ready-made one on every shape of screen: inside it, and no piece over another (rings may touch the round planet)
    (int, int)[] shapes = [(1920, 480), (1280, 480), (1280, 400), (1024, 600), (800, 480), (480, 480), (720, 720), (480, 800), (600, 1024), (480, 1920), (400, 1280), (1920, 1080), (3840, 2160), (1366, 768), (320, 240)];
    var wrong = new List<string>();
    var adapted = new List<string>();
    foreach ((int w, int h) in shapes)
    {
        foreach (string model in BoardModels.Names)
        {
            var one = new Board { Width = w, Height = h };
            BoardModels.Make(model, usual, false, w, h).ForEach(p => one.Add(p));
            Judge(one, model, wrong, w < 400);
        }
        foreach (string model in new[] { "planet", "gauges", "minimal" })
        {
            Board one = Made(model, all, false);
            one.Pieces.RemoveAll(p => p.Slot % 4 == 3);
            var maker = new Maker(one, all, false);
            BoardFit.To(one, w, h, 0, p => (maker.Make(p).PixelWidth, maker.Make(p).PixelHeight));
            Judge(one, model + " changed by hand", adapted, w < 400);
        }
    }
    void Judge(Board b, string name, List<string> bad, bool tiny)
    {
        var boxes = b.Pieces.Where(p => p.Kind != PieceKind.Panel).Select(p => (p, s: new Maker(b, all, false).Make(p))).Select(x => (x.p, x: x.p.X, y: x.p.Y, r: x.p.X + x.s.PixelWidth, b: x.p.Y + x.s.PixelHeight)).ToList();
        if (tiny)
        {
            return; // pieces have a smallest size: on a screen like this it is enough not to fail
        }
        foreach (var a in boxes)
        {
            if (a.x < 0 || a.y < 0 || a.r > b.Width + 1 || a.b > b.Height + 1)
            {
                bad.Add($"{b.Width}x{b.Height} {name}: {a.p.Kind} {a.p.Label} out {a.x},{a.y} {a.r},{a.b}");
            }
            foreach (var o in boxes.Where(o => o.p.Slot > a.p.Slot && a.p.Kind != PieceKind.Planet && o.p.Kind != PieceKind.Planet))
            {
                if (Math.Min(a.r, o.r) - Math.Max(a.x, o.x) > 3 && Math.Min(a.b, o.b) - Math.Max(a.y, o.y) > 3)
                {
                    bad.Add($"{b.Width}x{b.Height} {name}: {a.p.Kind} {a.p.Label}{a.p.Drive} over {o.p.Kind} {o.p.Label}{o.p.Drive}");
                }
            }
        }
    }
    wrong.Concat(adapted).Take(12).ToList().ForEach(Console.WriteLine);
    Check("screens: ready-made dashboards fit every shape", wrong.Count == 0);
    Check("screens: a dashboard changed by hand fits every shape", adapted.Count == 0);
    Area[] desk = [new(0, 0, 2560, 1440), new(2560, 0, 1920, 1080), new(1517, 1440, 1920, 480)];
    var follow = new Board { Left = 1517, Top = 1440, Width = 1920, Height = 480, Screen = desk[2] };
    Check("screens: the small one is suggested, found again when moved, and missed when away", Displays.Suggest(desk) == 2 && Displays.Suggest(desk[..1]) == 0
        && Displays.Follow(follow, [desk[0], new(-1920, 0, 1920, 480)]) && (follow.Left, follow.Top) == (-1920, 0) && !Displays.Follow(follow, desk[..2]));
    var part = new Board { Left = 100, Top = 50, Width = 800, Height = 300, Screen = new(0, 0, 1920, 480) };
    Check("screens: a part of a screen keeps its place in it", Displays.Follow(part, [desk[0], new(2560, 0, 1920, 480)]) && (part.Left, part.Top) == (2660, 50) && Board.Read(part.Write()).Screen == part.Screen);

    string skinsAt = Path.Combine(folder, "Skins of others");
    foreach (string f in new[] { "A/One/b.ini", "A/One/a.ini", "A/@Resources/no.ini", "SensorPlus/Pieces/01/Piece.ini", "Root/Root.ini" })
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(skinsAt, f))!);
        File.WriteAllText(Path.Combine(skinsAt, f), "");
    }
    Check("Rainmeter: skins listed and numbered as it does", RainmeterSkins.List(skinsAt).Select(f => $"{f.Config}/{f.File}/{f.Number}").SequenceEqual([@"A\One/a.ini/1", @"A\One/b.ini/2", "Root/Root.ini/1"]));
    Dictionary<string, SkinState> states = RainmeterSkins.States("[Rainmeter]\r\nLogging=0\r\n\r\n[A\\One]\r\nActive=2\r\nAlwaysOnTop=-2\r\nAlphaValue=120\r\nDraggable=0\r\n[Root]\r\nActive=0\r\n");
    Check("Rainmeter: its settings read", states.Count == 2 && states["a\\one"] == new SkinState(2, -2, 120, false, false) && states["Root"] == new SkinState(0, 0, 255, true, false));
    Check("Rainmeter: a layout name that Windows and Rainmeter take", RainmeterSkins.LayoutName(" a\"b/../c. ") == "ab..c" && RainmeterSkins.LayoutName("\"..\"") == null);
    string Setup(string name, string site) => "{\"assets\":[{\"name\":\"" + name + "\",\"digest\":\"sha256:" + new string('a', 64) + "\",\"browser_download_url\":\"" + site + name + "\"}]}";
    const string home = "https://github.com/rainmeter/rainmeter/releases/download/v5.0.2.5419/";
    Check("Rainmeter: only its own installer, from its own address", Updates.Rainmeter(Setup("Rainmeter-5.0.2.exe", home)).Version == new Version(5, 0, 2)
        && Throws(() => Updates.Rainmeter(Setup("Rainmeter-5.0.2.exe", "https://example.com/"))) && Throws(() => Updates.Rainmeter(Setup("Other.exe", home))));
    static bool Throws(Action a)
    {
        try
        {
            a();
            return false;
        }
        catch (FileNotFoundException)
        {
            return true;
        }
    }
    Check("dashboard: small PC, only what is there", Made("planet", few, true).Pieces.All(p => p.Kind != PieceKind.Fan) && Made("planet", few, true).Pieces.Count(p => p.Kind == PieceKind.Ring) == 1
        && !new Maker(Made("planet", few, true), few, true).Make(Made("planet", few, true).Pieces[0]).Elements.Any(e => e.Name.StartsWith("Gpu")));
    Board board = Made("planet", all, false);
    Board same = Board.Read(board.Write());
    Check("dashboard: written and read back", same.Write() == board.Write() && same.Pieces.Count == board.Pieces.Count);
    Board odd = Board.Read("{\"Width\":5,\"Hue\":-30,\"Pieces\":[{\"Kind\":\"Ring\",\"Slot\":7,\"X\":999999,\"Scale\":9000,\"Label\":\"" + new string('x', 90) + "\"},{\"Kind\":\"Bar\",\"Slot\":7},null]}");
    Check("dashboard: a file from outside is brought inside the limits", odd is { Width: 320, Hue: 330, Pieces: [{ Slot: 7, X: 300, Scale: 300, Label.Length: 40 }, { Slot: 1 }] });
    Check("dashboard: words for Rainmeter are cleaned", Maker.Clean("a[#b]%\"{c}|$\r\nd") == "abcd");
    var full = new Board();
    while (full.Add(new Piece()) != null)
    {
    }
    Check("dashboard: no more pieces than places", full.Pieces.Count == Piece.Most);
    Dictionary<string, byte[]> files = Skin.Files(board, all, false);
    (int, int) Size(Piece p) => (new Maker(board, all, false).Make(p).PixelWidth, new Maker(board, all, false).Make(p).PixelHeight);

    // the thread that talks to Rainmeter, with somebody else listening
    var heard = new List<string>();
    string talk = Path.Combine(folder, "Talk");
    Directory.CreateDirectory(talk);
    using (var link = new LiveBoard(talk, talk, c =>
    {
        lock (heard)
        {
            heard.Add(c);
        }
        Thread.Sleep(20);
        return true;
    }))
    {
        Piece moving = board.Pieces[0].Copy();
        link.Show(board, moving, new Maker(board, all, false).Make(moving), true);
        for (int i = 0; i < 50; i++)
        {
            moving.X++;
            link.Move(board, moving);
        }
        link.Remove(board, 2);
        while (!link.Idle)
        {
            Thread.Sleep(20);
        }
    }
    Check("live: a new piece is opened, the last place wins, the ones between are skipped", heard[0] == "!ActivateConfig \"SensorPlus\\Pieces\\01\" \"Piece.ini\"" && heard.Contains("!DeactivateConfig \"SensorPlus\\Pieces\\02\"")
        && heard.Last(c => c.StartsWith("!Move")) == $"!Move {1517 + board.Pieces[0].X + 50} {1440 + board.Pieces[0].Y} \"SensorPlus\\Pieces\\01\"" && heard.Count(c => c.StartsWith("!Move")) < 25
        && heard.Last(c => c.StartsWith("!ZPos")) == $"!ZPos -2 \"SensorPlus\\Pieces\\{board.Pieces.First(p => p.Kind == PieceKind.Panel).Slot:00}\""
        && File.Exists(Path.Combine(talk, "SensorPlus", "Pieces", "01", "Piece.ini")));

    const string shared = "<sys><id>SCPUUTI</id><label>CPU Utilization</label><value>14</value></sys><temp><id>TCPU</id><label>CPU &amp; more</label><value>45</value></temp><volt><id>V</id><label>+12 V</label><value>12,10</value></volt><sys><id>SDATE</id><label>Date</label><value>x</value></sys>";
    List<AidaValue> values = Aida.Parse(shared);
    Check("AIDA64: values read, of the old and of the new versions", values is [{ Kind: SensorKind.Load, Value: 14 }, { Label: "CPU & more", Value: 45 }, { Kind: SensorKind.Voltage, Value: 12.1 }]
        && Aida.Decode([.. System.Text.Encoding.Unicode.GetBytes(shared), 0, 0, 7, 7]) == shared && Aida.Decode([.. System.Text.Encoding.ASCII.GetBytes(shared), 0, 7]) == shared);
    var comparison = new Comparison();
    var speaking = new Engine(new DemoSource(), new Settings(), Path.Combine(folder, "aida.json"));
    for (int i = 0; i < 40; i++)
    {
        IReadOnlyList<SensorState> now = speaking.Tick().Sensors;
        double V(string id) => now.First(s => s.Raw.Id == id).Value!.Value;
        comparison.Add(now, [new("TGPU1", "GPU", SensorKind.Temperature, Math.Round(V("/gpu-nvidia/0/temperature/0"))), new("TMOBO", "Motherboard", SensorKind.Temperature, Math.Round(V("/lpc/nct6701d/0/temperature/2") - 4)),
            new("FPUMP", "AIO Pump", SensorKind.Fan, V("/lpc/nct6701d/0/fan/6") + 5), new("VP12V", "+12 V", SensorKind.Voltage, V("/lpc/nct6701d/0/voltage/4") + .2)]);
    }
    List<Pair> pairs = comparison.Pairs();
    Check("AIDA64: each sensor finds its own, and a steady gap can be corrected", pairs.Count == 4 && pairs.Single(p => p.Theirs == "GPU") is { Id: "/gpu-nvidia/0/temperature/0", Agree: true, Correctable: false }
        && pairs.Single(p => p.Theirs == "Motherboard") is { Agree: false, Correctable: true, Gap: < -3.5 and > -4.5 } && pairs.Single(p => p.Theirs == "AIO Pump") is { Id: "/lpc/nct6701d/0/fan/6", Agree: true, Correctable: false }
        && pairs.Single(p => p.Theirs == "+12 V") is { Id: "/lpc/nct6701d/0/voltage/4", Correctable: true });

    Area[] screens = [new(0, 0, 3440, 1440), new(1517, 1440, 1920, 480)];
    Board Block(int left, int top) => new() { Left = left, Top = top, Pieces = [new Piece { Slot = 1, Kind = PieceKind.Panel, X = 677, Width = 1243, Height = 480 }] };
    (int, int) Whole(Piece p) => (p.Width, p.Height);
    string Closed(string x, string y, int left, int top) => string.Join(',', Dashboard.MakeLayout($"[A]\nActive=1\nWindowX={x}\nWindowY={y}\n", Block(left, top), Whole, screens).Closed);
    Check("dashboard: places written as Rainmeter does", Closed("100%", "0", 0, 0) == "" && Closed("50%", "10%", 1000, 0) == "A" && Closed("20R@2", "5@2", 1517, 1440) == "A"
        && Closed("100%@2", "50%@2", 1517, 1440) == "A" && Closed("5@2", "5@2", 1517, 1440) == "" && Closed("odd", "5", 0, 0) == ""
        && Closed("(#SCREENAREAWIDTH#-200)", "68", 1520, 0) == "A" && Closed("(#SCREENAREAWIDTH#-200)", "68", 0, 0) == "" && Closed("(1/", "5", 0, 0) == "" && Closed("(#CURRENTCONFIGWIDTH#)", "5", 0, 0) == "");
    Check("dashboard: a skin never moved, by its own place", Dashboard.MakeLayout("[A]\nActive=2\n", Block(0, 0), Whole, [new(0, 0, 1920, 1080)],
        (config, n, key) => (config, n, key) switch { ("A", 2, "DefaultWindowX") => "50%", ("A", 2, "DefaultWindowY") => "50%", ("A", 2, "DefaultAnchorY") => "50%", _ => null }).Closed is ["A"]);
    string data = Path.Combine(folder, "Rainmeter");
    string skins = Path.Combine(folder, "Skins");
    Directory.CreateDirectory(data);
    string ini = "[Rainmeter]\r\nSkinPath=X\r\n\r\n[Ageo\\Date]\r\nActive=1\r\nWindowX=1517\r\nWindowY=1449\r\n\r\n[Sys\\CPU]\r\nActive=1\r\nWindowX=2182\r\nWindowY=1440\r\n\r\n"
        + "[Sys\\Old]\r\nActive=0\r\nWindowX=2200\r\nWindowY=1500\r\n\r\n[Robik\\Clock]\r\nActive=1\r\nWindowX=3588\r\nWindowY=-470\r\n";
    File.WriteAllText(Path.Combine(data, "Rainmeter.ini"), ini, System.Text.Encoding.Unicode);
    (string? saved, IReadOnlyList<string> closed) = Dashboard.Install(data, skins, files, board, Size, new DateTime(2026, 12, 22, 21, 0, 0), false, screens);
    string made = File.ReadAllText(Path.Combine(data, "Layouts", "Sensor Plus", "Rainmeter.ini"));
    Check("dashboard: layout of now saved, bit by bit", saved == "Prima di Sensor Plus 2026-12-22 21.00"
        && File.ReadAllBytes(Path.Combine(data, "Rainmeter.ini")).SequenceEqual(File.ReadAllBytes(Path.Combine(data, "Layouts", saved, "Rainmeter.ini"))));
    Check("dashboard: only the skins under it are closed", closed is ["Sys\\CPU"] && made.Contains("[Ageo\\Date]\r\nActive=1") && made.Contains("[Robik\\Clock]\r\nActive=1")
        && made.Contains("[Sys\\CPU]\r\nActive=0") && made.Contains("[SensorPlus\\Pieces\\01]\r\nActive=1\r\nWindowX=2344\r\nWindowY=1440"));
    File.WriteAllText(Path.Combine(data, "Rainmeter.ini"), made, System.Text.Encoding.Unicode);
    Check("dashboard: installed again, nothing to save and nothing twice", Dashboard.Install(data, skins, files, board, Size, DateTime.Now, false, screens) is (null, { Count: 0 })
        && File.ReadAllText(Path.Combine(data, "Layouts", "Sensor Plus", "Rainmeter.ini")) == made && Dashboard.Write(Path.Combine(skins, "SensorPlus"), files) == 0);
    Check("dashboard: pieces dragged on the desktop are found again", Dashboard.ReadPlaces(made.Replace("WindowX=2344", "WindowX=2300"), board) is var places && places[1] == (783, 0) && places.Count == board.Pieces.Count);
    File.WriteAllText(Path.Combine(data, "Rainmeter.ini"), "[Ageo\\Date]\nActive=1\nWindowX=1517\nWindowY=1449\n[SysDash\\Dash]\nActive=1\nWindowX=2182\nWindowY=1440\n", System.Text.Encoding.Unicode);
    (string? roomSaved, IReadOnlyList<string> under) = Dashboard.MakeRoom(data, skins, board, Size, new DateTime(2026, 12, 23, 9, 5, 0), false, screens);
    Check("panel: only the skins under it are closed, and the layout is saved first", roomSaved == "Prima di Sensor Plus 2026-12-23 09.05" && under.SequenceEqual([@"SysDash\Dash"])
        && File.Exists(Path.Combine(data, "Layouts", roomSaved, "Rainmeter.ini")));
    Piece shifted = board.Pieces[1];
    shifted.X += 11;
    Dashboard.Remember(data, board);
    Check("dashboard: the layout follows the editor, and closes nothing", File.ReadAllText(Path.Combine(data, "Layouts", "Sensor Plus", "Rainmeter.ini")) is var follows
        && Dashboard.ReadPlaces(follows, board)[shifted.Slot] == (shifted.X, shifted.Y) && follows.Contains("[Ageo\\Date]\r\nActive=1"));
    shifted.X -= 11;
    string his = "[Rainmeter]\nX=1\n[Ageo\\Time and Date]\nActive=1\nWindowX=1517\nWindowY=1449\n[Robik\\Clock]\nActive=1\nWindowX=3588\nWindowY=-470\n[SensorPlus\\Backdrop]\nActive=1\nWindowX=2997\nWindowY=1440\n[SensorPlus\\Planet]\nActive=1\nWindowX=2174\nWindowY=1440\n[Off]\nActive=0\nWindowX=1600\nWindowY=1500\n";
    Area[] three = [new(0, 0, 2560, 1440), new(2560, -1080, 1920, 1080), new(1517, 1440, 1920, 480)];
    Check("dashboard: the one that could not be changed is recognised on its monitor", Dashboard.Fixed(his, three) == three[2] && Dashboard.Fixed(his.Replace("[SensorPlus\\Planet]\nActive=1", "[SensorPlus\\Planet]\nActive=0"), three) == null
        && Dashboard.Fixed(his + "[SensorPlus\\Pieces\\01]\nActive=1\n", three) == null);
    Check("dashboard: skins of others on the same monitor", string.Join(',', Dashboard.Others(his, three[2], three, skins).Select(o => o.Config)) == @"Ageo\Time and Date");
    var asBefore = new Board { Left = 1517, Top = 1440, Width = 1920, Height = 480, Screen = three[2] };
    BoardModels.Make("planet", BoardSensors.For(all, null), false, 1920, 480).ForEach(p => asBefore.Add(p));
    (string changed, IReadOnlyList<string> gone) = Dashboard.MakeLayout(his, asBefore, Size, three);
    Check("dashboard: its pieces take its place, the clock beside it stays", gone.Count == 0 && !changed.Contains("Planet") && !changed.Contains("Backdrop") && changed.Contains("[Ageo\\Time and Date]\r\nActive=1")
        && changed.Split("[SensorPlus\\Pieces\\").Length == asBefore.Pieces.Count + 1);
    Check("dashboard: the one of the first builds gives way", !Dashboard.MakeLayout("[SensorPlus\\Planet]\nActive=1\nWindowX=2174\nWindowY=1440\n", board, Size, screens).Text.Contains("Planet"));
}

{
    Check("cadence: disks every 20 seconds, modules every 10, a slow part less often, the rest at every reading",
        Cadence.Pause(HardwareClass.Storage, false, 3, new Pace(1)) == 20 && Cadence.Pause(HardwareClass.Memory, true, 3, new Pace(1)) == 10
        && Cadence.Pause(HardwareClass.Memory, true, 400, new Pace(1)) == 20 && Cadence.Pause(HardwareClass.Gpu, false, 40, new Pace(1)) == 2
        && Cadence.Pause(HardwareClass.Gpu, false, 400, new Pace(1)) == 3 && Cadence.Pause(HardwareClass.Cpu, false, 10, new Pace(1)) == 1);
    Check("cadence: what the fans follow is read every time", Cadence.Pause(HardwareClass.Gpu, false, 400, new Pace(1, true)) == 1);
    Check("cadence: disks and modules nearly still while a game runs", Cadence.Pause(HardwareClass.Storage, false, 3, new Pace(10, false, true)) == 300
        && Cadence.Pause(HardwareClass.Memory, true, 3, new Pace(10, false, true)) == 120 && Cadence.Pause(HardwareClass.Gpu, false, 30, new Pace(10, false, true)) == 10);
    Check("game: slower, never faster than usual, 2 seconds with the fans", Cadence.Between(1, true, 10, false) == 10 && Cadence.Between(10, true, 5, false) == 10
        && Cadence.Between(1, true, 10, true) == 2 && Cadence.Between(1, false, 10, false) == 1);

    var source = new DemoSource();
    var settings = new Settings { GameSeconds = 15 };
    using var engine = new Engine(source, settings, file);
    Snapshot usual = engine.Tick();
    engine.Play(true);
    Snapshot playing = engine.Tick();
    Check("game: the readings slow down", usual is { Pause: 1, Playing: false } && playing is { Pause: 15, Playing: true });
    source.PumpStopped = true;
    engine.Tick();
    Check("game: a pump that stops brings the usual readings back", engine.Tick() is { Pause: 1, Playing: false });
    using var free = new Engine(new DemoSource(), new Settings { GameMode = false }, file);
    free.Play(true);
    Check("game: not if the user does not want it", free.Tick() is { Pause: 1, Playing: false });

    IReadOnlyList<SensorState> all = usual.Sensors;
    var writer = new PluginLayout.Writer();
    writer.Build(all, 5);
    engine.Change(x => x.Sensors[all[3].Raw.Id].Alias = "Another");
    byte[] fresh = PluginLayout.Build(all.Take(all.Count - 2).ToList(), 9);
    Check("plugin block: written over the one before, the same bytes as a new one", writer.Build(all.Take(all.Count - 2).ToList(), 9).AsSpan(0, writer.Length).SequenceEqual(fresh)
        && Encoding.Unicode.GetString(fresh).Contains("Another"));

    var board = new Board { Width = 1920, Height = 1080 };
    foreach (Piece p in BoardModels.Make("planet", BoardSensors.For(all), true, 1920, 1080))
    {
        board.Add(p);
    }
    double[] music = new double[Spectrum.Bars];
    using var painter = new Painter { Clock = new DateTime(2026, 12, 23, 12, 0, 0), Music = () => music, Volume = () => (.5, false) };
    painter.Values(all);
    Dictionary<PieceKind, Scene> scenes = board.Pieces.GroupBy(p => p.Kind).ToDictionary(g => g.Key, g => new Maker(board, all, true).Make(g.First()));
    void Turn(Motion m)
    {
        painter.Step(.1);
        foreach (Scene s in scenes.Values)
        {
            painter.Look(s, m);
        }
    }
    for (int i = 0; i < 50; i++)
    {
        Turn(Motion.Light);
    }
    painter.Step(.1);
    Check("panel: with the same values nothing is painted again, but the fan", scenes.All(s => painter.Look(s.Value, Motion.Light) == (s.Key == PieceKind.Fan)));
    Check("panel: a piece that stands still sleeps until the next reading", painter.Next(scenes[PieceKind.Planet], Motion.Light) == null && painter.Next(scenes[PieceKind.Fan], Motion.Light) == .08);
    music[3] = .9;
    painter.Step(.1);
    Check("panel: the bars move with the music", painter.Look(scenes[PieceKind.Music], Motion.Light));
    Turn(Motion.Still);
    painter.Step(.1);
    Check("panel: still during a game, fan and music too", scenes.Values.All(s => !painter.Look(s, Motion.Still)) && painter.Next(scenes[PieceKind.Fan], Motion.Still) == null
        && painter.Next(scenes[PieceKind.Music], Motion.Still) == null);
    string ini = Encoding.Unicode.GetString(Skin.Files(board, all, true).First(f => f.Key.EndsWith(".ini") && Encoding.Unicode.GetString(f.Value).Contains("Plugin=AudioLevel")).Value);
    Check("Rainmeter: the bars are measured only when the script asks", ini.Contains("Group=SensorPlus") && ini.Contains("music.lua") && ini.Split("Group=Audio").Length == Spectrum.Bars + 2);
}

{
    static bool Shut(double?[] fans, double?[] outputs, double?[] probes) => ShutChip.Is(fans.Select(v => (SensorKind.Fan, v))
        .Concat(outputs.Select(v => (SensorKind.Control, v))).Concat(probes.Select(v => (SensorKind.Temperature, v))));
    // the two states of the same NCT6701D, one minute apart
    Check("fan chip: shut is recognized", Shut([0, 0, 0, 0, 0, 0, 0], [100, 100, 100, 100, 100, 100, 100], [-1, -1]));
    Check("fan chip: open is left alone", !Shut([697, 1302, 0, 0, 0, 4673, 0], [31, 42, 60, 60, 60, 100, 60], [26, null]));
    Check("fan chip: fans that stand still are not a shut chip", !Shut([0, 0], [0, 30], [35]) && !Shut([0, 0], [100, 100], [35]) && !Shut([], [], [-1]));
    Check("fan chip: tried at once, then less and less often", ShutChip.Wait(0) == 0 && ShutChip.Wait(1) == 5 && ShutChip.Wait(3) == 20 && ShutChip.Wait(40) == 300);
}

{
    // hardware that gets worse
    string Line(string id, int level, string time) => $"<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><Provider Name='Microsoft-Windows-WHEA-Logger'/><EventID>{id}</EventID><Level>{level}</Level><TimeCreated SystemTime='{time}'/></System></Event>";
    List<Trouble> g = HardwareErrors.Group([Line("17", 3, "2026-12-26T10:00:00Z"), "<broken", Line("17", 3, "2026-12-26T09:00:00Z"), Line("18", 2, "2026-12-26T09:30:00Z"), Line("47", 3, "2026-12-24T09:00:00Z")]);
    Check("hardware errors: one for each day, part and kind", g.Count == 3 && g[0] is { Code: "whea-pcie", Count: 2, Severe: false } && g[1] is { Code: "whea-cpu", Severe: true } && g[2].Code == "whea-memory");
    DateTime at = g[0].Time;
    Check("hardware errors: told once a day, the serious ones always", HardwareErrors.Unseen(g, null, at).Count == 3 && HardwareErrors.Unseen(g, at, at).Count == 0
        && HardwareErrors.Unseen(g, at.AddHours(-0.7), at) is [{ Severe: true }] && HardwareErrors.Unseen(g, at.AddDays(-1), at).Count == 2);

    string place = Path.Combine(folder, "trend");
    var trend = new DiskTrend(place);
    DateTime t0 = DateTime.Now.AddDays(-2);
    DiskState D(double? life, double? spare, long? damage, string key = "AB") => new("/nvme/x", "Disk", "C:", DiskHealth.Good, null, false, new DiskWear(key, life, spare, damage));
    int minute = 0;
    List<Trouble> See(DiskState d) => trend.Look([d], t0.AddMinutes(minute++), true);
    Check("disks: how they are is not news", See(D(50, 100, 3)).Count + See(D(50, 100, 3)).Count == 0);
    Check("disks: one odd answer is not either", See(D(0, 0, 900)).Count + See(D(50, 100, 3)).Count + See(D(0, 0, 900)).Count + See(D(50, 100, 3)).Count == 0);
    Check("disks: more damaged blocks are", See(D(50, 100, 5)).Count == 0 && See(D(50, 100, 5)) is [{ Code: "disk-damage", From: 3, To: 5, Name: "C: Disk" }]);
    bool quiet = true;
    for (int i = 6; i < 20; i++)
    {
        quiet &= See(D(50, 100, i)).Count == 0;
    }
    Check("disks: one that fails by the minute is told once, up to the last number", quiet && trend.Troubles.Count == 1 && trend.Troubles[0].To >= 18);
    Check("disks: another one of the same model is another disk", See(D(90, 100, 0, "CD")).Count + See(D(90, 100, 0, "CD")).Count == 0);
    long lines = File.ReadLines(Path.Combine(place, "disks.csv")).Count();
    for (int i = 0; i < 500; i++)
    {
        See(D(90, 100, 0, "CD"));
    }
    Check("disks: nothing is written when nothing changes", File.ReadLines(Path.Combine(place, "disks.csv")).Count() == lines);
    trend = new DiskTrend(place);
    Check("disks: remembered at the next start", See(D(49, 100, 30)).Count == 0 && See(D(49, 100, 30)).Count == 0 && trend.Troubles is [{ From: 3, To: 30 }]);
    Check("disks: life and spare, only at the steps", See(D(21, 95, 30)).Count == 0 && See(D(21, 95, 30)) is [{ Code: "disk-spare" }] && See(D(20, 94, 30)).Count == 0 && See(D(20, 94, 30)) is [{ Code: "disk-life", To: 20 }]);

    // the pump
    var rescue = new Rescue();
    DateTime now = t0;
    SensorState F(string id, string name, double? v, SensorKind k = SensorKind.Fan, HardwareClass c = HardwareClass.Motherboard) => new() { Raw = new Reading(id, "X", c, name, k, "", v), Config = new SensorConfig { Low = name.Contains("Pump") ? 500 : null }, Value = v };
    RescueStep Go(double? pump, double cpu, double fan = 900, bool on = true, bool shut = false) => rescue.Look(new Snapshot([F("/lpc/n/0/fan/5", "Water Pump", pump), F("/lpc/n/0/fan/1", "CPU Fan", fan),
        F("/amdcpu/0/temperature/2", "Core (Tctl/Tdie)", cpu, SensorKind.Temperature, HardwareClass.Cpu)], now = now.AddSeconds(5), BlockState.Off, BlockState.Off, null, true) { Shut = shut }, on, 90);
    bool Never(Func<RescueStep> step) => Enumerable.Range(0, 20).All(_ => step() == RescueStep.None);
    Check("pump: never seen turning, nothing", Never(() => Go(0, 99)));
    Check("pump: turning and hot, nothing", Never(() => Go(4600, 99)));
    Check("pump: stopped and cool, nothing", Never(() => Go(0, 70)));
    Check("pump: every fan at zero is a chip that does not answer", Never(() => Go(0, 99, 0)) && Never(() => Go(0, 99, shut: true)));
    Check("pump: no reading, or turned off in the settings, nothing", Never(() => Go(null, 99)) && Never(() => Go(0, 99, on: false)));
    Check("pump: stopped and hot, after ten seconds", Go(0, 91) == RescueStep.None && Go(0, 92) == RescueStep.None && Go(0, 93) == RescueStep.Begin && rescue is { Counting: true, Pump: "Water Pump", Temperature: 93 });
    Check("pump: begins once, ends when it turns again", Go(0, 95) == RescueStep.None && Go(4600, 95) == RescueStep.End && Go(4600, 95) == RescueStep.None);
    Check("pump: a no lasts until it turns", Enumerable.Range(0, 3).Select(_ => Go(0, 95)).ToList()[^1] == RescueStep.Begin);
    rescue.Refuse();
    Check("pump: refused", !rescue.Counting && Never(() => Go(0, 99)) && Go(4600, 60) == RescueStep.None && Enumerable.Range(0, 3).Select(_ => Go(0, 95)).ToList()[^1] == RescueStep.Begin);
}

{
    // what the page says about the PC
    static Snapshot Now(IEnumerable<SensorState> sensors, int second, IEnumerable<DiskState>? disks = null) =>
        new(sensors.ToList(), new DateTime(2026, 12, 24, 12, 0, 0).AddSeconds(second), BlockState.Off, BlockState.Off, null, true) { Disks = (disks ?? []).ToList() };
    static SensorState One(string id, HardwareClass c, string name, SensorKind kind, string unit, double value, double? warning = null, string? drive = null) =>
        new() { Raw = new Reading(id, "X", c, name, kind, unit, value, drive), Config = new SensorConfig { Warning = warning }, Value = value };
    SensorState Cpu(double v, double? warning = null) => One("/c/t", HardwareClass.Cpu, "Core (Tctl/Tdie)", SensorKind.Temperature, "°C", v, warning);
    var watch = new HealthWatch();
    Check("health: good", watch.Look(Now([Cpu(60)], 0), [], null) is { State: HealthLevel.Good, Findings.Count: 0 });
    Check("health: a hot moment is not news", watch.Look(Now([Cpu(97)], 10), [], null).State == HealthLevel.Good && watch.Look(Now([Cpu(97)], 60), [], null).State == HealthLevel.Good);
    Check("health: a hot minute is", watch.Look(Now([Cpu(97)], 70), [], null) is { State: HealthLevel.Warning } h && h.Findings[0].Code == "cpu-hot");
    Check("health: cooled, it is over at once", watch.Look(Now([Cpu(80)], 72), [], null).State == HealthLevel.Good && watch.Look(Now([Cpu(97)], 74), [], null).State == HealthLevel.Good);
    var mine = new HealthWatch();
    mine.Look(Now([Cpu(97, 100)], 0), [], null);
    Check("health: the threshold of the user wins", mine.Look(Now([Cpu(97, 100)], 300), [], null).State == HealthLevel.Good);
    Check("health: an alarm of the program is one here", watch.Look(Now([Cpu(60)], 80), [new AlarmEvent(DateTime.Now, true, "/c/t", "CPU", SensorKind.Temperature, "°C", 91, 85, false)], null)
        is { State: HealthLevel.Alarm } a && a.Findings[0] is { Code: "too-high", Value: 60, Limit: 85 });
    SensorState[] Disk(double used, double total) => [One("/d/load/30", HardwareClass.Storage, "Used Space", SensorKind.Load, "%", used, null, "C:"), One("/d/data/32", HardwareClass.Storage, "Total Space", SensorKind.Other, "B", total, null, "C:")];
    Health Full(double used, double total) => watch.Look(Now(Disk(used, total), 90, [new DiskState("/d", "Disk", "C:", DiskHealth.Good, null)]), [], null);
    Check("health: full disks, by the room that is left", Full(93, 8e12).State == HealthLevel.Good && Full(93, 5e11) is { State: HealthLevel.Warning } f && f.Findings[0].Code == "disk-full" && Full(98, 5e11).State == HealthLevel.Alarm);
    Check("health: what got worse stays for a week", mine.Look(Now([Cpu(60)], 0), [], null, [new Trouble(new DateTime(2026, 12, 23), "disk-damage", "C: Disk", 0, 3), new Trouble(new DateTime(2026, 12, 22), "whea-pcie", "", Count: 4),
        new Trouble(new DateTime(2026, 12, 1), "whea-cpu", "", Count: 90)]) is { State: HealthLevel.Warning, Findings: [{ Code: "disk-worse", Name: "C: Disk" }, { Code: "hardware-errors", Value: 4 }] });
    Check("health: disks", watch.Look(Now([], 91, [new DiskState("/d", "Disk", null, DiskHealth.Bad, "x"), new DiskState("/e", "Disk", null, DiskHealth.Caution, "x")]), [], null)
        is { State: HealthLevel.Alarm } d && d.Findings[0].Code == "disk-bad" && d.Findings[1].Code == "disk-caution");
}

{
    // who may look
    System.Net.IPAddress Ip(string s) => System.Net.IPAddress.Parse(s);
    Check("web: private addresses in", new[] { "127.0.0.1", "::1", "10.9.44.43", "172.16.0.1", "172.31.255.1", "192.168.2.3", "::ffff:192.168.2.3", "fe80::1", "fd00::5" }.All(x => WebGate.IsNear(Ip(x), [])));
    Check("web: public addresses out", new[] { "8.8.8.8", "172.32.0.1", "172.15.0.1", "193.168.1.1", "11.0.0.1", "::ffff:8.8.8.8", "2a01:e11:1::5" }.All(x => !WebGate.IsNear(Ip(x), [])));
    Check("web: neighbours with public IPv6 in", WebGate.IsNear(Ip("2a01:e11:1:2::5"), [Ip("2a01:e11:1:2::9")]) && !WebGate.IsNear(Ip("2a01:e11:1:3::5"), [Ip("2a01:e11:1:2::9")]));
    Check("web: names", new[] { "deathcoding:8085", "192.168.2.3:8085", "[fe80::1]:8085", "localhost", "pc.lan", "pc.fritz.home.arpa", "PC1.questura.example:8085", "x.ufficio.it" }.All(x => WebGate.IsOurs(x, "pc1", "ufficio.it"))
        && new[] { "evil.example:8085", "192.168.2.3.evil.example", "", null, "lan.evil.example" }.All(x => !WebGate.IsOurs(x, "pc1", "ufficio.it")));
    string kept = WebGate.Keep("così:è");
    static string Basic(string pair) => "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(pair));
    var gate = new WebGate();
    Check("web: the password is not written", !kept.Contains("così") && WebGate.Fits("così:è", kept) && !WebGate.Fits("cosi:è", kept) && !WebGate.Fits("x", "broken"));
    Check("web: password", gate.Ask(null, null, Ip("10.0.0.1")) == 200 && gate.Ask(kept, null, Ip("10.0.0.1")) == 401 && gate.Ask(kept, Basic("any:così:è"), Ip("10.0.0.1")) == 200
        && gate.Ask(kept, "Basic ???", Ip("10.0.0.1")) == 401 && gate.Ask(WebGate.Keep("new"), Basic("any:così:è"), Ip("10.0.0.1")) == 401);
    for (int i = 0; i < 10; i++)
    {
        gate.Ask(kept, Basic("a:" + i), Ip("10.0.0.7"));
    }
    Check("web: ten wrong ones shut the door to that address only", gate.Ask(kept, Basic("a:x"), Ip("10.0.0.7")) == 429 && gate.Ask(kept, Basic("a:x"), Ip("10.0.0.8")) == 401);

    // the server itself
    string place = Path.Combine(folder, "web");
    Directory.CreateDirectory(place);
    using var engine = new Engine(new DemoSource(), new Settings { Web = true, WebPort = 18085 }, Path.Combine(place, "s.json"));
    var history = new HistoryStore(place);
    using var web = new WebMonitor(engine, history, () => [], "1.2.3");
    web.Follow();
    Check("web: it listens", web.Running && web.Problem == null);
    using var http = new HttpClient { BaseAddress = new Uri("http://localhost:18085/") };
    using HttpResponseMessage page = http.GetAsync("").Result;
    Check("web: page", (int)page.StatusCode == 200 && page.Content.ReadAsStringAsync().Result.Contains("Sensor Plus") && page.Headers.GetValues("Content-Security-Policy").Single().Contains("sha256-"));
    System.Text.Json.JsonElement Get(string path) => System.Text.Json.JsonDocument.Parse(http.GetStringAsync(path).Result).RootElement;
    Check("web: before the first reading", Get("api/health").GetProperty("state").GetString() == "starting");
    Snapshot last = engine.Tick();
    history.Add(last.Sensors, DateTime.Now, 30);
    history.Flush(30);
    System.Text.Json.JsonElement now = Get("api/health");
    Check("web: health", now.GetProperty("state").GetString() == "warning" && now.GetProperty("cpu").GetProperty("temperature").GetDouble() is > 40 and < 65
        && now.GetProperty("disks").GetArrayLength() == 6 && now.GetProperty("findings")[0].GetProperty("code").GetString() == "disk-caution" && now.GetProperty("version").GetString() == "1.2.3");
    Check("web: sensors and history", Get("api/sensors").GetProperty("sensors").GetArrayLength() > 50 && Get("api/history?hours=24").GetProperty("series").GetProperty("cpu").GetArrayLength() == 1
        && Get("api/history?hours=9999999").GetProperty("hours").GetInt32() == 3);
    // as on a real PC: an alarm cut short by turning the PC off, and one that ended
    AlarmEvent Pump(int minutes, bool begins, string id, double value) => new(DateTime.Now.AddMinutes(-minutes), begins, id, "Pump", SensorKind.Fan, "RPM", value, 500, true);
    string fan = last.Sensors.First(s => s.Raw.Kind == SensorKind.Fan && s.Value > 0).Raw.Id;
    history.Write(Pump(60 * 24 * 9, true, fan, 0));
    history.Write(Pump(90, true, fan, 0));
    history.Write(Pump(50, true, "/other", 0));
    history.Write(Pump(40, false, "/other", 900));
    System.Text.Json.JsonElement past = Get("api/health").GetProperty("alarms");
    Check("web: old alarms are told as over, with what is read now", past.GetArrayLength() == 2 && past.EnumerateArray().All(a => !a.GetProperty("active").GetBoolean())
        && past[0].TryGetProperty("ended", out _) && !past[1].TryGetProperty("ended", out _) && past[1].GetProperty("now").GetDouble() > 0);
    Check("web: nothing else, and nothing to change", (int)http.GetAsync("../settings.json").Result.StatusCode == 404 && (int)http.PostAsync("api/health", new StringContent("x")).Result.StatusCode == 405);
    using var stranger = new HttpRequestMessage(HttpMethod.Get, "api/health");
    stranger.Headers.Host = "evil.example";
    int answer;
    try
    {
        answer = (int)http.Send(stranger).StatusCode;
    }
    catch (HttpRequestException)
    {
        answer = 403;
    }
    Check("web: a page of the internet cannot read it", answer == 403);
    engine.Change(s => s.WebPassword = WebGate.Keep("p"));
    Check("web: asks for the password", (int)http.GetAsync("api/health").Result.StatusCode == 401);
    http.DefaultRequestHeaders.Add("Authorization", Basic("x:p"));
    Check("web: and takes it", (int)http.GetAsync("api/health").Result.StatusCode == 200);
    engine.Change(s => s.WebPort = 18086);
    web.Follow();
    Check("web: moves to another port", (int)http.GetAsync("http://localhost:18086/api/health").Result.StatusCode == 200);
    using (var taken = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Any, 18087))
    {
        taken.Server.ExclusiveAddressUse = true;
        taken.Start();
        engine.Change(s => s.WebPort = 18087);
        web.Follow();
        Check("web: a port in use is said", !web.Running && web.Problem != null);
    }
    engine.Change(s => s.Web = false);
    web.Follow();
    bool silent = false;
    try
    {
        http.GetAsync("http://localhost:18086/").Wait();
    }
    catch (AggregateException)
    {
        silent = true;
    }
    Check("web: turned off, nobody answers", silent && web.Problem == null);
}

{
    // all the PCs together: this one and others, that here are more servers of the same PC
    Check("pcs: addresses", OtherPcs.Clean("portatile") == "portatile:8085" && OtherPcs.Clean(" http://192.168.2.9:9000/pcs ") == "192.168.2.9:9000" && OtherPcs.Clean("10.0.0.4") == "10.0.0.4:8085"
        && new[] { "", "8.8.8.8", "https://pc", "a b", "http://user:x@pc", "file:///etc" }.All(x => OtherPcs.Clean(x) == null));
    Check("pcs: a password comes back as it was, and is not in the clear", Sealed.Close("così:è") is { } shut && !shut.Contains("così") && Sealed.Open(shut) == "così:è" && Sealed.Open("???") == null && Sealed.Open(null) == null);

    WebMonitor Server(int port, string name, string? password, List<OtherPc> others)
    {
        string place = Path.Combine(folder, "pc" + port);
        Directory.CreateDirectory(place);
        var e = new Engine(new DemoSource(), new Settings { Web = true, WebPort = port, WebPassword = password == null ? null : WebGate.Keep(password), WebPcs = others }, Path.Combine(place, "s.json"));
        var w = new WebMonitor(e, new HistoryStore(place), () => [], "1.2.3") { Pc = name };
        w.Follow();
        e.Tick();
        return w;
    }
    var stranger = new System.Net.HttpListener();
    stranger.Prefixes.Add("http://+:18193/");
    stranger.Start();
    _ = Task.Run(async () =>
    {
        while (true)
        {
            System.Net.HttpListenerContext c = await stranger.GetContextAsync();
            c.Response.OutputStream.Write("<html>router</html>"u8);
            c.Response.Close();
        }
    });
    using WebMonitor second = Server(18191, "SECOND", null, []);
    using WebMonitor locked = Server(18192, "LOCKED", "pw", []);
    using WebMonitor home = Server(18190, "HOME", null,
    [
        new OtherPc { Address = "127.0.0.1:18191" },
        new OtherPc { Address = "127.0.0.1:18192", Password = Sealed.Close("pw") },
        new OtherPc { Address = "127.0.0.1:18192", Password = Sealed.Close("old"), Name = "WRONG" },
        new OtherPc { Address = "127.0.0.1:18193" },
        new OtherPc { Address = "127.0.0.1:18199", Name = "OFF.invalid" },
        new OtherPc { Address = "127.0.0.1:18191", Name = "ANOTHER.invalid" },
    ]);
    using var http = new HttpClient { BaseAddress = new Uri("http://localhost:18190/") };
    System.Text.Json.JsonElement[] all = System.Text.Json.JsonDocument.Parse(http.GetStringAsync("api/pcs").Result).RootElement.GetProperty("pcs").EnumerateArray().ToArray();
    string Of(int i, string what) => all[i].TryGetProperty(what, out System.Text.Json.JsonElement v) ? v.ToString() : "";
    Check("pcs: this one first", all.Length == 7 && Of(0, "name") == "HOME" && Of(0, "link") == "/" && all[0].GetProperty("health").GetProperty("state").GetString() == "warning");
    Check("pcs: another, with its name, its state and its page", Of(1, "name") == "SECOND" && Of(1, "answer") == "ok" && Of(1, "link") == "http://127.0.0.1:18191/"
        && all[1].GetProperty("health").GetProperty("cpu").GetProperty("temperature").GetDouble() > 30 && all[1].GetProperty("health").GetProperty("findings")[0].GetProperty("code").GetString() == "disk-caution");
    Check("pcs: with its password", Of(2, "answer") == "ok" && Of(2, "name") == "LOCKED");
    Check("pcs: a wrong password is told", Of(3, "answer") == "password");
    Check("pcs: something else that answers", Of(4, "answer") == "stranger");
    Check("pcs: one turned off", Of(5, "answer") == "lost" && Of(5, "health") == "" && Of(5, "link") == "");
    Check("pcs: another PC that took the address is not taken for it", Of(6, "answer") == "lost" && Of(6, "health") == "");
    Check("pcs: no password goes out in the answer", !all.Any(a => a.ToString().Contains("assword\":")));
    Check("pcs: page, and the link from the page of the PC", http.GetStringAsync("pcs").Result is { } text && text.Contains("api/pcs") && !text.Contains("/*common")
        && System.Text.Json.JsonDocument.Parse(http.GetStringAsync("api/health").Result).RootElement.GetProperty("otherPcs").GetInt32() == 6);
    IReadOnlyList<PcState> found = home.Others.Search([System.Net.IPAddress.Loopback], 18192).Result;
    Check("pcs: found by knocking, also when it wants a password", found.Count == 1 && found[0].Answer == PcAnswer.Password && found[0].Address == "127.0.0.1:18192");
    Check("pcs: nobody found where nobody is", home.Others.Search([System.Net.IPAddress.Loopback], 18198).Result.Count == 0);
    stranger.Stop();
}

{
    // when the PC was turned on: the lines of Windows, newest first
    static string Boot(string time) => $"<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><Provider Name='Microsoft-Windows-Kernel-Boot'/><EventID>27</EventID><TimeCreated SystemTime='{time}'/></System><EventData><Data Name='BootType'>1</Data></EventData></Event>";
    static string Clock(string old, string now) => $"<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><Provider Name='Microsoft-Windows-Kernel-General'/><EventID>1</EventID><TimeCreated SystemTime='{now}'/></System><EventData><Data Name='NewTime'>{now}</Data><Data Name='OldTime'>{old}</Data></EventData></Event>";
    DateTime Utc(int h, int m) => new(2026, 12, 24, h, m, 0, DateTimeKind.Utc);
    Check("on since: the newest start", PowerOn.Last([Boot("2026-12-24T07:25:00.1234567Z"), Boot("2026-12-18T05:00:00Z")]) is { Hour: 7, Minute: 25, Kind: DateTimeKind.Utc });
    Check("on since: woken with the clock of the evening before, put right after", PowerOn.Last([Clock("2026-12-24T05:33:10Z", "2026-12-24T07:25:00Z"), Boot("2026-12-24T05:33:05Z")]) == Utc(7, 25));
    Check("on since: a small correction of the clock is not a start", PowerOn.Last([Clock("2026-12-24T09:00:00Z", "2026-12-24T09:00:01Z"), "broken", Boot("2026-12-24T07:25:00Z")]) == Utc(7, 25));
    if (OperatingSystem.IsWindows())
    {
        DateTime? on = PowerOn.Written();
        Console.WriteLine($"      turned on {on:u}, counter of Windows {DateTime.UtcNow.AddMilliseconds(-Environment.TickCount64):u}");
        Check("on since: Windows wrote it", on != null && PowerOn.Since() > TimeSpan.Zero);
    }
    Check("on since: nothing written", PowerOn.Last([]) == null && PowerOn.Pick(null, Utc(9, 0), TimeSpan.FromHours(3)) == TimeSpan.FromHours(3));
    Check("on since: fast startup, a line too old, a line of tomorrow", PowerOn.Pick(Utc(7, 0), Utc(9, 0), TimeSpan.FromDays(6)) == TimeSpan.FromHours(2)
        && PowerOn.Pick(Utc(1, 0), Utc(9, 0), TimeSpan.FromHours(2)) == TimeSpan.FromHours(2) && PowerOn.Pick(Utc(11, 0), Utc(9, 0), TimeSpan.FromHours(2)) == TimeSpan.FromHours(2));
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

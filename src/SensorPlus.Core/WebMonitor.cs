using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SensorPlus.Core;

/// <summary>
/// The health of the PC for a browser of the same network: a page at "/", and the same data for programs at "/api/health",
/// "/api/sensors" and "/api/history?hours=3|24|168". "/pcs" and "/api/pcs" put this PC and the others of the list together. It only answers questions: nothing can be changed from there. It works from the
/// last reading made for the program, so looking at the page costs the PC no reading of its own.
/// </summary>
public sealed class WebMonitor : IDisposable
{
    public const int DefaultPort = 8085;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase), new Short() },
    };

    /// <summary>Two decimals: the rest is noise.</summary>
    private sealed class Short : JsonConverter<double>
    {
        public override double Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => reader.GetDouble();

        public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options)
        {
            if (double.IsFinite(value))
            {
                writer.WriteNumberValue(Math.Round(value, 2));
            }
            else
            {
                writer.WriteNullValue();
            }
        }
    }

    private static readonly int[] Spans = [3, 24, 168];

    private readonly Engine _engine;
    private readonly HistoryStore _history;
    private readonly Func<IReadOnlyList<AlarmEvent>> _alarms;
    private readonly string _version;
    private readonly HealthWatch _watch = new();
    private readonly WebGate _gate = new();
    private readonly SemaphoreSlim _busy = new(8);
    private readonly object _lock = new();
    private readonly object _past = new();
    private readonly Dictionary<int, (long Minute, byte[] Body)> _read = [];
    private readonly (byte[] Body, string Policy) _page = Page("monitor.html");
    private readonly (byte[] Body, string Policy) _pcsPage = Page("pcs.html");
    private readonly OtherPcs _others;
    private HttpListener? _listener;
    private int _port;
    private volatile Told? _told;
    private IReadOnlyList<IPAddress> _own = [];
    private long _ownAt;

    private sealed record Told(Snapshot Snapshot, Health Health);

    /// <summary>Changed by the preview tool only.</summary>
    public string Pc { get; init; } = Environment.MachineName;
    public string Windows { get; init; } = Name();
    /// <summary>What got worse in the last month.</summary>
    public Func<IReadOnlyList<Trouble>> Troubles { get; init; } = () => [];

    public Func<HealthMemory?> Memory { get; init; } = HealthWatch.Memory;
    public Func<TimeSpan> On { get; init; } = PowerOn.Since;

    // Windows 11 still calls itself 10
    private static string Name() => OperatingSystem.IsWindows()
        ? (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) ? "Windows 11" : "Windows 10") + ", " + Environment.OSVersion.Version.Build.ToString(CultureInfo.InvariantCulture)
        : System.Runtime.InteropServices.RuntimeInformation.OSDescription;

    /// <summary>Why it does not answer, when it should.</summary>
    public string? Problem { get; private set; }

    public bool Running => _listener != null;

    /// <summary>When somebody last looked, and from where.</summary>
    public (DateTime Time, string From)? Visited { get; private set; }

    public WebMonitor(Engine engine, HistoryStore history, Func<IReadOnlyList<AlarmEvent>> alarms, string version)
    {
        (_engine, _history, _alarms, _version) = (engine, history, alarms, version);
        _others = new OtherPcs(() => engine.Ask(s => s.WebPcs.Select(p => new OtherPc { Address = p.Address, Name = p.Name, Password = p.Password }).ToList()));
    }

    /// <summary>The other PCs, for the settings too.</summary>
    public OtherPcs Others => _others;

    private static string Text(string name)
    {
        using Stream s = typeof(WebMonitor).Assembly.GetManifestResourceStream(name)!;
        using var r = new StreamReader(s, Encoding.UTF8);
        return r.ReadToEnd().ReplaceLineEndings("\n");
    }

    /// <summary>A page with what the pages share put inside, and the rule that lets run only its own script.</summary>
    private static (byte[], string) Page(string name)
    {
        string page = Text(name).Replace("/*common.css*/", Text("common.css"), StringComparison.Ordinal).Replace("/*common.js*/", Text("common.js"), StringComparison.Ordinal);
        int from = page.IndexOf("<script>", StringComparison.Ordinal) + 8;
        string script = page[from..page.IndexOf("</script>", StringComparison.Ordinal)];
        return (Encoding.UTF8.GetBytes(page), "default-src 'none'; connect-src 'self'; img-src data:; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'; script-src 'sha256-"
            + Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(script))) + "'");
    }

    /// <summary>At the start, and when the settings change. Not from the UI thread.</summary>
    public void Follow()
    {
        lock (_lock)
        {
            (bool on, int port) = _engine.Ask(s => (s.Web, s.WebPort));
            if (on && _listener != null && _port == port)
            {
                return;
            }
            Stop();
            Problem = null;
            if (!on)
            {
                return;
            }
            try
            {
                var l = new HttpListener { IgnoreWriteExceptions = true, AuthenticationSchemes = AuthenticationSchemes.Anonymous };
                l.Prefixes.Add($"http://+:{port}/");
                l.Start();
                (_listener, _port) = (l, port);
            }
            catch (Exception e) when (e is HttpListenerException or PlatformNotSupportedException)
            {
                Problem = e.Message;
                return;
            }
            _engine.Updated += Look;
            _ = Serve(_listener);
        }
    }

    private void Stop()
    {
        if (_listener == null)
        {
            return;
        }
        _engine.Updated -= Look;
        _listener.Close();
        (_listener, _told) = (null, null);
    }

    private void Look(Snapshot s) => _told = new Told(s, _watch.Look(s, _alarms(), Memory(), Troubles()));

    private async Task Serve(HttpListener l)
    {
        while (l.IsListening)
        {
            HttpListenerContext c;
            try
            {
                c = await l.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                if (!l.IsListening)
                {
                    return;
                }
                await Task.Delay(200).ConfigureAwait(false);
                continue;
            }
            await _busy.WaitAsync().ConfigureAwait(false);
            _ = Task.Run(() =>
            {
                try
                {
                    Answer(c);
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    // the browser left, or a file could not be read: the program goes on
                    try
                    {
                        c.Response.Abort();
                    }
                    catch (Exception x) when (x is ObjectDisposedException or HttpListenerException or InvalidOperationException)
                    {
                        // already gone
                    }
                }
                finally
                {
                    _busy.Release();
                }
            });
        }
    }

    private void Answer(HttpListenerContext c)
    {
        HttpListenerRequest q = c.Request;
        IPAddress from = q.RemoteEndPoint.Address;
        if (!Near(from) || !WebGate.IsOurs(q.Headers["Host"], Environment.MachineName, Domain()))
        {
            Send(c, 403, "text/plain; charset=utf-8", "Only for the private network."u8.ToArray());
            return;
        }
        if (q.HttpMethod is not ("GET" or "HEAD"))
        {
            c.Response.AddHeader("Allow", "GET, HEAD");
            Send(c, 405, "text/plain; charset=utf-8", "Read only."u8.ToArray());
            return;
        }
        int gate = _gate.Ask(_engine.Ask(s => s.WebPassword), q.Headers["Authorization"], from);
        if (gate != 200)
        {
            if (gate == 401)
            {
                c.Response.AddHeader("WWW-Authenticate", "Basic realm=\"Sensor Plus\", charset=\"UTF-8\"");
            }
            Send(c, gate, "text/plain; charset=utf-8", gate == 401 ? "Password needed."u8.ToArray() : "Too many wrong passwords: wait five minutes."u8.ToArray());
            return;
        }
        Visited = (DateTime.Now, (from.IsIPv4MappedToIPv6 ? from.MapToIPv4() : from).ToString());
        switch (q.Url?.AbsolutePath)
        {
            case "/":
                Send(c, _page);
                break;
            case "/pcs":
                Send(c, _pcsPage);
                break;
            case "/api/pcs":
                Send(c, 200, Data, Pcs());
                break;
            case "/api/health":
                Send(c, 200, Data, Health());
                break;
            case "/api/sensors":
                Send(c, 200, Data, Sensors());
                break;
            case "/api/history":
                int hours = int.TryParse(q.QueryString["hours"], NumberStyles.None, CultureInfo.InvariantCulture, out int h) && Spans.Contains(h) ? h : Spans[0];
                Send(c, 200, Data, History(hours));
                break;
            default:
                Send(c, 404, "text/plain; charset=utf-8", "Not found."u8.ToArray());
                break;
        }
    }

    private const string Data = "application/json; charset=utf-8";

    private static void Send(HttpListenerContext c, (byte[] Body, string Policy) page)
    {
        c.Response.AddHeader("Content-Security-Policy", page.Policy);
        Send(c, 200, "text/html; charset=utf-8", page.Body);
    }

    private static void Send(HttpListenerContext c, int status, string type, byte[] body)
    {
        HttpListenerResponse r = c.Response;
        r.StatusCode = status;
        r.ContentType = type;
        r.AddHeader("Cache-Control", "no-store");
        r.AddHeader("X-Content-Type-Options", "nosniff");
        r.AddHeader("Referrer-Policy", "no-referrer");
        r.ContentLength64 = body.Length;
        if (c.Request.HttpMethod != "HEAD")
        {
            r.OutputStream.Write(body);
        }
        r.Close();
    }

    private bool Near(IPAddress a)
    {
        long now = Environment.TickCount64;
        if (_ownAt == 0 || now - _ownAt > 60_000)
        {
            (_own, _ownAt) = (WebGate.Own(), now);
        }
        return WebGate.IsNear(a, _own);
    }

    private static string? Domain()
    {
        try
        {
            return IPGlobalProperties.GetIPGlobalProperties().DomainName;
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }

    /// <summary>Older than this, the numbers are not about now any more.</summary>
    private static double Late(Snapshot s) => Math.Max(30, s.Pause * 4);

    /// <summary>State: "starting" until the first reading.</summary>
    private static (string State, IReadOnlyList<Finding> Findings, double Age) Judge(Told? t)
    {
        if (t == null)
        {
            return ("starting", [], 0);
        }
        double age = Math.Max(0, (DateTime.Now - t.Snapshot.Time).TotalSeconds);
        return age > Late(t.Snapshot) ? ("alarm", [new Finding("no-readings", HealthLevel.Alarm, "Sensor Plus", Math.Round(age), "s"), .. t.Health.Findings], age)
            : (t.Health.State.ToString().ToLowerInvariant(), t.Health.Findings, age);
    }

    /// <summary>This PC first, then the others in the order of the list.</summary>
    private byte[] Pcs()
    {
        IReadOnlyList<PcState> others = _others.Ask().GetAwaiter().GetResult();
        Told? t = _told;
        (string state, IReadOnlyList<Finding> findings, _) = Judge(t);
        var own = new PcState("", Pc, PcAnswer.Ok, new PcHealth
        {
            App = "Sensor Plus",
            Version = _version,
            Pc = Pc,
            Windows = Windows,
            State = state,
            UptimeSeconds = (long)On().TotalSeconds,
            Playing = t?.Snapshot.Playing ?? false,
            Findings = findings,
            Cpu = t?.Health.Cpu,
            Gpu = t?.Health.Gpu,
            Memory = t?.Health.Memory,
        }, "/", DateTimeOffset.Now);
        return JsonSerializer.SerializeToUtf8Bytes(new { Time = DateTimeOffset.Now, Pcs = others.Prepend(own) }, Json);
    }

    private byte[] Health()
    {
        Told? t = _told;
        (string state, IReadOnlyList<Finding> findings, double age) = Judge(t);
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            App = "Sensor Plus",
            Version = _version,
            Pc,
            Windows,
            Time = DateTimeOffset.Now,
            UptimeSeconds = (long)On().TotalSeconds,
            State = state,
            ReadingAgeSeconds = Math.Round(age, 1),
            Playing = t?.Snapshot.Playing ?? false,
            Findings = findings,
            OtherPcs = _engine.Ask(s => s.WebPcs.Count),
            t?.Health.Cpu,
            t?.Health.Gpu,
            t?.Health.Memory,
            t?.Health.Temperatures,
            t?.Health.Fans,
            t?.Health.Disks,
            Alarms = Past(t?.Snapshot),
        }, Json);
    }

    /// <summary>
    /// The alarms of the last week, newest first, each with its end. One can have no end written, when the program was closed or the PC
    /// turned off meanwhile: whether it is still there is asked to the program, not to the file. Now: what the
    /// sensor says at this moment, when it is within its limits.
    /// </summary>
    private object Past(Snapshot? s)
    {
        try
        {
            HashSet<string> active = _alarms().Select(a => a.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var ends = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            var list = new List<object>();
            foreach (AlarmEvent a in _history.Alarms(60).Where(a => a.Time > DateTime.Now.AddDays(-7)))
            {
                if (!a.Begins)
                {
                    ends[a.Id] = a.Time;
                    continue;
                }
                bool ended = ends.Remove(a.Id, out DateTime end);
                // only the newest one of a sensor can still be there
                bool still = active.Remove(a.Id) && !ended;
                list.Add(new
                {
                    Time = new DateTimeOffset(a.Time),
                    Ended = ended ? new DateTimeOffset(end) : (DateTimeOffset?)null,
                    Active = still,
                    a.Name,
                    a.Value,
                    a.Unit,
                    a.Limit,
                    a.TooLow,
                    Now = s?.Sensors.FirstOrDefault(x => x.Raw.Id == a.Id && x.Alarm != AlarmState.Alarm)?.Value,
                });
            }
            return list.Take(8);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<object>();
        }
    }

    private byte[] Sensors() => JsonSerializer.SerializeToUtf8Bytes(new
    {
        Pc,
        Time = _told?.Snapshot.Time is { } time ? new DateTimeOffset(time) : (DateTimeOffset?)null,
        Sensors = (_told?.Snapshot.Sensors ?? []).Where(s => !s.Config.Hidden).Select(s => new
        {
            s.Raw.Id,
            s.Name,
            s.Raw.Hardware,
            Part = s.Raw.Class,
            s.Raw.Kind,
            s.Raw.Unit,
            s.Value,
            s.Min,
            s.Max,
            State = s.Alarm,
        }),
    }, Json);

    /// <summary>Read again from the files once a minute at most, however many people look.</summary>
    private byte[] History(int hours)
    {
        DateTime now = DateTime.Now;
        long minute = now.Ticks / TimeSpan.TicksPerMinute;
        lock (_past)
        {
            if (_read.TryGetValue(hours, out (long Minute, byte[] Body) known) && known.Minute == minute)
            {
                return known.Body;
            }
            BoardSensors main = BoardSensors.For(_told?.Snapshot.Sensors ?? []);
            var wanted = new (string Key, string? Id)[] { ("cpu", main.CpuTemperature), ("gpu", main.GpuTemperature), ("cpuLoad", main.CpuLoad), ("gpuLoad", main.GpuLoad) };
            Dictionary<string, List<HistoryPoint>> data = _history.Read(wanted.Where(w => w.Id != null).Select(w => w.Id!).Distinct().ToList(), now.AddHours(-hours), now, 240);
            byte[] body = JsonSerializer.SerializeToUtf8Bytes(new
            {
                Hours = hours,
                From = new DateTimeOffset(now.AddHours(-hours)).ToUnixTimeSeconds(),
                To = new DateTimeOffset(now).ToUnixTimeSeconds(),
                // seconds since 1970, average, highest
                Series = wanted.Where(w => w.Id != null).ToDictionary(w => w.Key, w => data[w.Id!].Select(p =>
                    new[] { new DateTimeOffset(p.Time).ToUnixTimeSeconds(), Math.Round(p.Average, 1), Math.Round(p.Max, 1) })),
            }, Json);
            if (_told != null)
            {
                _read[hours] = (minute, body);
            }
            return body;
        }
    }

    /// <summary>Where to look, the name of the PC first.</summary>
    public static IReadOnlyList<string> Addresses(int port) => WebGate.Own().Where(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
            && WebGate.IsNear(a, []) && a.GetAddressBytes()[0] != 169)
        .Select(a => a.ToString()).Prepend(Environment.MachineName.ToLowerInvariant()).Select(n => $"http://{n}:{port}/").ToList();

    public void Dispose()
    {
        lock (_lock)
        {
            Stop();
        }
        _others.Dispose();
    }
}

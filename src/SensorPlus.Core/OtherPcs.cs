using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SensorPlus.Core;

/// <summary>Another PC with Sensor Plus and its web page on. Address: "name:port" or "number:port". Password: closed by <see cref="Sealed"/>.</summary>
public sealed class OtherPc
{
    public string Address { get; set; } = "";
    public string? Name { get; set; }
    public string? Password { get; set; }
}

/// <summary>What a PC says of itself at /api/health: only the part the page of all the PCs shows.</summary>
public sealed record PcHealth
{
    public string? App { get; init; }
    public string? Version { get; init; }
    public string? Pc { get; init; }
    public string? Windows { get; init; }
    public string? State { get; init; }
    public long UptimeSeconds { get; init; }
    public bool Playing { get; init; }
    public IReadOnlyList<Finding>? Findings { get; init; }
    public HealthPart? Cpu { get; init; }
    public HealthPart? Gpu { get; init; }
    public HealthMemory? Memory { get; init; }
}

public enum PcAnswer
{
    Ok,

    /// <summary>Turned off, out of the network, or without Sensor Plus.</summary>
    Lost,

    /// <summary>It wants a password, or another one.</summary>
    Password,

    /// <summary>Something answers there, and it is not Sensor Plus.</summary>
    Stranger,
}

/// <summary>Seen: when it last answered. Link: its page, by number, because phones often do not find a PC by name.</summary>
public sealed record PcState(string Address, string Name, PcAnswer Answer, PcHealth? Health, string? Link, DateTimeOffset? Seen);

/// <summary>Asks the other PCs how they are. Only when somebody looks: with the page closed nothing leaves this PC.</summary>
public sealed class OtherPcs : IDisposable
{
    public const int Most = 50;
    private const string App = "Sensor Plus";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(2.5);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly HttpClient _http = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(2),
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
    })
    {
        Timeout = Patience,
        MaxResponseContentBufferSize = 512 * 1024,
    };

    private readonly Func<IReadOnlyList<OtherPc>> _list;
    private readonly object _lock = new();
    private readonly Dictionary<string, DateTimeOffset> _seen = new(StringComparer.OrdinalIgnoreCase);
    private Task<IReadOnlyList<PcState>>? _last;
    private long _lastAt;

    public OtherPcs(Func<IReadOnlyList<OtherPc>> list) => _list = list;

    /// <summary>"pc", "pc:9000", "http://pc:9000/": all become "pc:port". Null: not an address of a private network.</summary>
    public static string? Clean(string text)
    {
        text = text.Trim();
        if (!text.Contains("://", StringComparison.Ordinal))
        {
            text = "http://" + text;
        }
        if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? u) || u.Scheme != "http" || u.Host.Length == 0 || u.UserInfo.Length > 0
            || u.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4)
            || (IPAddress.TryParse(u.Host, out IPAddress? a) && !WebGate.IsNear(a, [])))
        {
            return null;
        }
        // 80 is what is left out of an address, and nobody keeps Sensor Plus there
        return u.Host + ":" + (u.Port == 80 ? WebMonitor.DefaultPort : u.Port).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>All of them, together. Many pages open still make one question every few seconds.</summary>
    public Task<IReadOnlyList<PcState>> Ask()
    {
        lock (_lock)
        {
            if (_last == null || (_last.IsCompleted && Environment.TickCount64 - _lastAt > Fresh.TotalMilliseconds))
            {
                (_last, _lastAt) = (All(), Environment.TickCount64);
            }
            return _last;
        }
    }

    /// <summary>The list changed.</summary>
    public void Forget()
    {
        lock (_lock)
        {
            _last = null;
        }
    }

    private async Task<IReadOnlyList<PcState>> All()
    {
        PcState[] all = await Task.WhenAll(_list().Take(Most).Select(One)).ConfigureAwait(false);
        lock (_lock)
        {
            _lastAt = Environment.TickCount64;
        }
        return all;
    }

    public async Task<PcState> One(OtherPc pc)
    {
        PcState found = await Try(pc, pc.Address).ConfigureAwait(false);
        // numbers change: when another PC took this one, or nobody has it, the name is tried
        if (pc.Name is { Length: > 0 } name && (found.Answer is PcAnswer.Lost or PcAnswer.Stranger || (found.Health?.Pc is { } told && !Same(told, name)))
            && Clean(name + ":" + pc.Address.Split(':')[^1]) is { } byName && !Same(byName, pc.Address))
        {
            PcState again = await Try(pc, byName).ConfigureAwait(false);
            found = again.Answer != PcAnswer.Lost ? again : found.Answer == PcAnswer.Ok ? found with { Answer = PcAnswer.Lost, Health = null, Link = null } : found;
        }
        lock (_lock)
        {
            if (found.Answer == PcAnswer.Ok)
            {
                _seen[pc.Address] = DateTimeOffset.Now;
            }
            return found with { Name = pc.Name ?? found.Health?.Pc ?? pc.Address, Seen = _seen.TryGetValue(pc.Address, out DateTimeOffset t) ? t : null };
        }
    }

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    private async Task<PcState> Try(OtherPc pc, string address)
    {
        var lost = new PcState(pc.Address, "", PcAnswer.Lost, null, null, null);
        string[] parts = address.Split(':');
        using var stop = new CancellationTokenSource(Patience);
        try
        {
            IPAddress[] numbers = IPAddress.TryParse(parts[0], out IPAddress? number) ? [number]
                : await Dns.GetHostAddressesAsync(parts[0], AddressFamily.InterNetwork, stop.Token).ConfigureAwait(false);
            // a name can lead anywhere: outside the private network nothing is asked, and no password is sent
            if (numbers.FirstOrDefault(n => WebGate.IsNear(n, [])) is not { } at)
            {
                return lost;
            }
            string link = $"http://{at}:{parts[^1]}/";
            using var q = new HttpRequestMessage(HttpMethod.Get, link + "api/health");
            if (Sealed.Open(pc.Password) is { } password)
            {
                q.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("sensor-plus:" + password)));
            }
            using HttpResponseMessage r = await _http.SendAsync(q, stop.Token).ConfigureAwait(false);
            if (r.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests)
            {
                bool ours = r.StatusCode == HttpStatusCode.TooManyRequests || r.Headers.WwwAuthenticate.Any(w => w.Parameter?.Contains(App, StringComparison.Ordinal) == true);
                return lost with { Answer = ours ? PcAnswer.Password : PcAnswer.Stranger, Link = ours ? link : null };
            }
            PcHealth? h = r.IsSuccessStatusCode
                ? JsonSerializer.Deserialize<PcHealth>(await r.Content.ReadAsByteArrayAsync(stop.Token).ConfigureAwait(false), Json) : null;
            return h?.App == App && h.State is "good" or "warning" or "alarm" or "starting"
                ? lost with { Answer = PcAnswer.Ok, Health = h, Link = link }
                : lost with { Answer = PcAnswer.Stranger };
        }
        catch (JsonException)
        {
            return lost with { Answer = PcAnswer.Stranger };
        }
        catch (Exception e) when (e is HttpRequestException or SocketException or OperationCanceledException or IOException or ArgumentException)
        {
            return lost;
        }
    }

    /// <summary>
    /// Knocks at the port of Sensor Plus on the neighbours of this PC: the 254 numbers around its own, on the networks that have a way out
    /// (not those made by virtual machines). Only when the user asks for it.
    /// </summary>
    public Task<IReadOnlyList<PcState>> Search(int port) => Search(Neighbours(), port);

    public async Task<IReadOnlyList<PcState>> Search(IReadOnlyList<IPAddress> where, int port)
    {
        using var few = new SemaphoreSlim(48);
        PcState?[] found = await Task.WhenAll(where.SelectMany(a => new[] { port, WebMonitor.DefaultPort }.Distinct().Select(p => (a, p))).Select(async x =>
        {
            await few.WaitAsync().ConfigureAwait(false);
            try
            {
                using var knock = new TcpClient(AddressFamily.InterNetwork);
                using var stop = new CancellationTokenSource(700);
                await knock.ConnectAsync(x.a, x.p, stop.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is SocketException or OperationCanceledException)
            {
                return null;
            }
            finally
            {
                few.Release();
            }
            PcState s = await One(new OtherPc { Address = $"{x.a}:{x.p}" }).ConfigureAwait(false);
            return s.Answer is PcAnswer.Ok or PcAnswer.Password ? s : null;
        })).ConfigureAwait(false);
        return found.OfType<PcState>().Where(s => s.Health?.Pc == null || !Same(s.Health.Pc, Environment.MachineName)).ToList();
    }

    private static List<IPAddress> Neighbours()
    {
        var list = new List<IPAddress>();
        try
        {
            List<IPAddress> own = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.GetIPProperties().GatewayAddresses.Any(g => !g.Address.Equals(IPAddress.Any) && g.Address.AddressFamily == AddressFamily.InterNetwork))
                .SelectMany(n => n.GetIPProperties().UnicastAddresses.Select(u => u.Address))
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && WebGate.IsNear(a, [])).ToList();
            foreach (byte[] b in own.Select(a => a.GetAddressBytes()).DistinctBy(b => (b[0], b[1], b[2])).Take(4))
            {
                list.AddRange(Enumerable.Range(1, 254).Select(i => new IPAddress([b[0], b[1], b[2], (byte)i])).Where(a => !own.Contains(a)));
            }
        }
        catch (NetworkInformationException)
        {
            // no network: nobody to look for
        }
        return list;
    }

    public void Dispose() => _http.Dispose();
}

using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace SensorPlus.Core;

/// <summary>Who may look at the page: the private network, and only with the password when there is one.</summary>
public sealed class WebGate
{
    private const int Rounds = 120_000;
    private const int Tries = 10;
    private static readonly TimeSpan Lock = TimeSpan.FromMinutes(5);
    private static readonly string[] Inside = [".local", ".lan", ".home", ".internal", ".intranet", ".corp", ".home.arpa"];

    private readonly Dictionary<IPAddress, (int Failed, DateTime Last)> _failed = [];
    private readonly object _lock = new();
    private byte[]? _good;
    private string? _goodFor;

    /// <summary>What is kept of a password: "rounds.salt.hash".</summary>
    public static string Keep(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        return string.Create(CultureInfo.InvariantCulture, $"{Rounds}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(Hash(password, salt, Rounds))}");
    }

    private static byte[] Hash(string password, byte[] salt, int rounds) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, rounds, HashAlgorithmName.SHA256, 32);

    public static bool Fits(string password, string kept)
    {
        string[] p = kept.Split('.');
        try
        {
            return p.Length == 3 && int.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out int rounds) && rounds is > 0 and <= 10_000_000
                && CryptographicOperations.FixedTimeEquals(Hash(password, Convert.FromBase64String(p[1]), rounds), Convert.FromBase64String(p[2]));
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>200: come in. 401: the password is missing or wrong. 429: too many wrong ones from this address.</summary>
    public int Ask(string? kept, string? authorization, IPAddress from)
    {
        if (string.IsNullOrEmpty(kept))
        {
            return 200;
        }
        byte[] shown = SHA256.HashData(Encoding.UTF8.GetBytes(authorization ?? ""));
        lock (_lock)
        {
            // the same browser asks every few seconds: the slow check is made once
            if (_goodFor == kept && _good != null && CryptographicOperations.FixedTimeEquals(_good, shown))
            {
                return 200;
            }
            if (_failed.TryGetValue(from, out (int Failed, DateTime Last) f))
            {
                if (DateTime.UtcNow - f.Last > Lock)
                {
                    _failed.Remove(from);
                }
                else if (f.Failed >= Tries)
                {
                    return 429;
                }
            }
            if (Password(authorization) is not { } password)
            {
                return 401;
            }
            if (Fits(password, kept))
            {
                (_good, _goodFor) = (shown, kept);
                _failed.Remove(from);
                return 200;
            }
            if (_failed.Count > 1000)
            {
                _failed.Clear();
            }
            _failed[from] = (_failed.GetValueOrDefault(from).Failed + 1, DateTime.UtcNow);
            return 401;
        }
    }

    /// <summary>The user name does not matter.</summary>
    private static string? Password(string? authorization)
    {
        if (authorization == null || !authorization.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        try
        {
            string pair = Encoding.UTF8.GetString(Convert.FromBase64String(authorization[6..].Trim()));
            int at = pair.IndexOf(':');
            return at < 0 ? null : pair[(at + 1)..];
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>An address of a private network, or a neighbour of one of the addresses of this PC (IPv6 has public ones at home too).</summary>
    public static bool IsNear(IPAddress a, IEnumerable<IPAddress>? own = null)
    {
        if (a.IsIPv4MappedToIPv6)
        {
            a = a.MapToIPv4();
        }
        if (IPAddress.IsLoopback(a))
        {
            return true;
        }
        byte[] b = a.GetAddressBytes();
        if (a.AddressFamily == AddressFamily.InterNetwork)
        {
            return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and < 32) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
        }
        return a.IsIPv6LinkLocal || (b[0] & 0xFE) == 0xFC
            || (own ?? Own()).Any(o => o.AddressFamily == AddressFamily.InterNetworkV6 && o.GetAddressBytes().AsSpan(0, 8).SequenceEqual(b.AsSpan(0, 8)));
    }

    public static IReadOnlyList<IPAddress> Own()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Count > 0)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses.Select(u => u.Address)).ToList();
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }

    /// <summary>
    /// The name in the address bar must be one of a private network. A page of the internet can make its own name lead here, and
    /// would otherwise read the answers through the browser of someone inside.
    /// </summary>
    public static bool IsOurs(string? host, string machine, string? domain = null)
    {
        if (string.IsNullOrEmpty(host))
        {
            return false;
        }
        string name = host.StartsWith('[') ? host[..(host.IndexOf(']') + 1)] : host.Split(':')[0];
        name = name.TrimEnd('.');
        return IPAddress.TryParse(name.Trim('[', ']'), out _) || (name.Length > 0 && !name.Contains('.'))
            || name.StartsWith(machine + ".", StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrEmpty(domain) && name.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase))
            || Inside.Any(i => name.EndsWith(i, StringComparison.OrdinalIgnoreCase));
    }
}

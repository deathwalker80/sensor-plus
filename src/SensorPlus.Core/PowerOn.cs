using System.Globalization;
using System.Runtime.InteropServices;
using System.Xml;
using System.Xml.Linq;

namespace SensorPlus.Core;

/// <summary>
/// When the PC was last turned on. The counter of Windows does not say it: with its fast startup, turning the PC off is a sleep of
/// the kernel, and the counter goes on for weeks. Windows writes a line at every start, of any kind: that one is read.
/// </summary>
public static class PowerOn
{
    private const string Query = "*[System[(Provider[@Name='Microsoft-Windows-Kernel-Boot'] and EventID=27) or (Provider[@Name='Microsoft-Windows-Kernel-General'] and EventID=1)]]";
    private const int Most = 300;

    private static readonly object Lock = new();
    private static DateTime? _known;
    private static long _askedAt = -1;

    /// <summary>How long the PC has been on.</summary>
    public static TimeSpan Since()
    {
        TimeSpan counter = TimeSpan.FromMilliseconds(Environment.TickCount64);
        if (!OperatingSystem.IsWindows())
        {
            return counter;
        }
        lock (Lock)
        {
            // asked again now and then: a PC can sleep and wake with the program open
            if (_askedAt < 0 || Environment.TickCount64 - _askedAt > 120_000)
            {
                (_known, _askedAt) = (Written(), Environment.TickCount64);
            }
            return Pick(_known, DateTime.UtcNow, counter);
        }
    }

    /// <summary>The last start written by Windows, null when there is none.</summary>
    public static DateTime? Written() => Last(Events());

    /// <summary>The counter is never too short: a line older than it, or of tomorrow, is not about this start.</summary>
    public static TimeSpan Pick(DateTime? on, DateTime now, TimeSpan counter) => on is { } t && t <= now && now - t < counter ? now - t : counter;

    /// <summary>
    /// From the lines, newest first. A PC that wakes writes its first lines with the clock of when it was turned off, and only then
    /// puts the clock right: when that correction follows the start, its new time is the good one.
    /// </summary>
    public static DateTime? Last(IEnumerable<string> newestFirst)
    {
        (DateTime Old, DateTime New)? clock = null;
        foreach (string xml in newestFirst.Take(Most))
        {
            try
            {
                XElement root = XElement.Parse(xml);
                XNamespace n = root.Name.Namespace;
                XElement? system = root.Element(n + "System");
                if (system?.Element(n + "EventID")?.Value == "27")
                {
                    if (Time(system.Element(n + "TimeCreated")?.Attribute("SystemTime")?.Value) is not { } start)
                    {
                        continue;
                    }
                    return clock is { } c && (c.Old - start).Duration() < TimeSpan.FromMinutes(2) && c.New - c.Old > TimeSpan.FromMinutes(1) ? c.New : start;
                }
                DateTime? Field(string name) => Time(root.Element(n + "EventData")?.Elements(n + "Data").FirstOrDefault(d => (string?)d.Attribute("Name") == name)?.Value);
                if (Field("OldTime") is { } old && Field("NewTime") is { } now)
                {
                    clock = (old, now);
                }
            }
            catch (XmlException)
            {
                // a line that cannot be read is skipped
            }
        }
        return null;
    }

    private static DateTime? Time(string? s) =>
        DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime t) ? t : null;

    private static IEnumerable<string> Events()
    {
        const int channel = 1, newestFirst = 0x200, asXml = 1;
        IntPtr all = EvtQuery(IntPtr.Zero, "System", Query, channel | newestFirst);
        if (all == IntPtr.Zero)
        {
            yield break;
        }
        try
        {
            var one = new IntPtr[1];
            while (EvtNext(all, 1, one, 1000, 0, out int got) && got == 1)
            {
                string? xml = null;
                try
                {
                    EvtRender(IntPtr.Zero, one[0], asXml, 0, null, out int bytes, out _);
                    var text = new char[bytes / 2 + 1];
                    if (bytes > 0 && EvtRender(IntPtr.Zero, one[0], asXml, text.Length * 2, text, out _, out _))
                    {
                        xml = new string(text).TrimEnd('\0');
                    }
                }
                finally
                {
                    EvtClose(one[0]);
                }
                if (xml != null)
                {
                    yield return xml;
                }
            }
        }
        finally
        {
            EvtClose(all);
        }
    }

    [DllImport("wevtapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr EvtQuery(IntPtr session, string path, string query, int flags);

    [DllImport("wevtapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EvtNext(IntPtr set, int size, [Out] IntPtr[] events, int timeout, int flags, out int returned);

    [DllImport("wevtapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EvtRender(IntPtr context, IntPtr fragment, int flags, int size, [Out] char[]? buffer, out int used, out int properties);

    [DllImport("wevtapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EvtClose(IntPtr handle);
}

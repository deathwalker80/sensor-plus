using System.Security.Cryptography;
using System.Text.Json;

namespace SensorPlus.Core;

/// <summary>A release newer than this program, with the file to download for the way it was installed.</summary>
public sealed record Update(Version Version, string Page, string File, string Url, string Sha256, string Sums = "", string Signature = "");

/// <summary>Looks at the releases on GitHub. Nothing about the PC is sent: it is a plain request for a public page.</summary>
public static class Updates
{
    public const string SumsFile = "SHA256SUMS.txt";
    public const string Latest = "https://api.github.com/repos/deathwalker80/sensor-plus/releases/latest";
    private const string Pages = "https://github.com/deathwalker80/sensor-plus/";

    /// <summary>
    /// Reads GitHub's answer. Null: nothing newer. A newer release whose file is missing, or comes from elsewhere, or has no
    /// SHA-256 to check it with, is an error and is never offered.
    /// </summary>
    public static Update? Newer(string json, Version current, bool installer)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement r = doc.RootElement;
        string tag = r.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v'), out Version? version))
        {
            throw new FormatException("tag: " + tag);
        }
        if (version <= Short(current))
        {
            return null;
        }
        string file = $"Sensor-Plus-{version}.{(installer ? "msi" : "zip")}";
        string Small(string name) => r.GetProperty("assets").EnumerateArray().Where(a => a.GetProperty("name").GetString() == name)
            .Select(a => a.GetProperty("browser_download_url").GetString() ?? "").FirstOrDefault(u => u.StartsWith(Pages, StringComparison.Ordinal))
            ?? throw new FileNotFoundException(name);
        foreach (JsonElement a in r.GetProperty("assets").EnumerateArray())
        {
            if (a.GetProperty("name").GetString() != file)
            {
                continue;
            }
            string url = a.GetProperty("browser_download_url").GetString() ?? "";
            string digest = a.TryGetProperty("digest", out JsonElement d) ? d.GetString() ?? "" : "";
            if (url.StartsWith(Pages, StringComparison.Ordinal) && digest.StartsWith("sha256:", StringComparison.Ordinal) && digest.Length == 71)
            {
                return new Update(version, Pages + "releases/tag/" + Uri.EscapeDataString(tag), file, url, digest[7..], Small(SumsFile), Small(SumsFile + ".sig"));
            }
            throw new FormatException(file);
        }
        throw new FileNotFoundException(file);
    }

    public const string RainmeterLatest = "https://api.github.com/repos/rainmeter/rainmeter/releases/latest";

    /// <summary>Rainmeter's own installer, from its project's release. The same rules: its address, and a SHA-256 to check it with.</summary>
    public static Update Rainmeter(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        foreach (JsonElement a in doc.RootElement.GetProperty("assets").EnumerateArray())
        {
            string name = a.GetProperty("name").GetString() ?? "";
            string url = a.GetProperty("browser_download_url").GetString() ?? "";
            string digest = a.TryGetProperty("digest", out JsonElement d) ? d.GetString() ?? "" : "";
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(name, @"^Rainmeter-(\d+\.\d+(?:\.\d+){0,2})\.exe$");
            if (m.Success && url.StartsWith("https://github.com/rainmeter/rainmeter/releases/download/", StringComparison.Ordinal)
                && digest.StartsWith("sha256:", StringComparison.Ordinal) && digest.Length == 71)
            {
                return new Update(Version.Parse(m.Groups[1].Value), "https://www.rainmeter.net/", name, url, digest[7..]);
            }
        }
        throw new FileNotFoundException("Rainmeter-*.exe");
    }

    /// <summary>0.1.0.0 and 0.1.0 are the same version.</summary>
    private static Version Short(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    public static async Task<Update?> Check(HttpClient http, Version current, bool installer)
    {
        using HttpResponseMessage answer = await http.GetAsync(Latest);
        if (answer.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null; // no release yet
        }
        answer.EnsureSuccessStatusCode();
        Update? found = Newer(await answer.Content.ReadAsStringAsync(), current, installer);
        if (found != null)
        {
            Trust(found, await Small(http, found.Sums), System.Text.Encoding.ASCII.GetString(await Small(http, found.Signature)), ReleaseKey.Own);
        }
        return found;
    }

    /// <summary>The list must be signed with the key of the project, and the file must be in it with the SHA-256 that GitHub gives. The name has the version in it: an old list does not do.</summary>
    public static void Trust(Update update, byte[] sums, string signature, IReadOnlyList<byte[]> keys)
    {
        if (!ReleaseKey.Signed(sums, signature, keys))
        {
            throw new InvalidDataException(update.File + ": not signed by its author");
        }
        bool listed = System.Text.Encoding.ASCII.GetString(sums).Split('\n', StringSplitOptions.TrimEntries)
            .Select(l => l.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Any(l => l.Length == 2 && l[1].TrimStart('*') == update.File && l[0].Equals(update.Sha256, StringComparison.OrdinalIgnoreCase));
        if (!listed)
        {
            throw new InvalidDataException(update.File + ": not in the signed list");
        }
    }

    private static async Task<byte[]> Small(HttpClient http, string url)
    {
        using HttpResponseMessage answer = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        answer.EnsureSuccessStatusCode();
        if (answer.Content.Headers.ContentLength is not (> 0 and < 65536))
        {
            throw new InvalidDataException(url);
        }
        return await answer.Content.ReadAsByteArrayAsync();
    }

    /// <summary>Downloads into the folder and checks the SHA-256: a file that does not match is deleted.</summary>
    public static async Task<string> Download(HttpClient http, Update update, string folder, Action<int> percent)
    {
        string path = Path.Combine(folder, update.File);
        using (HttpResponseMessage answer = await http.GetAsync(update.Url, HttpCompletionOption.ResponseHeadersRead))
        {
            answer.EnsureSuccessStatusCode();
            long? size = answer.Content.Headers.ContentLength;
            await using Stream from = await answer.Content.ReadAsStreamAsync();
            await using FileStream to = File.Create(path);
            byte[] buffer = new byte[1 << 17];
            long done = 0;
            int last = -1;
            for (int n; (n = await from.ReadAsync(buffer)) > 0;)
            {
                await to.WriteAsync(buffer.AsMemory(0, n));
                done += n;
                int now = size > 0 ? (int)(done * 100 / size.Value) : 0;
                if (now != last)
                {
                    percent(last = now);
                }
            }
        }
        string found;
        await using (FileStream f = File.OpenRead(path))
        {
            found = Convert.ToHexString(await SHA256.HashDataAsync(f));
        }
        if (!found.Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(path);
            throw new InvalidDataException("SHA-256: " + found);
        }
        return path;
    }
}

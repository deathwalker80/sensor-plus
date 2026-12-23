using System.Globalization;
using System.Text.RegularExpressions;

namespace SensorPlus.Core;

/// <summary>A skin in Rainmeter's folder: the folder is its "config", the file one of its versions.</summary>
public sealed record SkinFile(string Config, string File, int Number);

/// <summary>What Rainmeter remembers of a config. Level: 2 always in front, 1 front, 0 normal, -1 bottom, -2 on the desktop.</summary>
public sealed record SkinState(int Active, int Level, int Alpha, bool Draggable, bool ClickThrough);

/// <summary>Reads Rainmeter's skins and settings, for the page that changes them.</summary>
public static class RainmeterSkins
{
    public static List<SkinFile> List(string folder)
    {
        var found = new List<SkinFile>();
        if (Directory.Exists(folder))
        {
            Walk(folder, "", 0);
        }
        return found;

        void Walk(string path, string config, int depth)
        {
            try
            {
                if (config.Length > 0)
                {
                    int n = 0;
                    foreach (string f in Directory.GetFiles(path, "*.ini").Order(StringComparer.OrdinalIgnoreCase))
                    {
                        found.Add(new SkinFile(config, Path.GetFileName(f), ++n));
                    }
                }
                foreach (string d in Directory.GetDirectories(path).Order(StringComparer.OrdinalIgnoreCase))
                {
                    string name = Path.GetFileName(d);
                    // resources, copies, and the pieces of the dashboard, which have their own editor
                    string next = config.Length == 0 ? name : config + "\\" + name;
                    if (name.StartsWith('@') || name.StartsWith("_") || depth > 8 || next.Equals(@"SensorPlus\Pieces", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    Walk(d, next, depth + 1);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // a folder that cannot be read has no skins to show
            }
        }
    }

    public static Dictionary<string, SkinState> States(string rainmeterIni)
    {
        var states = new Dictionary<string, SkinState>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(rainmeterIni.ReplaceLineEndings("\n"), @"^\[([^\]\n]+)\][ \t]*\n((?:(?!\[).*\n?)*)", RegexOptions.Multiline))
        {
            string body = m.Groups[2].Value;
            int Get(string key, int usual)
            {
                Match v = Regex.Match(body, "^" + key + @"=[ \t]*(-?\d+)", RegexOptions.Multiline | RegexOptions.IgnoreCase);
                return v.Success && int.TryParse(v.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n) ? n : usual;
            }
            if (!m.Groups[1].Value.Equals("Rainmeter", StringComparison.OrdinalIgnoreCase))
            {
                states[m.Groups[1].Value] = new SkinState(Get("Active", 0), Get("AlwaysOnTop", 0), Get("AlphaValue", 255), Get("Draggable", 1) != 0, Get("ClickThrough", 0) != 0);
            }
        }
        return states;
    }

    /// <summary>Names of the saved layouts.</summary>
    public static List<string> Layouts(string rainmeterData)
    {
        string folder = Path.Combine(rainmeterData, "Layouts");
        return Directory.Exists(folder)
            ? Directory.GetDirectories(folder).Where(d => File.Exists(Path.Combine(d, "Rainmeter.ini"))).Select(d => Path.GetFileName(d)!)
                .Where(n => !n.StartsWith('@')).Order(StringComparer.CurrentCultureIgnoreCase).ToList()
            : [];
    }

    /// <summary>A folder name Windows takes, without quotes that would end a command. Null: nothing left of it.</summary>
    public static string? LayoutName(string? text)
    {
        string name = Regex.Replace(text ?? "", "[\\\\/:*?\"<>|\\x00-\\x1f\\[\\]]", "").Trim(' ', '.');
        return name.Length == 0 ? null : name.Length > 60 ? name[..60].Trim() : name;
    }
}

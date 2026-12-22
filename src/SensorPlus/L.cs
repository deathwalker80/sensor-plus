namespace SensorPlus;

/// <summary>Interface language: every visible text is written as T("italiano", "english").</summary>
public static class L
{
    public static bool English { get; set; }

    public static string T(string it, string en) => English ? en : it;
}

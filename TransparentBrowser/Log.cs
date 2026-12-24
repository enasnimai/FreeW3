using System.IO;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

public enum LogLevel { Error = 1, Warning = 2, Info = 4 } // Dezelfde waarden als in Windows.

/// <summary>Schrijft wat FreeW3 doet naar een bestand per dag en naar de Logboeken van Windows. Nooit bezochte adressen.</summary>
public static class Log
{
    public const string Source = "FreeW3";
    public const int KeepDays = 14;
    public const int Started = 1, Stopped = 2, VpnOn = 10, VpnOff = 11, VpnLost = 12, EngineUpdated = 20, EngineCrashed = 21, Component = 30, Problem = 100, Crashed = 200;

    private static readonly object Gate = new();
    private static readonly Regex Addresses = new(@"\b(?:https?|wss?|file|ftp|data|blob):[^\s""'<>]*", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string Folder { get; set; } = "";

    /// <summary>false: niets schrijven. Dat geldt ook altijd als Privacy aan staat.</summary>
    public static Func<bool> Enabled { get; set; } = () => false;

    /// <summary>Schrijft naar de Logboeken van Windows.</summary>
    public static Action<string, LogLevel, int>? WindowsEvent { get; set; }

    public static void Info(int id, string text) => Write("INFO", id, text, LogLevel.Info);
    public static void Warn(int id, string text) => Write("LET OP", id, text, LogLevel.Warning);
    public static void Error(int id, string text) => Write("FOUT", id, text, LogLevel.Error);

    /// <summary>Alleen in het bestand; hier mag de naam van een site in staan, nooit het volledige adres.</summary>
    public static void FileOnly(string text) => Write("FOUT", 0, text, null);

    /// <summary>Foutmeldingen kunnen een adres bevatten. Dat hoort niet in een logboek.</summary>
    public static string Clean(string text) => Addresses.Replace(text, "[adres]");

    public static string FileName(DateTime day) => $"freew3-{day:yyyy-MM-dd}.log";

    /// <summary>De dag uit de naam; null bij een bestand dat niet van ons is.</summary>
    public static DateTime? DayOf(string file) => DateTime.TryParseExact(Path.GetFileName(file), "'freew3-'yyyy-MM-dd'.log'", null, System.Globalization.DateTimeStyles.None, out var day) ? day : null;

    private static void Write(string level, int id, string text, LogLevel? type)
    {
        if (!Enabled()) return;
        text = Clean(text);
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var line = $"{DateTime.Now:HH:mm:ss}  {level,-6}  {text}";
                File.AppendAllText(Path.Combine(Folder, FileName(DateTime.Now)), (Seal?.Invoke(line) ?? line) + Environment.NewLine);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { } // Een vol of alleen-lezen station mag de browser niet storen.
            if (type is not { } kind || Seal is not null) return; // Met een slot op FreeW3 komt er niets leesbaars in Windows.
            WindowsEvent?.Invoke(text.Length > 30000 ? text[..30000] : text, kind, id);
        }
    }

    /// <summary>Met een slot wordt elke regel apart versleuteld.</summary>
    public static Func<string, string>? Seal { get; set; }

    /// <summary>Alle logbestanden als één leesbare tekst.</summary>
    public static string ReadAll(Func<string, string> open)
    {
        if (!Directory.Exists(Folder)) return "Er zijn nog geen logbestanden.";
        lock (Gate)
            return string.Join("\n\n", Directory.GetFiles(Folder, "freew3-*.log").Where(f => DayOf(f) is not null).OrderDescending().Select(f => $"=== {DayOf(f):dd/MM/yyyy} ===\n" + string.Join("\n", File.ReadLines(f).Select(open))));
    }

    /// <summary>Verwijdert logbestanden: de oude, of allemaal.</summary>
    public static int Clear(DateTime? before = null)
    {
        int count = 0;
        if (!Directory.Exists(Folder)) return 0;
        lock (Gate)
            foreach (var file in Directory.GetFiles(Folder, "freew3-*.log"))
            {
                if (DayOf(file) is not { } day || before is { } limit && day >= limit) continue;
                try { File.Delete(file); count++; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        return count;
    }
}

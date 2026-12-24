using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace TransparentBrowser;

/// <summary>
/// Erase ME!: verwijdert FreeW3 en alles wat het op deze pc achterliet. De browser wist zelf wat van de gebruiker is;
/// de rest gebeurt met beheerdersrechten, vanuit de beschermde programmamap en met vaste opdrachten.
/// </summary>
public static class Eraser
{
    public const string Argument = "--erase-machine";
    public const string Phrase = "WIS ALLES VAN FREEW3";
    private const string UpgradeCode = "{D7B5D6A4-3C20-4D9A-AF12-61DCA0E3A781}";
    private static readonly string[] Marks = ["FreeW3.exe", "FreeW3HTML", "FreeW3PDF", @"FreeW3\FreeW3", "TransparentBrowser"];

    public static bool Confirmed(string text) => text.Trim() == Phrase;

    /// <summary>De mappen van de gebruiker: die van FreeW3 en die van het vroegere Transparent Browser.</summary>
    public static string[] Folders()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return [Path.Combine(root, "FreeW3"), Path.Combine(root, "TransparentBrowser")];
    }

    // ---- Kant van de gebruiker ----

    /// <returns>Het proces met beheerdersrechten, of null als je de Windows-vraag weigerde.</returns>
    public static Process? StartMachinePart()
    {
        try
        {
            return Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"{Argument} {Environment.ProcessId}")
            {
                UseShellExecute = true, Verb = "runas", WorkingDirectory = Environment.SystemDirectory
            });
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { return null; }
    }

    /// <summary>Wist bestanden en registersleutels van deze gebruiker.</summary>
    /// <returns>Wat niet lukte.</returns>
    public static List<string> EraseUser(IEnumerable<string> downloads)
    {
        var left = new List<string>();
        foreach (var folder in Folders()) DeleteFolder(folder, left);
        foreach (var file in downloads) DeleteFile(file, left);

        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        DeleteMatches(Path.Combine(local, "CrashDumps"), "FreeW3.exe*.dmp", left);
        DeleteReports(Path.Combine(local, @"Microsoft\Windows\WER"), left);
        DeleteMatches(Path.Combine(roaming, @"Microsoft\Windows\Recent"), "*FreeW3*.lnk", left);
        DeleteMatches(Path.Combine(roaming, @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar"), "FreeW3*.lnk", left);
        DeleteMatches(Path.Combine(roaming, @"Microsoft\Internet Explorer\Quick Launch\User Pinned\StartMenu"), "FreeW3*.lnk", left);
        DeleteMatches(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "FreeW3.lnk", left);

        var user = Registry.CurrentUser;
        foreach (var key in (string[])[@"Software\FreeW3", @"Software\TransparentBrowser"]) DeleteKey(user, key, left);
        const string explorer = @"Software\Microsoft\Windows\CurrentVersion\Explorer";
        DeleteValues(user, @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache", left);
        DeleteValues(user, @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Compatibility Assistant\Store", left);
        DeleteValues(user, @"Software\Microsoft\Windows\CurrentVersion\ApplicationAssociationToasts", left);
        DeleteValues(user, @"Software\Microsoft\Windows\CurrentVersion\UFH\SHC", left, byData: true);
        foreach (var part in SubKeys(user, explorer + @"\FeatureUsage")) DeleteValues(user, $@"{explorer}\FeatureUsage\{part}", left);
        foreach (var part in SubKeys(user, explorer + @"\UserAssist")) DeleteValues(user, $@"{explorer}\UserAssist\{part}\Count", left, Rot13); // Windows bewaart die namen in rot13.
        foreach (var type in OpenRequest.FileTypes)
        {
            DeleteValues(user, $@"{explorer}\FileExts\{type}\OpenWithProgids", left);
            DropChoice(user, $@"{explorer}\FileExts\{type}");
        }
        // Opende je ooit een bestand in FreeW3, dan onthoudt Windows dat per soort bij "Openen met".
        foreach (var type in SubKeys(user, $@"{explorer}\FileExts")) ForgetOpenWith(user, $@"{explorer}\FileExts\{type}\OpenWithList", left);
        foreach (var scheme in (string[])["http", "https"]) DropChoice(user, $@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\{scheme}");
        return left;
    }

    // ---- Kant met beheerdersrechten ----

    public static int? RunFromArguments(string[] args)
    {
        if (args is not [Argument, var id] || !int.TryParse(id, out var parent)) return null;
        if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) return 1;
        try { using var browser = Process.GetProcessById(parent); if (!browser.WaitForExit(TimeSpan.FromMinutes(60))) return 2; }
        catch (ArgumentException) { } // Al gesloten.
        var left = new List<string>();
        // Eerst het MAC-adres en de opstarttaak; daarna mag onze sleutel met het oorspronkelijke adres weg.
        if (NetworkHelper.ResetAll()) DeleteKey(Registry.LocalMachine, @"SOFTWARE\TransparentBrowser", left);
        EraseEventLog();
        DeleteReports(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows\WER"), left);
        foreach (var name in SubKeys(Registry.LocalMachine, @"SOFTWARE\Microsoft\Tracing").Where(n => n.StartsWith("FreeW3_", StringComparison.OrdinalIgnoreCase)))
            DeleteKey(Registry.LocalMachine, @"SOFTWARE\Microsoft\Tracing\" + name, left);

        // Dit programma kan zichzelf niet wissen: Windows Installer doet dat zodra wij gestopt zijn.
        var steps = new List<string> { "ping -n 4 127.0.0.1 >nul" };
        steps.AddRange(ProductCodes().Select(code => $"msiexec /x {code} /qn /norestart"));
        if (NetworkHelper.IsInstalled) steps.Add($"rd /s /q \"{Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)}\"");
        steps.Add(@"del /q ""%SystemRoot%\Prefetch\FREEW3.EXE-*.pf"" ""%SystemRoot%\Prefetch\WIREPROXY.EXE-*.pf""");
        steps.Add(@"rd /s /q ""%ProgramData%\Microsoft\Windows\Start Menu\Programs\FreeW3""");
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /s /c \"{string.Join(" & ", steps)}\"")
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory
        })?.Dispose();
        return 0;
    }

    private static void EraseEventLog()
    {
        using (var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\EventLog\{Log.Source}")) if (key is null) return;
        try
        {
            using (var log = new EventLog(Log.Source)) log.Clear();
            EventLog.Delete(Log.Source);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        // Windows houdt het nu lege bestand soms nog vast tot de volgende start.
        var file = Path.Combine(Environment.SystemDirectory, @"winevt\Logs", Log.Source + ".evtx");
        try { File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { MoveFileEx(file, null, 4); }
    }

    public static List<string> ProductCodes()
    {
        var codes = new List<string>();
        var buffer = new char[39];
        for (int i = 0; MsiEnumRelatedProducts(UpgradeCode, 0, i, buffer) == 0; i++) codes.Add(new string(buffer, 0, 38));
        return codes.Where(c => Guid.TryParseExact(c, "B", out _)).ToList();
    }

    // ---- Hulp ----

    public static bool IsOurs(string name) => Marks.Any(m => name.Contains(m, StringComparison.OrdinalIgnoreCase));

    public static string Rot13(string text) => string.Create(text.Length, text, (to, from) =>
    {
        for (int i = 0; i < to.Length; i++)
            to[i] = from[i] switch { >= 'a' and <= 'z' and var c => (char)('a' + (c - 'a' + 13) % 26), >= 'A' and <= 'Z' and var c => (char)('A' + (c - 'A' + 13) % 26), var c => c };
    });

    private static void DeleteFolder(string folder, List<string> left)
    {
        for (int i = 0; Directory.Exists(folder); i++)
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                    if (File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(folder, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (i >= 30) { left.Add(folder); return; }
                Thread.Sleep(500); // De motor laat zijn laatste bestanden los.
            }
        }
    }

    private static void DeleteFile(string file, List<string> left)
    {
        try { File.Delete(file); }
        catch (DirectoryNotFoundException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { left.Add(file); }
    }

    private static void DeleteMatches(string folder, string pattern, List<string> left)
    {
        if (Directory.Exists(folder)) foreach (var file in Directory.GetFiles(folder, pattern)) DeleteFile(file, left);
    }

    private static void DeleteReports(string folder, List<string> left)
    {
        foreach (var part in (string[])["ReportArchive", "ReportQueue"])
            try
            {
                var place = Path.Combine(folder, part);
                if (Directory.Exists(place)) foreach (var report in Directory.GetDirectories(place, "*FreeW3*")) DeleteFolder(report, left);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string[] SubKeys(RegistryKey root, string path)
    {
        using var key = root.OpenSubKey(path);
        return key?.GetSubKeyNames() ?? [];
    }

    private static void DeleteKey(RegistryKey root, string path, List<string> left)
    {
        try { root.DeleteSubKeyTree(path, throwOnMissingSubKey: false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { left.Add(root.Name + "\\" + path); }
    }

    private static void DeleteValues(RegistryKey root, string path, List<string> left, Func<string, string>? decode = null, bool byData = false)
    {
        try
        {
            using var key = root.OpenSubKey(path, writable: true);
            foreach (var name in key?.GetValueNames() ?? []) if (IsOurs(byData ? string.Join(" ", key!.GetValue(name) as string[] ?? []) : decode is null ? name : decode(name))) key!.DeleteValue(name, false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { left.Add(root.Name + "\\" + path); }
    }

    /// <summary>Elke letter is een programma; MRUList is hun volgorde.</summary>
    private static void ForgetOpenWith(RegistryKey root, string path, List<string> left)
    {
        try
        {
            using var key = root.OpenSubKey(path, writable: true);
            foreach (var letter in (key?.GetValueNames() ?? []).Where(n => n.Length == 1 && IsOurs(key!.GetValue(n) as string ?? "")).ToList())
            {
                key!.DeleteValue(letter, false);
                if (key.GetValue("MRUList") is string order) key.SetValue("MRUList", order.Replace(letter, ""));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { left.Add(root.Name + "\\" + path); }
    }

    /// <summary>Was FreeW3 de standaard-app, dan vergeet Windows die keuze en vraagt het later opnieuw.</summary>
    private static void DropChoice(RegistryKey root, string path)
    {
        foreach (var choice in (string[])["UserChoice", "UserChoiceLatest"])
            try
            {
                using (var key = root.OpenSubKey($@"{path}\{choice}"))
                using (var inner = key?.OpenSubKey("ProgId"))
                    if (!IsOurs((key?.GetValue("ProgId") ?? inner?.GetValue("ProgId")) as string ?? "")) continue;
                root.DeleteSubKeyTree($@"{path}\{choice}", false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { } // Door Windows beschermd; zonder FreeW3 heeft de keuze geen gevolg meer.
    }

    [DllImport("msi.dll", CharSet = CharSet.Unicode)] private static extern int MsiEnumRelatedProducts(string upgradeCode, int reserved, int index, [Out] char[] product);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool MoveFileEx(string from, string? to, int flags);
}

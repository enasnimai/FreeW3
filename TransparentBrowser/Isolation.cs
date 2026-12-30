using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace TransparentBrowser;

/// <summary>Sandboxie Classic: een programma draaien terwijl alles wat het schrijft in een aparte map terechtkomt. Werkt ook op Windows Home.</summary>
public sealed class Isolation(string root) : Component(root)
{
    private const string Box = "FreeW3Check";
    private static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Sandboxie");
    private static string Start => Path.Combine(Home, "Start.exe");

    public override string Name => "Sandboxie";
    public override string Text => "Added by an earlier version of FreeW3. Unlike the other components it is installed in Windows itself, with a driver, and it is in your Start menu. Remove takes it away completely. FreeW3 can then still check programs, but no longer try them out with Sandboxie.";
    public override string Size => "about 3 MB";
    public override string Publisher => "NOVASYNC LABS PTE. LTD.";
    public override string? Program => File.Exists(Start) ? Start : null;

    /// <summary>FreeW3 zet niets op Windows zelf. Wie Sandboxie al heeft, kan het blijven gebruiken; toevoegen kan niet meer.</summary>
    public override bool Offered => false;
    protected override Task<(string Version, string Url, string Sha256)> LatestAsync(HttpClient http, CancellationToken stop) => throw new InvalidOperationException("FreeW3 does not install Sandboxie.");
    protected override Task UnpackAsync(string package, string folder, CancellationToken stop) => throw new InvalidOperationException("FreeW3 does not install Sandboxie.");

    /// <summary>Ook de driver gaat weg; Windows vraagt daarvoor je toestemming.</summary>
    public override void Remove()
    {
        var own = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Installer", "SandboxieInstall64.exe");
        if (Program is not null && File.Exists(own))
            try
            {
                using var process = Process.Start(new ProcessStartInfo(own, "/remove /S") { UseShellExecute = true, Verb = "runas" });
                if (process?.WaitForExit(TimeSpan.FromMinutes(1)) != true) throw new IOException("Sandboxie is still being removed.");
            }
            catch (System.ComponentModel.Win32Exception ex) { throw new UnauthorizedAccessException("Windows did not allow it.", ex); }
        if (Program is not null) throw new IOException("Sandboxie is still in use.");
        base.Remove();
    }

    // ---- Draaien ----

    private static string BoxFolder => Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "Sandbox", "FreeW3-" + Environment.UserName, Box);

    private static async Task<int> CallAsync(string program, params string[] arguments)
    {
        var start = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Sandboxie does not answer.");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        await process.WaitForExitAsync(limit.Token);
        return process.ExitCode;
    }

    /// <summary>Zonder internet, zonder echte beheerdersrechten en zonder je documenten of de gegevens van browsers.</summary>
    private static async Task PrepareAsync(string data, bool internet)
    {
        var ini = Path.Combine(Home, "SbieIni.exe");
        // Het venster van Sandboxie zelf is niet nodig: FreeW3 bedient het. Gebruik je Sandboxie ook zelf, dan blijven jouw eigen instellingen gelden.
        foreach (var key in new[] { "SbieCtrl_EnableAutoStart", "SbieCtrl_AutoRunSoftCompat" }) await CallAsync(ini, "set", "UserSettings_Default", key, "n");
        async Task Set(string how, string key, string value) { if (await CallAsync(ini, how, Box, key, value) != 0) throw new InvalidOperationException("Sandboxie does not accept the settings. Was it changed to accept them only from an administrator?"); }
        foreach (var (key, value) in new[] { ("Enabled", "y"), ("ConfigLevel", "10"), ("AutoRecover", "n"), ("AutoDelete", "n"), ("BlockNetworkFiles", "y"), ("DropAdminRights", "y"), ("FakeAdminRights", "y"), ("NotifyInternetAccessDenied", "n"), ("FileRootPath", BoxFolder), ("BorderColor", "#00E5FF,ttl,4") }) await Set("set", key, value);
        var closed = new List<string> { data, "%Personal%", "%Desktop%", "%My Pictures%", "%My Video%", "%My Music%", "%UserProfile%\\Downloads", "%UserProfile%\\.ssh", "%UserProfile%\\OneDrive*", "%AppData%\\Mozilla", "%AppData%\\Thunderbird", "%Local AppData%\\Google\\Chrome", "%Local AppData%\\Microsoft\\Edge", "%Local AppData%\\BraveSoftware", "%AppData%\\Microsoft\\Credentials", "%Local AppData%\\Microsoft\\Credentials" };
        if (!internet) closed.Insert(0, "InternetAccessDevices");
        for (int i = 0; i < closed.Count; i++) await Set(i == 0 ? "set" : "append", "ClosedFilePath", closed[i]);
        await CallAsync(Start, "/reload");
    }

    /// <summary>Er is één afzondering. Alleen de controle die ze gebruikt, mag ze stoppen en leegmaken.</summary>
    private object? _owner;
    private readonly SemaphoreSlim _gate = new(1, 1); // Leegmaken en starten nooit door elkaar.
    private static readonly object Leftover = new(); // Leegmaken mislukte: de volgende controle probeert dat eerst opnieuw.

    /// <param name="data">De map van FreeW3 zelf: daar mag het programma zeker niet bij.</param>
    public async Task RunAsync(object owner, string path, string data, bool internet, CancellationToken stop)
    {
        await _gate.WaitAsync(CancellationToken.None);
        try { await StartInsideAsync(owner, path, data, internet, stop); }
        finally { _gate.Release(); }
    }

    private async Task StartInsideAsync(object owner, string path, string data, bool internet, CancellationToken stop)
    {
        if (_owner is not null && _owner != owner && _owner != Leftover) throw new InvalidOperationException("another program is still running in isolation. Finish that check first.");
        _owner = owner;
        try { await CleanAsync(); } catch { _owner = Leftover; throw; }
        await PrepareAsync(data, internet);
        stop.ThrowIfCancellationRequested();
        bool msi = Path.GetExtension(path).Equals(".msi", StringComparison.OrdinalIgnoreCase);
        var start = new ProcessStartInfo(Start) { UseShellExecute = false };
        foreach (var part in msi ? new[] { $"/box:{Box}", "/silent", Path.Combine(Environment.SystemDirectory, "msiexec.exe"), "/i", path } : [$"/box:{Box}", "/silent", path]) start.ArgumentList.Add(part);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Sandboxie does not answer.");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await process.WaitForExitAsync(limit.Token);
        if (process.ExitCode != 0) throw new InvalidOperationException("The program did not start in isolation.");
    }

    public async Task<int> RunningAsync()
    {
        var start = new ProcessStartInfo(Start) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, ArgumentList = { $"/box:{Box}", "/listpids" } };
        using var process = Process.Start(start)!;
        var text = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return int.TryParse(text.Split('\n')[0].Trim(), out int count) ? count : 0;
    }

    /// <summary>Stopt alles in de afzondering, kijkt wat er veranderde en gooit het weg.</summary>
    public async Task<List<Fact>> FinishAsync(object owner)
    {
        if (_owner != owner) throw new InvalidOperationException("this program is no longer in isolation.");
        await CallAsync(Start, $"/box:{Box}", "/silent", "/terminate");
        await Task.Delay(1500);
        try { return await Task.Run(() => IsolationReport.Read(BoxFolder)); }
        finally { await LeaveAsync(owner); }
    }

    public async Task LeaveAsync(object owner)
    {
        await _gate.WaitAsync();
        try
        {
            if (_owner != owner) return;
            _owner = Leftover;
            await CleanAsync();
            _owner = null;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Bij het starten van FreeW3: resten van de vorige keer.</summary>
    public async Task SweepAsync()
    {
        await _gate.WaitAsync();
        try { if (_owner is null) await CleanAsync(); }
        finally { _gate.Release(); }
    }

    private async Task CleanAsync()
    {
        if (Program is null || !Directory.Exists(BoxFolder)) return;
        await CallAsync(Start, $"/box:{Box}", "/silent", "/terminate");
        await CallAsync(Start, $"/box:{Box}", "/silent", "delete_sandbox_silent");
        for (int i = 0; i < 40 && Directory.Exists(BoxFolder); i++) await Task.Delay(500);
        if (Directory.Exists(BoxFolder)) throw new IOException("The isolation could not be emptied. Close the program and try again.");
    }
}

/// <summary>Leest wat een programma in de afzondering achterliet.</summary>
public static class IsolationReport
{
    /// <summary>Van de map in de afzondering terug naar waar het op je pc zou staan.</summary>
    public static string Real(string relative)
    {
        var parts = relative.Split('\\');
        if (parts.Length > 2 && parts[0].Equals("drive", StringComparison.OrdinalIgnoreCase)) return $"{parts[1]}:\\{string.Join('\\', parts[2..])}";
        if (parts.Length > 2 && parts[0].Equals("user", StringComparison.OrdinalIgnoreCase)) return (parts[1].ToLowerInvariant() switch { "all" => "C:\\ProgramData", "public" => "C:\\Users\\Public", _ => "%UserProfile%" }) + "\\" + string.Join('\\', parts[2..]);
        return relative;
    }

    public static List<Fact> Judge(IReadOnlyList<string> files, IReadOnlyList<(string Key, string Name, string Value)> registry, string hosts)
    {
        var facts = new List<Fact>();
        string Some(IEnumerable<string> list) { var all = list.Distinct(StringComparer.OrdinalIgnoreCase).ToList(); return string.Join(", ", all.Take(6)) + (all.Count > 6 ? $" and {all.Count - 6} more" : ""); }
        void Add(string name, IEnumerable<string> found) { var list = found.ToList(); if (list.Count > 0) facts.Add(new(name, Some(list), true)); }
        bool Key(string key, string pattern) => Regex.IsMatch(key, pattern, RegexOptions.IgnoreCase);
        Add("Starts with Windows", registry.Where(r => Key(r.Key, @"\\CurrentVersion\\(Run|RunOnce|RunServices|Policies\\Explorer\\Run)$")).Select(r => $"{r.Name} ({r.Value})").Concat(files.Where(f => f.Contains(@"\Start Menu\Programs\Startup\", StringComparison.OrdinalIgnoreCase) && !f.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase))));
        // Windows zelf laat sporen achter bij eigen diensten; een nieuwe dienst heeft een programma en een soort.
        Add("Background services", registry.Where(r => r.Name.Equals("ImagePath", StringComparison.OrdinalIgnoreCase) && Key(r.Key, @"\\Services\\[^\\]+$") && registry.Any(o => o.Key == r.Key && o.Name.Equals("Type", StringComparison.OrdinalIgnoreCase))).Select(r => $"{r.Key[(r.Key.LastIndexOf('\\') + 1)..]} ({r.Value})"));
        Add("Drivers", files.Where(f => f.EndsWith(".sys", StringComparison.OrdinalIgnoreCase)));
        Add("Scheduled tasks", files.Where(f => Key(f, @"\\Windows\\System32\\Tasks\\")));
        Add("Changes in how Windows starts programs", registry.Where(r => Key(r.Key, @"\\Image File Execution Options\\") && r.Name.Equals("Debugger", StringComparison.OrdinalIgnoreCase) || Key(r.Key, @"\\Winlogon$") && r.Name.ToLowerInvariant() is "shell" or "userinit" || r.Name.Equals("AppInit_DLLs", StringComparison.OrdinalIgnoreCase) && r.Value.Length > 0).Select(r => $"{r.Name} ({r.Value})"));
        Add("Changes in security", registry.Where(r => Key(r.Key, @"\\(Windows Defender|WindowsFirewall|FirewallPolicy|SystemCertificates\\(Root|AuthRoot)\\Certificates)(\\|$)") && r.Name.Length > 0 || r.Name.Equals("EnableLUA", StringComparison.OrdinalIgnoreCase)).Select(r => $"{r.Key[(r.Key.LastIndexOf('\\') + 1)..]}: {r.Name}"));
        Add("Changes the address book of Windows (hosts)", hosts.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')));
        Add("Programs in the Windows folder", files.Where(f => Key(f, @"^[A-Z]:\\Windows\\") && !Key(f, @"\\Windows\\(Installer|Temp|Logs|assembly|WinSxS|Prefetch|Microsoft\.NET)\\") && Key(f, @"\.(exe|dll|scr|bat|cmd|ps1|vbs)$")));
        var programs = files.Where(f => Key(f, @"\.(exe|dll|scr|com)$")).ToList();
        var places = files.Select(f => f[..Math.Max(f.LastIndexOf('\\'), 0)]).Where(f => !Key(f, @"\\(Temp|Prefetch|INetCache|WebCache)(\\|$)")).GroupBy(f => string.Join('\\', f.Split('\\').Take(4)), StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Select(g => g.Key);
        facts.Add(new("Files", files.Count == 0 ? "It wrote no files" : $"{files.Count} files, {programs.Count} of them programs or parts of programs. Mostly in {Some(places.Take(4))}"));
        return facts;
    }

    public static List<Fact> Read(string box)
    {
        if (!Directory.Exists(box)) return [new("Files", "It left nothing behind")];
        var files = new List<string>();
        foreach (var part in new[] { "drive", "user" })
            if (Directory.Exists(Path.Combine(box, part)))
                files.AddRange(Directory.EnumerateFiles(Path.Combine(box, part), "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).Take(100_000).Select(f => Real(Path.GetRelativePath(box, f))));
        var system = Path.GetPathRoot(Environment.SystemDirectory)![..1];
        var hosts = Path.Combine(box, "drive", system, "Windows", "System32", "drivers", "etc", "hosts");
        return Judge(files, Registry(Path.Combine(box, "RegHive")), NewLines(hosts, Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts")));
    }

    /// <summary>Alleen wat erbij kwam: jouw eigen regels tellen niet.</summary>
    private static string NewLines(string changed, string real)
    {
        if (!File.Exists(changed)) return "";
        var known = File.Exists(real) ? File.ReadAllLines(real).Select(l => l.Trim()).ToHashSet() : [];
        return string.Join('\n', File.ReadAllLines(changed).Where(l => !known.Contains(l.Trim())));
    }

    /// <summary>Het register van de afzondering is een los bestand. Windows opent dat voor ons alleen, zonder het in het echte register te hangen.</summary>
    private static List<(string, string, string)> Registry(string hive)
    {
        var found = new List<(string, string, string)>();
        if (!File.Exists(hive) || RegLoadAppKey(hive, out nint handle, 0x20019, 0, 0) != 0) return found;
        using var root = RegistryKey.FromHandle(new SafeRegistryHandle(handle, true));
        void Walk(RegistryKey key, string path, int depth)
        {
            foreach (var name in key.GetValueNames())
                found.Add((path, name, key.GetValue(name, "", RegistryValueOptions.DoNotExpandEnvironmentNames) switch { byte[] => "", string[] many => string.Join(' ', many), var value => value?.ToString() ?? "" }));
            if (depth > 40 || found.Count > 200_000) return;
            foreach (var sub in key.GetSubKeyNames())
                try { using var next = key.OpenSubKey(sub); if (next is not null) Walk(next, $"{path}\\{sub}", depth + 1); }
                catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        }
        Walk(root, "", 0);
        return found;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegLoadAppKeyW")] private static extern int RegLoadAppKey(string file, out nint key, int access, int options, int reserved);
}

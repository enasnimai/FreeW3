using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

/// <summary>Iets extra's dat je zelf toevoegt; het staat in de gegevensmap van FreeW3 en verdwijnt weer met één klik.</summary>
public abstract class Component(string root)
{
    protected string Root => root;
    public abstract string Name { get; }
    public abstract string Text { get; }
    public abstract string Size { get; }
    public abstract string Publisher { get; }
    public string Folder => Path.Combine(root, "onderdelen", Name);
    private string VersionFile => Path.Combine(Folder, "versie.txt");
    public string? Version => File.Exists(VersionFile) ? File.ReadAllText(VersionFile).Trim() : null;
    public abstract string? Program { get; }

    /// <summary>Kan je het nog toevoegen of bijwerken?</summary>
    public virtual bool Offered => true;

    /// <summary>Het programma houdt zichzelf bij; wij vervangen het dan niet.</summary>
    public virtual bool UpdatesItself => false;

    protected abstract Task<(string Version, string Url, string Sha256)> LatestAsync(HttpClient http, CancellationToken stop);

    /// <summary>Pakt uit in de opgegeven, lege map.</summary>
    protected abstract Task UnpackAsync(string package, string folder, CancellationToken stop);

    /// <summary>Sommige servers (VideoLAN) weigeren wie niet zegt welk programma het is.</summary>
    private static void Introduce(HttpClient http) { if (http.DefaultRequestHeaders.UserAgent.Count == 0) http.DefaultRequestHeaders.UserAgent.ParseAdd("FreeW3"); }

    public async Task<string> NewestAsync(HttpClient http, CancellationToken stop) { Introduce(http); return (await LatestAsync(http, stop)).Version; }

    /// <summary>Er loopt al een poging. Twee tegelijk zouden elkaars map vervangen.</summary>
    public bool Busy { get; private set; }

    public async Task InstallAsync(HttpClient http, IProgress<(string Text, double Part)> progress, CancellationToken stop)
    {
        if (Busy) throw new InvalidOperationException($"{Name} is already being added.");
        Busy = true;
        try { await PlaceAsync(http, progress, stop); }
        finally { Busy = false; }
    }

    private async Task PlaceAsync(HttpClient http, IProgress<(string Text, double Part)> progress, CancellationToken stop)
    {
        Introduce(http);
        progress.Report(("Looking for the latest version…", 0));
        var work = Path.Combine(root, "onderdelen", $"{Name}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(work);
        try
        {
            var fresh = Path.Combine(work, "nieuw");
            Directory.CreateDirectory(fresh);
            var version = await FillAsync(http, work, fresh, progress, stop);
            await File.WriteAllTextAsync(Path.Combine(fresh, "versie.txt"), version, stop);
            if (Directory.Exists(Folder)) Directory.Move(Folder, Path.Combine(work, "oud"));
            Directory.Move(fresh, Folder);
            if (Program is null)
            {
                Directory.Delete(Folder, true);
                throw new InvalidDataException($"In the {Name} package the program is not where FreeW3 expects it.");
            }
        }
        finally { try { Directory.Delete(work, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    }

    /// <summary>Haalt het onderdeel op, kijkt het na en zet het in de lege map. Geeft de versie terug.</summary>
    protected virtual async Task<string> FillAsync(HttpClient http, string work, string folder, IProgress<(string Text, double Part)> progress, CancellationToken stop)
    {
        var (version, url, sha) = await LatestAsync(http, stop);
        var package = Path.Combine(work, "pakket" + Path.GetExtension(new Uri(url).AbsolutePath));
        await DownloadAsync(http, url, package, version, progress, stop);
        progress.Report(("Verifying signature and contents…", 1));
        // Open houden zonder schrijfrechten te delen: zo kan niemand het bestand na de controle nog verwisselen.
        await using var guard = new FileStream(package, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (!Convert.ToHexString(await SHA256.HashDataAsync(guard, stop)).Equals(sha, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The downloaded file does not match the maker's checksum.");
        await CheckAsync(package);
        progress.Report(("Unpacking…", 1));
        await UnpackAsync(package, folder, stop);
        return version;
    }

    protected virtual Task CheckAsync(string package) =>
        EngineUpdater.SignerOf(package) == Publisher ? Task.CompletedTask : throw new InvalidDataException($"The package has no valid signature from {Publisher}.");

    /// <summary>Een lijst of controlesom, alleen over https. Verwijst een server door naar http, dan proberen we een andere spiegel.</summary>
    protected static async Task<string> TextAsync(HttpClient http, string url, CancellationToken stop)
    {
        for (int turn = 1; ; turn++)
        {
            using var response = await http.GetAsync(url, stop);
            if (response.IsSuccessStatusCode) return await response.Content.ReadAsStringAsync(stop);
            if (turn == 6) throw new HttpRequestException((int)response.StatusCode is >= 300 and < 400 ? "The server keeps redirecting to an address without https. Try again later." : $"The server responds with error {(int)response.StatusCode}. Try again later.");
            await Task.Delay(700 * turn, stop);
        }
    }

    private static async Task DownloadAsync(HttpClient http, string url, string file, string version, IProgress<(string, double)> progress, CancellationToken stop)
    {
        // Sommige spiegelservers hebben geen https. Voor dit bestand mag dat: het telt alleen als de controlesom klopt, en die komt altijd over https.
        var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stop);
        for (int step = 0; step < 5 && (int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } next; step++)
        {
            var target = new Uri(response.RequestMessage!.RequestUri!, next);
            response.Dispose();
            if (target.Scheme is not ("http" or "https")) throw new InvalidDataException("The server redirects to something other than a website.");
            response = await http.GetAsync(target, HttpCompletionOption.ResponseHeadersRead, stop);
        }
        using var _ = response;
        response.EnsureSuccessStatusCode();
        long total = response.Content.Headers.ContentLength ?? 0, done = 0;
        await using var from = await response.Content.ReadAsStreamAsync(stop);
        await using var to = File.Create(file);
        var buffer = new byte[1 << 17];
        var shown = Stopwatch.StartNew();
        for (int read; (read = await from.ReadAsync(buffer, stop)) > 0;)
        {
            await to.WriteAsync(buffer.AsMemory(0, read), stop);
            done += read;
            if (shown.ElapsedMilliseconds < 250) continue;
            shown.Restart();
            progress.Report(($"Downloading version {version}: {done >> 20} of {(total > 0 ? total >> 20 : "?")} MB", total > 0 ? (double)done / total : 0));
        }
    }

    protected static async Task RunAsync(string program, string arguments, TimeSpan limit, CancellationToken stop)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false, CreateNoWindow = true })!;
        using var both = CancellationTokenSource.CreateLinkedTokenSource(stop);
        both.CancelAfter(limit);
        try { await process.WaitForExitAsync(both.Token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            throw stop.IsCancellationRequested ? new OperationCanceledException(stop) : new TimeoutException("That took too long.");
        }
        if (process.ExitCode != 0) throw new InvalidOperationException($"{Path.GetFileName(program)} stopped with code {process.ExitCode}.");
    }

    public virtual void Remove()
    {
        if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
    }
}

public sealed class OfficeSuite(string root) : Component(root)
{
    private const string Site = "https://download.documentfoundation.org/libreoffice/stable/";
    public static readonly string[] FileTypes = [".doc", ".docx", ".odt", ".rtf", ".xls", ".xlsx", ".ods", ".ppt", ".pptx", ".odp"];

    public override string Name => "LibreOffice";
    public override string Text => "The full LibreOffice. Only used if ZetaOffice is not added: it shows files as pdf in a tab, and edits files from your PC in its own window.";
    public override string Size => "about 350 MB to download, 1.2 GB on disk";
    public override string Publisher => "The Document Foundation";

    /// <summary>De eigen kopie van FreeW3, of anders een LibreOffice die al op de pc staat.</summary>
    public override string? Program
    {
        get
        {
            var own = Path.Combine(Folder, @"program\soffice.exe");
            if (File.Exists(own)) return own;
            if (!OperatingSystem.IsWindows()) return null;
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\LibreOffice\UNO\InstallPath");
            var other = key?.GetValue(null) is string folder ? Path.Combine(folder, "soffice.exe") : "";
            return File.Exists(other) ? other : null;
        }
    }

    public static string? Newest(string page) => Regex.Matches(page, @"href=""(\d+\.\d+\.\d+)/""").Select(m => m.Groups[1].Value).MaxBy(v => new Version(v));

    protected override async Task<(string Version, string Url, string Sha256)> LatestAsync(HttpClient http, CancellationToken stop)
    {
        var version = Newest(await TextAsync(http, Site, stop)) ?? throw new InvalidDataException("The Document Foundation did not provide a version.");
        var url = $"{Site}{version}/win/x86_64/LibreOffice_{version}_Win_x86-64.msi";
        var sum = Regex.Match(await TextAsync(http, url + ".sha256", stop), @"\b[0-9a-fA-F]{64}\b");
        return sum.Success ? (version, url, sum.Value) : throw new InvalidDataException("The LibreOffice checksum is missing.");
    }

    /// <summary>Een "administratieve installatie" pakt alleen uit: geen beheerdersrechten, geen register, geen Start-menu.</summary>
    protected override async Task UnpackAsync(string package, string folder, CancellationToken stop)
    {
        var raw = Path.Combine(folder, "uit");
        await RunAsync(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), $"/a \"{package}\" /qn TARGETDIR=\"{raw}\"", TimeSpan.FromMinutes(15), stop);
        var program = Directory.EnumerateFiles(raw, "soffice.exe", SearchOption.AllDirectories).FirstOrDefault() ?? throw new InvalidDataException("LibreOffice could not be unpacked.");
        var home = Directory.GetParent(program)!.Parent!;
        foreach (var entry in home.GetFileSystemInfos().Where(e => e.FullName != raw))
        {
            var to = Path.Combine(folder, entry.Name);
            if (entry is DirectoryInfo directory) directory.MoveTo(to); else if (!entry.Name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)) ((FileInfo)entry).MoveTo(to);
        }
        Directory.Delete(raw, true);
    }

    /// <summary>Zet een Office-bestand om. Macro's draaien niet mee.</summary>
    public async Task<byte[]> ConvertAsync(string file, string type, CancellationToken stop)
    {
        var program = Program ?? throw new InvalidOperationException("LibreOffice has not been added yet.");
        var work = Path.Combine(Root, "werk", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            // Een kopie: het origineel kan nog open staan, en LibreOffice zou er een slotbestand naast zetten.
            var copy = Path.Combine(work, "document" + Path.GetExtension(file));
            await using (var from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) await using (var to = File.Create(copy)) await from.CopyToAsync(to, stop);
            await RunAsync(program, $"-env:UserInstallation={Profile("omzetten")} --headless --norestore --nolockcheck --convert-to {type} --outdir \"{work}\" \"{copy}\"", TimeSpan.FromMinutes(5), stop);
            var result = Path.Combine(work, "document." + type);
            return File.Exists(result) ? await File.ReadAllBytesAsync(result, stop) : throw new InvalidDataException("LibreOffice could not read this file.");
        }
        finally { try { Directory.Delete(work, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    }

    private string Profile(string name) => new Uri(Path.Combine(Root, "onderdelen", "LibreOffice-profiel", name)).AbsoluteUri;

    /// <summary>Opent het bestand om te bewerken, in een eigen venster.</summary>
    public void Edit(string file) =>
        Process.Start(new ProcessStartInfo(Program!, $"-env:UserInstallation={Profile("bewerken")} --norestore \"{file}\"") { UseShellExecute = false })?.Dispose();
}

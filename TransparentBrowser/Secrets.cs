using System.Formats.Tar;
using System.IO;
using System.Security.Cryptography;

namespace TransparentBrowser;

/// <summary>Leest en schrijft de eigen bestanden van FreeW3. Staat er een slot op, dan gaat alles versleuteld naar schijf.</summary>
public static class Secrets
{
    public static Vault? Vault { get; set; }

    /// <summary>Zonder slot beschermt Windows de gevoelige bestanden, gebonden aan deze gebruiker.</summary>
    public static Func<byte[], byte[]> WindowsProtect { get; set; } = data => data;
    public static Func<byte[], byte[]> WindowsUnprotect { get; set; } = data => data;

    /// <summary>Voor gevoelige bestanden: met het slot, of anders met Windows.</summary>
    public static byte[] Protect(byte[] data) => Vault?.Protect(data) ?? WindowsProtect(data);

    /// <summary>Voor gewone bestanden, zoals instellingen: alleen met een slot versleuteld.</summary>
    public static byte[] Cover(byte[] data) => Vault?.Protect(data) ?? data;

    public static byte[] Unprotect(byte[] data) => Vault.IsSealed(data) ? Open(data) : WindowsUnprotect(data);
    public static byte[] Uncover(byte[] data) => Vault.IsSealed(data) ? Open(data) : data;

    private static byte[] Open(byte[] data) => (Vault ?? throw new CryptographicException("FreeW3 staat op slot.")).Unprotect(data);

    /// <summary>Eerst een nieuw bestand, dan pas het oude vervangen.</summary>
    public static void Write(string path, byte[] data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path + ".tmp", data);
        File.Move(path + ".tmp", path, overwrite: true);
    }

    // ---- Alles omzetten na een ander slot ----

    /// <summary>De losse bestanden met gegevens van jou. gevoelig: zonder slot houdt Windows ze versleuteld.</summary>
    private static IEnumerable<(string Path, bool Sensitive)> Files(string root) =>
        new (string, bool)[] { ("settings.json", false), ("permissions.json", false), ("geschiedenis.dat", true), ("downloads.dat", true), ("bestanden/index.dat", true), ("torrents/lijst.dat", true), ("ssh.dat", true), ("wachtwoorden.dat", true) }
            .Select(f => (System.IO.Path.Combine(root, f.Item1), f.Item2)).Where(f => File.Exists(f.Item1));

    /// <summary>Versleutelt elk bestand met de nieuwste sleutel. Afgebroken? Dan gaat het bij de volgende start gewoon verder.</summary>
    /// <param name="open">true: het slot gaat eraf.</param>
    public static void Convert(string root, bool open = false)
    {
        foreach (var (path, sensitive) in Files(root))
        {
            var data = File.ReadAllBytes(path);
            if (!open && Vault!.IsCurrent(data)) continue;
            var plain = sensitive ? Unprotect(data) : Uncover(data);
            Write(path, open ? sensitive ? WindowsProtect(plain) : plain : Vault!.Protect(plain));
        }
        if (open) return;
        // Van voor het slot, of beschadigd: die mogen niet leesbaar blijven liggen.
        foreach (var rest in Directory.GetFiles(root).Where(f => f.EndsWith(".beschadigd") || f.EndsWith(".tmp"))) File.Delete(rest);
        Vault!.ForgetOlder();
    }

    // ---- Het profiel van de browsermotor ----

    private static readonly string[] Folders = ["WebView2", "Extensions", "startpagina", "vpn", Path.Combine("onderdelen", "LibreOffice-profiel")];
    // Alleen kopieën van het web: niet bewaren, dat maakt afsluiten snel.
    private static readonly HashSet<string> Throwaway = new(StringComparer.OrdinalIgnoreCase)
        { "Cache", "Code Cache", "GPUCache", "ShaderCache", "GrShaderCache", "GraphiteDawnCache", "DawnGraphiteCache", "DawnWebGPUCache", "DawnCache", "Crashpad", "BrowserMetrics", "component_crx_cache", "extensions_crx_cache", "Safe Browsing", "SmartScreen", "CacheStorage" };

    private static string Archive(string root) => Path.Combine(root, "profiel.fw3");

    /// <summary>Pakt cookies, aanmeldingen en extensies in één versleuteld bestand en wist de leesbare mappen. De motor moet gestopt zijn.</summary>
    public static async Task SealAsync(string root)
    {
        if (Vault is null || !Folders.Any(f => Directory.Exists(Path.Combine(root, f)))) return;
        var archive = Archive(root);
        var key = RandomNumberGenerator.GetBytes(32);
        await using (var writer = new SealedFile.Writer(archive + ".nieuw", key))
        {
            var head = Vault.Protect(key);
            await using (var tar = new TarWriter(writer, TarEntryFormat.Pax, leaveOpen: true))
                foreach (var folder in Folders) await AddAsync(tar, root, new DirectoryInfo(Path.Combine(root, folder)));
            await writer.FinishAsync();
            Write(archive + ".sleutel.nieuw", head);
        }
        // Eerst de sleutel, dan het archief: pas als het archief er staat, telt het.
        File.Move(archive + ".sleutel.nieuw", archive + ".sleutel", overwrite: true);
        File.Move(archive + ".nieuw", archive, overwrite: true);
        foreach (var folder in Folders) Wipe(Path.Combine(root, folder));
    }

    private static async Task AddAsync(TarWriter tar, string root, DirectoryInfo folder)
    {
        if (!folder.Exists || folder.Attributes.HasFlag(FileAttributes.ReparsePoint) || Throwaway.Contains(folder.Name)) return;
        await tar.WriteEntryAsync(new PaxTarEntry(TarEntryType.Directory, Name(root, folder.FullName) + "/"));
        foreach (var file in folder.GetFiles())
        {
            if (file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.Name is "lockfile" || file.Extension is ".pma") continue;
            await using var data = Open(file.FullName);
            if (data is null) continue;
            await tar.WriteEntryAsync(new PaxTarEntry(TarEntryType.RegularFile, Name(root, file.FullName)) { DataStream = data, ModificationTime = file.LastWriteTimeUtc });
        }
        foreach (var inner in folder.GetDirectories()) await AddAsync(tar, root, inner);

        static FileStream? Open(string path)
        {
            for (int i = 0; ; i++)
                try { return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
                catch (FileNotFoundException) { return null; }
                catch (IOException) when (i < 20) { Thread.Sleep(250); }
        }
    }

    private static string Name(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    /// <summary>Zet het profiel terug. Het archief wint altijd: leesbare mappen ernaast zijn dan resten van een afgebroken keer.</summary>
    public static async Task UnsealAsync(string root)
    {
        var archive = Archive(root);
        if (!File.Exists(archive)) return;
        foreach (var folder in Folders) Wipe(Path.Combine(root, folder));
        var key = Unprotect(await File.ReadAllBytesAsync(archive + ".sleutel"));
        await using (var data = SealedFile.OpenRead(archive, key))
        await using (var tar = new TarReader(data))
            while (await tar.GetNextEntryAsync() is { } entry)
            {
                var path = Path.GetFullPath(Path.Combine(root, entry.Name));
                if (!Folders.Any(f => path.StartsWith(Path.GetFullPath(Path.Combine(root, f)), StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException("Het profiel bevat een onverwachte plaats.");
                if (entry.EntryType == TarEntryType.Directory) Directory.CreateDirectory(path);
                else if (entry.EntryType == TarEntryType.RegularFile) await entry.ExtractToFileAsync(path, overwrite: true);
            }
        File.Delete(archive);
        File.Delete(archive + ".sleutel");
    }

    public static bool HasArchive(string root) => File.Exists(Archive(root));

    public static void Wipe(string folder)
    {
        for (int i = 0; Directory.Exists(folder); i++)
            try { Directory.Delete(folder, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { if (i >= 20) throw; Thread.Sleep(250); }
    }
}

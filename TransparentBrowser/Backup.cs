using System.Buffers.Binary;
using System.Formats.Tar;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TransparentBrowser;

/// <summary>Wat er in een back-up zit; te lezen voor je iets terugzet.</summary>
public sealed record BackupInfo(int Version, string Program, DateTime Made, int Files, long Bytes, bool History, int Favorites, int Servers, int Extensions);

/// <summary>
/// Een back-up is één bestand, versleuteld met een eigen wachtwoord. Hij hangt dus niet vast aan deze pc, de TPM of een USB-sleutel.
/// Kop: "FW3B", versie, kosten van scrypt en zout. De kop telt mee in de sleutel; wie eraan knoeit, krijgt het bestand niet open.
/// </summary>
public static class Backup
{
    public const string Extension = ".fw3back";
    private const int SaltSize = 32, HeadSize = 4 + 1 + 4 + SaltSize, MostCost = 1 << 20;
    private const string Staging = "herstel";
    private static readonly byte[] Magic = "FW3B"u8.ToArray();
    // Naam in de back-up, en of het bestand zonder slot door Windows beschermd wordt.
    private static readonly (string Name, bool Sensitive)[] Loose = [("settings.json", false), ("permissions.json", false), ("filters/eigen-filters.txt", false), ("geschiedenis.dat", true), ("ssh.dat", true), ("vpn.dat", true), (VpnBook.FileName, true), ("wachtwoorden.dat", true)];
    private static readonly string[] Plain = ["startpagina/achtergrond.jpg"];

    private sealed record Kept(string Name, DateTime Added, string From, long Size);

    private static byte[] KeyOf(string password, byte[] head)
    {
        int cost = BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(5));
        if (cost < 1 << 10 || cost > MostCost || !int.IsPow2(cost)) throw new InvalidDataException("This is not a valid backup.");
        var root = Scrypt.Derive(Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormKC)), head[(HeadSize - SaltSize)..], cost, 8, 1, 32);
        try { return HKDF.DeriveKey(HashAlgorithmName.SHA256, root, 32, head, "FreeW3 back-up"u8.ToArray()); }
        finally { CryptographicOperations.ZeroMemory(root); }
    }

    // ---- Maken ----

    /// <summary>Maakt de back-up, leest hem helemaal na en zet hem pas dan op zijn plaats.</summary>
    public static async Task<BackupInfo> MakeAsync(string root, FileStore store, string target, string password, bool history, bool files, string program, IProgress<double>? progress, CancellationToken stop, int cost = Vault.Cost)
    {
        var head = new byte[HeadSize];
        Magic.CopyTo(head, 0);
        head[4] = 1;
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(5), cost);
        RandomNumberGenerator.Fill(head.AsSpan(HeadSize - SaltSize));
        var key = KeyOf(password, head);
        var temporary = target + ".tmp";
        try
        {
            var kept = files ? store.Files.ToList() : [];
            var parts = new List<(string Name, byte[] Data)>();
            foreach (var (name, sensitive) in Loose)
                if ((history || name != "geschiedenis.dat") && File.Exists(Path.Combine(root, name)))
                {
                    var data = File.ReadAllBytes(Path.Combine(root, name));
                    parts.Add((name, sensitive ? Secrets.Unprotect(data) : Secrets.Uncover(data)));
                }
            var settings = parts.FirstOrDefault(p => p.Name == "settings.json").Data is { } json ? JsonSerializer.Deserialize<BrowserSettings>(json) : null;
            var book = parts.FirstOrDefault(p => p.Name == "ssh.dat").Data is { } ssh ? JsonSerializer.Deserialize<SshBook>(ssh) : null;
            var info = new BackupInfo(1, program, DateTime.Now, kept.Count, kept.Sum(f => f.Size), history, settings?.Favorites.Count ?? 0, book?.Servers.Count ?? 0, settings?.Extensions.Count ?? 0);
            long done = 0, all = Math.Max(1, info.Bytes) * 2; // Schrijven en nalezen.
            await using (var writer = new SealedFile.Writer(temporary, key, head))
            {
                await using (var tar = new TarWriter(writer, TarEntryFormat.Pax, leaveOpen: true))
                {
                    async Task Put(string name, Stream data) { await using (data) await tar.WriteEntryAsync(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = data }, stop); }
                    await Put("info.json", new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(info)));
                    foreach (var (name, data) in parts) await Put(name, new MemoryStream(data));
                    foreach (var name in Plain) if (File.Exists(Path.Combine(root, name))) await Put(name, File.OpenRead(Path.Combine(root, name)));
                    var extensions = Path.Combine(root, "Extensions");
                    if (Directory.Exists(extensions))
                        foreach (var file in Directory.EnumerateFiles(extensions, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                            await Put("Extensions/" + Path.GetRelativePath(extensions, file).Replace('\\', '/'), new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                    await Put("bestanden.json", new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(kept.Select(f => new Kept(f.Name, f.Added, f.From, f.Size)))));
                    for (int i = 0; i < kept.Count; i++)
                    {
                        await Put($"bestanden/{i}", new Counted(store.Open(kept[i]), n => progress?.Report((double)(done += n) / all), stop));
                    }
                }
                await writer.FinishAsync();
            }
            // Nalezen: elk stuk moet kloppen, anders heb je niets aan de back-up.
            long half = Math.Max(1, info.Bytes);
            await Task.Run(() =>
            {
                using var data = SealedFile.OpenRead(temporary, key, HeadSize);
                var buffer = new byte[1 << 20];
                for (long read = 0; data.Read(buffer) is > 0 and var n;) { stop.ThrowIfCancellationRequested(); read += n; progress?.Report(.5 + .5 * Math.Min(1, (double)read / Math.Max(half, data.Length))); }
            }, stop);
            File.Move(temporary, target, overwrite: true);
            return info;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            try { File.Delete(temporary); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    // ---- Lezen ----

    /// <returns>De sleutel en wat erin zit, of null als het wachtwoord niet klopt.</returns>
    public static (byte[] Key, BackupInfo Info)? Open(string path, string password)
    {
        var head = new byte[HeadSize];
        using (var file = File.OpenRead(path))
            if (file.ReadAtLeast(head, HeadSize, throwOnEndOfStream: false) < HeadSize || !head.AsSpan(0, 4).SequenceEqual(Magic)) throw new InvalidDataException("This is not a FreeW3 backup.");
        if (head[4] != 1) throw new InvalidDataException("This backup comes from a newer FreeW3. Update FreeW3 first.");
        var key = KeyOf(password, head);
        using var data = SealedFile.OpenRead(path, key, HeadSize);
        try { data.ReadExactly(new byte[1]); data.Position = 0; } // Alleen het eerste stuk: klopt dat niet, dan is het bijna altijd het wachtwoord.
        catch (InvalidDataException) { return null; }
        using var tar = new TarReader(data);
        if (tar.GetNextEntry() is not { Name: "info.json", DataStream: { } first }) throw new InvalidDataException("The backup is incomplete.");
        return (key, JsonSerializer.Deserialize<BackupInfo>(first) ?? throw new InvalidDataException("The backup is incomplete."));
    }

    // ---- Terugzetten ----

    /// <summary>
    /// Leest eerst alles na. Bestanden komen erbij in de container; instellingen en de rest liggen klaar tot de volgende start.
    /// Mislukt het onderweg, dan is er niets veranderd.
    /// </summary>
    /// <returns>Hoeveel bestanden erbij kwamen. Wat er al stond, met dezelfde datum en grootte, telt niet mee; de naam kan ondertussen gewijzigd zijn.</returns>
    public static async Task<int> RestoreAsync(string root, FileStore store, string path, byte[] key, IProgress<double>? progress, CancellationToken stop)
    {
        var folder = Path.Combine(root, Staging);
        Secrets.Wipe(folder);
        var added = new List<StoredFile>();
        try
        {
            await using var data = SealedFile.OpenRead(path, key, HeadSize);
            await Task.Run(() => { var buffer = new byte[1 << 20]; long read = 0; while (data.Read(buffer) is > 0 and var n) { stop.ThrowIfCancellationRequested(); progress?.Report(.5 * (read += n) / Math.Max(1, data.Length)); } }, stop);
            data.Position = 0;
            var before = store.Files.Select(f => (f.Added, f.Size)).ToHashSet();
            List<Kept> kept = [];
            await using var tar = new TarReader(data);
            while (await tar.GetNextEntryAsync(copyData: false, stop) is { } entry)
            {
                progress?.Report(.5 + .5 * data.Position / Math.Max(1, data.Length));
                if (entry.EntryType != TarEntryType.RegularFile) throw new InvalidDataException("The backup contains something unexpected.");
                var content = entry.DataStream ?? Stream.Null;
                if (entry.Name == "info.json") continue;
                if (entry.Name == "bestanden.json") { kept = await JsonSerializer.DeserializeAsync<List<Kept>>(content, cancellationToken: stop) ?? []; continue; }
                if (entry.Name.StartsWith("bestanden/"))
                {
                    if (!int.TryParse(entry.Name[10..], out int number) || number < 0 || number >= kept.Count) throw new InvalidDataException("The backup contains something unexpected.");
                    var file = kept[number];
                    if (!before.Contains((file.Added, file.Size))) added.Add(await store.AddAsync(content, file.Name, file.From, stop, file.Added));
                    continue;
                }
                var loose = Loose.FirstOrDefault(l => l.Name == entry.Name);
                if (loose.Name is null && !Plain.Contains(entry.Name) && !entry.Name.StartsWith("Extensions/")) throw new InvalidDataException("The backup contains something unexpected.");
                var target = Path.GetFullPath(Path.Combine(folder, entry.Name));
                if (!target.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The backup contains something unexpected.");
                using var memory = new MemoryStream();
                await content.CopyToAsync(memory, stop);
                var bytes = memory.ToArray();
                Secrets.Write(target, loose.Name is null ? bytes : loose.Sensitive ? Secrets.Protect(bytes) : Secrets.Cover(bytes));
            }
            stop.ThrowIfCancellationRequested();
            File.WriteAllText(Path.Combine(folder, "klaar"), "");
            return added.Count;
        }
        catch
        {
            if (added.Count > 0) store.Remove(added);
            Secrets.Wipe(folder);
            throw;
        }
    }

    /// <summary>Bij het starten, voor er iets gelezen wordt. Afgebroken? Dan gaat het de volgende keer gewoon verder.</summary>
    public static bool Apply(string root)
    {
        var folder = Path.Combine(root, Staging);
        if (!Directory.Exists(folder)) return false;
        if (!File.Exists(Path.Combine(folder, "klaar"))) { Secrets.Wipe(folder); return false; } // Nooit afgeraakt.
        if (Directory.Exists(Path.Combine(folder, "Extensions")) && !File.Exists(Path.Combine(folder, "bezig")))
        {
            Secrets.Wipe(Path.Combine(root, "Extensions"));
            File.WriteAllText(Path.Combine(folder, "bezig"), "");
        }
        foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetRelativePath(folder, file);
            if (name is "klaar" or "bezig") continue;
            var target = Path.Combine(root, name);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(file, target, overwrite: true);
        }
        Secrets.Wipe(folder);
        return true;
    }

    /// <summary>Telt mee hoever we zijn en stopt op tijd.</summary>
    private sealed class Counted(Stream inner, Action<int> count, CancellationToken stop) : Stream
    {
        public override int Read(byte[] buffer, int offset, int size) { stop.ThrowIfCancellationRequested(); int n = inner.Read(buffer, offset, size); count(n); return n; }
        public override int Read(Span<byte> buffer) { stop.ThrowIfCancellationRequested(); int n = inner.Read(buffer); count(n); return n; }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) => ValueTask.FromResult(Read(buffer.Span));
        public override bool CanRead => true; public override bool CanSeek => inner.CanSeek; public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int size) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
    }
}

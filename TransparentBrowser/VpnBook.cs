using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace TransparentBrowser;

/// <summary>Een VPN voor een eigen venster: de inhoud van een WireGuard-bestand, of het adres van een proxy.</summary>
public sealed record VpnEntry(string Id, string Name, string Config, string Proxy)
{
    [System.Text.Json.Serialization.JsonIgnore] public string Kind => Proxy.Length > 0 ? "Proxy" : "WireGuard";
    public override string ToString() => $"{Name} ({Kind})"; // Wat een schermlezer voorleest.
}

/// <summary>De VPN's die je naast de gewone bewaart. Er zitten privésleutels in, dus altijd versleuteld.</summary>
public sealed class VpnBook
{
    public const string FileName = "vpns.dat";
    private readonly string _path;
    public List<VpnEntry> Items { get; }

    public VpnBook(string root)
    {
        _path = Path.Combine(root, FileName);
        Items = Secrets.Load<List<VpnEntry>>(_path, out _) ?? [];
    }

    public VpnEntry? Find(string id) => Items.FirstOrDefault(v => v.Id == id);

    /// <exception cref="FormatException">Dit is geen bruikbare VPN.</exception>
    public VpnEntry Add(string name, string config, string proxy)
    {
        if (proxy.Length > 0) VpnRoute.Parse(proxy);
        else if (VpnRoute.ValidateWireGuardText(config) is { } problem) throw new FormatException(problem);
        // Dezelfde sleutel twee keer tegelijk: de server kent er maar één van, en dan vallen ze allebei telkens weg.
        if (Items.FirstOrDefault(v => proxy.Length == 0 && v.Config.Trim() == config.Trim() || proxy.Length > 0 && v.Proxy == proxy) is { } same) throw new FormatException($"You already have this one: {same.Name}.");
        var made = new VpnEntry(Guid.NewGuid().ToString("N"), Free(name), config, proxy);
        Items.Add(made);
        Save();
        return made;
    }

    public void Rename(VpnEntry entry, string name)
    {
        int at = Items.FindIndex(v => v.Id == entry.Id);
        if (at < 0 || name.Trim().Length == 0 || name.Trim() == Items[at].Name) return;
        Items[at] = Items[at] with { Name = Free(name) };
        Save();
    }

    public void Remove(VpnEntry entry) { if (Items.RemoveAll(v => v.Id == entry.Id) > 0) Save(); }

    private string Free(string name)
    {
        name = name.Trim() is { Length: > 0 } given ? given.Length > 40 ? given[..40].Trim() : given : "VPN";
        bool Taken(string n) => Items.Any(v => v.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
        for (int i = 2; ; i++) { if (!Taken(name)) return name; if (!Taken($"{name} ({i})")) return $"{name} ({i})"; }
    }

    private void Save() => Secrets.Write(_path, Secrets.Protect(JsonSerializer.SerializeToUtf8Bytes(Items)));

    /// <summary>De VPN van een favoriet: zijn eigen, of die van de dichtstbijzijnde map. Leeg: gewoon openen.</summary>
    public static string For(Favorite favorite, IReadOnlyDictionary<string, string> folders)
    {
        if (favorite.Vpn.Length > 0) return favorite.Vpn;
        for (var folder = favorite.Folder; folder.Length > 0; folder = folder.Contains(FavoriteBook.Separator) ? folder[..folder.LastIndexOf(FavoriteBook.Separator)] : "")
            if (folders.TryGetValue(folder, out var id) && id.Length > 0) return id;
        return "";
    }

    /// <summary>Zet een favoriet in een map zonder dat hij ongemerkt zijn VPN kwijtraakt. Regelt de map hetzelfde, dan volgt hij de map.</summary>
    /// <param name="want">De gekozen VPN; null: die hij al had.</param>
    public static Favorite Placed(Favorite favorite, string folder, IReadOnlyDictionary<string, string> folders, string? want = null)
    {
        want ??= For(favorite, folders);
        var moved = favorite with { Folder = folder, Vpn = "" };
        return want == For(moved, folders) && favorite.Vpn != want ? moved : moved with { Vpn = want };
    }
}

/// <summary>Alles wat een VPN-venster nodig heeft. Gaat enkel door de verbinding tussen de twee programma's, nooit over schijf of in een opdrachtregel.</summary>
/// <param name="Folder">De naam van de eigen, tijdelijke map.</param>
/// <param name="Filters">De eigen filters; op schijf kunnen die achter het slot zitten.</param>
public sealed record VpnWindowStart(VpnEntry Vpn, string Folder, string Settings, string Url, string Filters = "");

/// <summary>Een bericht tussen het hoofdvenster en een VPN-venster. Achter een bestand volgen Size bytes.</summary>
public sealed record VpnMessage(string Do)
{
    public string Url { get; init; } = "";
    public string Name { get; init; } = "";
    public string From { get; init; } = "";
    public string Key { get; init; } = "";
    public long Size { get; init; }
    public VpnWindowStart? Start { get; init; }
}

/// <summary>De lijn tussen de twee: de gewone in- en uitvoer van het nieuwe programma. Alleen wie het startte, kan erbij.</summary>
public sealed class VpnPipe(Stream input, Stream output)
{
    private const int Largest = 16 * 1024 * 1024;
    private readonly SemaphoreSlim _turn = new(1, 1);

    public async Task SendAsync(VpnMessage message, Stream? body = null, CancellationToken stop = default)
    {
        var text = JsonSerializer.SerializeToUtf8Bytes(message);
        var head = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(head, text.Length);
        await _turn.WaitAsync(stop).ConfigureAwait(false);
        try
        {
            await output.WriteAsync(head, stop).ConfigureAwait(false);
            await output.WriteAsync(text, stop).ConfigureAwait(false);
            if (body is not null) await CopyAsync(body, message.Size, stop).ConfigureAwait(false);
            await output.FlushAsync(stop).ConfigureAwait(false);
        }
        finally { _turn.Release(); }
    }

    /// <summary>Precies zoveel als beloofd. Loopt het lezen mis, dan vullen we aan: anders leest de andere kant het volgende bericht verkeerd.</summary>
    private async Task CopyAsync(Stream body, long size, CancellationToken stop)
    {
        var buffer = new byte[128 * 1024];
        Exception? problem = null;
        for (long left = size; left > 0;)
        {
            int want = (int)Math.Min(left, buffer.Length), read = 0;
            if (problem is null)
                try { read = await body.ReadAsync(buffer.AsMemory(0, want), stop).ConfigureAwait(false); if (read == 0) problem = new EndOfStreamException("The file is shorter than expected."); }
                catch (Exception ex) when (ex is IOException or CryptographicException) { problem = ex; }
            if (problem is not null) { Array.Clear(buffer); read = want; }
            await output.WriteAsync(buffer.AsMemory(0, read), stop).ConfigureAwait(false);
            left -= read;
        }
        // Hierna volgt of het gelukt is: een half bestand mag nooit als heel binnenkomen.
        await output.WriteAsync(new[] { (byte)(problem is null ? 1 : 0) }, stop).ConfigureAwait(false);
        if (problem is not null) { await output.FlushAsync(stop).ConfigureAwait(false); throw problem; }
    }

    /// <returns>null: de andere kant is weg.</returns>
    public async Task<VpnMessage?> ReadAsync(CancellationToken stop = default)
    {
        var head = new byte[4];
        if (await input.ReadAtLeastAsync(head, 4, throwOnEndOfStream: false, stop).ConfigureAwait(false) < 4) return null;
        int length = BinaryPrimitives.ReadInt32LittleEndian(head);
        if (length is <= 0 or > Largest) throw new InvalidDataException("Unexpected message.");
        var text = new byte[length];
        if (await input.ReadAtLeastAsync(text, length, throwOnEndOfStream: false, stop).ConfigureAwait(false) < length) return null;
        try { return JsonSerializer.Deserialize<VpnMessage>(text); }
        catch (JsonException ex) { throw new InvalidDataException("Unexpected message.", ex); }
    }

    /// <summary>De inhoud achter het laatste bericht. Helemaal lezen of Skip vóór het volgende bericht.</summary>
    public BodyStream Body(long size) => new(input, size);

    public sealed class BodyStream(Stream from, long size) : Stream
    {
        private long _left = size;
        private bool _ended;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken stop = default)
        {
            if (buffer.Length == 0) return 0;
            if (_left == 0) { await EndAsync(stop).ConfigureAwait(false); return 0; }
            int read = await from.ReadAsync(buffer[..(int)Math.Min(buffer.Length, _left)], stop).ConfigureAwait(false);
            if (read == 0) throw new EndOfStreamException("The VPN window is gone.");
            _left -= read;
            return read;
        }

        private async Task EndAsync(CancellationToken stop)
        {
            if (_ended) return;
            var mark = new byte[1];
            if (await from.ReadAsync(mark, stop).ConfigureAwait(false) == 0) throw new EndOfStreamException("The VPN window is gone.");
            _ended = true;
            if (mark[0] != 1) throw new IOException("The VPN window could not read this file.");
        }

        /// <summary>Wat niet gelezen werd, eruit halen: daarna begint het volgende bericht.</summary>
        public async Task SkipAsync(CancellationToken stop = default)
        {
            var buffer = new byte[128 * 1024];
            try { while (await ReadAsync(buffer, stop).ConfigureAwait(false) > 0) { } }
            catch (IOException) when (_ended) { }
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken stop) => ReadAsync(buffer.AsMemory(offset, count), stop).AsTask();
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length { get; } = size;
        public override long Position { get => Length - _left; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

/// <summary>Dit programma is zelf een VPN-venster.</summary>
public static class VpnChild
{
    public const string Argument = "--vpn-window";
    /// <summary>In deze map van het hoofdvenster krijgt elk VPN-venster een eigen map. Bij het starten van FreeW3 gaat alles eruit weg.</summary>
    public const string Folders = "vpn-windows";

    public static VpnWindowStart? Start { get; private set; }
    public static VpnPipe? Pipe { get; private set; }

    /// <returns>false: niet door FreeW3 gestart.</returns>
    public static bool Begin(Stream input, Stream output)
    {
        var pipe = new VpnPipe(input, output);
        try { if (Task.Run(() => pipe.ReadAsync()).WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult() is not { Do: "start", Start: { } start } || !Guid.TryParseExact(start.Folder, "N", out _)) return false; else (Start, Pipe) = (start, pipe); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or TimeoutException) { return false; }
        // Wat dit venster op schijf zet, is alleen te lezen zolang het open is: de sleutel staat enkel in het geheugen.
        var key = RandomNumberGenerator.GetBytes(32);
        Secrets.WindowsProtect = data => Seal(key, data);
        Secrets.WindowsUnprotect = data => Unseal(key, data);
        return true;
    }

    internal static byte[] Seal(byte[] key, byte[] data)
    {
        var sealed_ = new byte[1 + 12 + 16 + data.Length];
        sealed_[0] = 1;
        RandomNumberGenerator.Fill(sealed_.AsSpan(1, 12));
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(sealed_.AsSpan(1, 12), data, sealed_.AsSpan(29), sealed_.AsSpan(13, 16));
        return sealed_;
    }

    internal static byte[] Unseal(byte[] key, byte[] data)
    {
        if (data.Length < 29 || data[0] != 1) throw new CryptographicException("This file does not belong to this window.");
        var plain = new byte[data.Length - 29];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(data.AsSpan(1, 12), data.AsSpan(29), data.AsSpan(13, 16), plain);
        return plain;
    }
}

using MonoTorrent;
using MonoTorrent.Client;
using MonoTorrent.Connections;
using MonoTorrent.Connections.Peer;
using MonoTorrent.PieceWriter;
using ReusableTasks;
using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;

namespace TransparentBrowser;

public sealed class SavedTorrent
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Magnet { get; set; } = "";
    public byte[] File { get; set; } = [];
    public byte[] Key { get; set; } = [];
    public DateTime Added { get; set; }
    public bool Paused { get; set; }
}

/// <summary>Wat het tabblad van een torrent toont.</summary>
public sealed record TorrentRow(string Id, string Name, string State, string Done, string Size, string Down, string Up, int Peers)
{
    public override string ToString() => Name;
}

/// <summary>
/// Torrents (MonoTorrent). Onvolledige bestanden staan versleuteld op schijf; klaar gaan ze naar Bestanden. FreeW3 luistert niet op een poort.
/// Met de VPN aan gaat alles door de tunnel, en valt die weg, dan stopt het verkeer: er is geen andere weg.
/// </summary>
public sealed class Torrents : IDisposable
{
    private readonly string _folder;
    private readonly FileStore _files;
    private readonly List<SavedTorrent> _saved;
    private readonly Dictionary<string, TorrentManager> _running = [];
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly HashSet<string> _finishing = [];
    private ClientEngine? _engine;
    private VpnRoute? _route;

    /// <summary>Alleen in tests: ook toestellen op het eigen netwerk als bron toelaten.</summary>
    public bool AllowLocalPeers { get; init; }
    public event Action<StoredFile>? Finished;
    public event Action<string>? Problem;

    public Torrents(string root, FileStore files)
    {
        (_folder, _files) = (Path.Combine(root, "torrents"), files);
        _saved = File.Exists(ListFile) ? JsonSerializer.Deserialize<List<SavedTorrent>>(Secrets.Unprotect(File.ReadAllBytes(ListFile))) ?? [] : [];
        if (Directory.Exists(_folder)) foreach (var folder in Directory.GetDirectories(_folder)) if (_saved.All(t => t.Id != Path.GetFileName(folder))) TryDelete(folder);
    }

    private string ListFile => Path.Combine(_folder, "lijst.dat");
    private void Save() => Secrets.Write(ListFile, Secrets.Protect(JsonSerializer.SerializeToUtf8Bytes(_saved)));
    public bool Any => _saved.Count > 0;
    public bool Running => _engine is not null;

    // ---- Starten en stoppen ----

    public async Task StartAsync(VpnRoute? route, int maxUpload = 0, int maxDownload = 0)
    {
        await _gate.WaitAsync();
        try
        {
            await StopInsideAsync();
            _route = route;
            var settings = new EngineSettingsBuilder
            {
                AllowLocalPeerDiscovery = false, AllowPortForwarding = false, AutoSaveLoadDhtCache = false, AutoSaveLoadFastResume = false, AutoSaveLoadMagnetLinkMetadata = false,
                CacheDirectory = Path.Combine(_folder, "werk"), ListenEndPoints = [], DhtEndPoint = route is null ? new IPEndPoint(IPAddress.Any, 0) : null, // DHT is UDP en kan niet door de tunnel.
                MaximumUploadRate = maxUpload * 1024, MaximumDownloadRate = maxDownload * 1024, MaximumConnections = 80
            };
            var connector = new Connector(this);
            var factories = Factories.Default
                .WithSocketConnectorCreator(() => connector)
                .WithPeerConnectionCreator("ipv4", uri => new SocketPeerConnection(uri, connector)) // Zonder deze twee zouden bronnen buiten de VPN om gaan.
                .WithPeerConnectionCreator("ipv6", uri => new SocketPeerConnection(uri, connector))
                .WithHttpClientCreator(_ => VpnRoute.CreateHttpClient(route))
                .WithPieceWriterCreator(most => new SealedWriter(_folder, KeyOf, most));
            if (route is not null) factories = factories.WithTrackerCreator("udp", _ => throw new NotSupportedException("UDP kan niet door de VPN."));
            _engine = new ClientEngine(settings.ToSettings(), factories);
            foreach (var torrent in _saved.ToList()) await AddInsideAsync(torrent);
        }
        finally { _gate.Release(); }
    }

    public async Task StopAsync()
    {
        await _gate.WaitAsync();
        try { await StopInsideAsync(); } finally { _gate.Release(); }
    }

    private async Task StopInsideAsync()
    {
        if (_engine is not { } engine) return;
        _engine = null;
        _running.Clear();
        try { await engine.StopAllAsync(TimeSpan.FromSeconds(3)); } catch (Exception ex) when (ex is TorrentException or IOException or OperationCanceledException or InvalidOperationException) { }
        engine.Dispose();
    }

    private async Task AddInsideAsync(SavedTorrent saved)
    {
        try
        {
            var folder = Path.Combine(_folder, saved.Id);
            var settings = new TorrentSettingsBuilder { CreateContainingDirectory = false, AllowDht = _route is null, AllowPeerExchange = true, MaximumConnections = 50 }.ToSettings();
            var manager = saved.File.Length > 0 ? await _engine!.AddAsync(await Torrent.LoadAsync(saved.File), folder, settings) : await _engine!.AddAsync(MagnetLink.Parse(saved.Magnet), folder, settings);
            _running[saved.Id] = manager;
            if (!saved.Paused) await manager.StartAsync();
        }
        catch (Exception ex) when (ex is TorrentException or FormatException or IOException or InvalidOperationException) { Problem?.Invoke($"{saved.Name}: {ex.Message}"); }
    }

    // ---- Toevoegen en bedienen ----

    public static bool IsMagnet(string text) => MagnetLink.TryParse(text.Trim(), out _);

    /// <returns>Een foutmelding, of null.</returns>
    public async Task<string?> AddAsync(string magnet, byte[]? file)
    {
        var saved = new SavedTorrent { Id = Guid.NewGuid().ToString("N"), Key = RandomNumberGenerator.GetBytes(32), Added = DateTime.Now };
        string hash;
        if (file is not null)
        {
            if (!Torrent.TryLoad(file, out var torrent)) return "Dit is geen geldig torrent-bestand.";
            (saved.File, saved.Name, hash) = (file, Clean(torrent.Name), torrent.InfoHashes.V1OrV2.ToHex());
        }
        else
        {
            if (!MagnetLink.TryParse(magnet.Trim(), out var link)) return "Dit is geen geldige magneetlink.";
            (saved.Magnet, saved.Name, hash) = (magnet.Trim(), Clean(link.Name ?? "Magneetlink"), link.InfoHashes.V1OrV2.ToHex());
        }
        if (_saved.Any(s => HashOf(s) == hash)) return "Deze torrent staat al in je lijst.";
        await _gate.WaitAsync();
        try
        {
            _saved.Add(saved);
            Save();
            if (_engine is not null) await AddInsideAsync(saved);
        }
        finally { _gate.Release(); }
        return null;
    }

    private static string HashOf(SavedTorrent s) => s.File.Length > 0 ? Torrent.TryLoad(s.File, out var t) ? t.InfoHashes.V1OrV2.ToHex() : "" : MagnetLink.TryParse(s.Magnet, out var m) ? m.InfoHashes.V1OrV2.ToHex() : "";
    private static string Clean(string name) => FileKinds.CleanName(name);

    public async Task PauseAsync(string id, bool pause)
    {
        if (_saved.FirstOrDefault(t => t.Id == id) is not { } saved) return;
        saved.Paused = pause;
        Save();
        if (!_running.TryGetValue(id, out var manager)) return;
        try { if (pause) await manager.StopAsync(TimeSpan.FromSeconds(3)); else await manager.StartAsync(); }
        catch (Exception ex) when (ex is TorrentException or InvalidOperationException) { Problem?.Invoke($"{saved.Name}: {ex.Message}"); }
    }

    public async Task RemoveAsync(string id)
    {
        await _gate.WaitAsync();
        try
        {
            if (_running.Remove(id, out var manager) && _engine is { } engine)
                try { await manager.StopAsync(TimeSpan.FromSeconds(3)); await engine.RemoveAsync(manager); } catch (Exception ex) when (ex is TorrentException or InvalidOperationException) { }
            _saved.RemoveAll(t => t.Id == id);
            Save();
            TryDelete(Path.Combine(_folder, id));
        }
        finally { _gate.Release(); }
    }

    public List<TorrentRow> Rows() => _saved.OrderBy(s => s.Added).Select(s =>
    {
        if (!_running.TryGetValue(s.Id, out var m)) return new TorrentRow(s.Id, s.Name, "staat stil", "", "", "", "", 0);
        var name = m.Torrent is { } t ? Clean(t.Name) : s.Name;
        var state = _finishing.Contains(s.Id) ? "naar Bestanden…" : m.State switch
        {
            TorrentState.Metadata => "gegevens zoeken", TorrentState.Hashing or TorrentState.FetchingHashes => "nakijken", TorrentState.Downloading => m.OpenConnections == 0 ? "bronnen zoeken" : "downloaden",
            TorrentState.Seeding => "klaar", TorrentState.Stopped or TorrentState.Paused => "gepauzeerd", TorrentState.Stopping => "stopt…", TorrentState.Error => $"fout: {m.Error?.Exception.Message}", _ => "start…"
        };
        return new TorrentRow(s.Id, name, state, m.Torrent is null ? "" : $"{m.PartialProgress:0.0}%", m.Torrent is null ? "" : FileKinds.SizeText(m.Torrent.Size), $"{FileKinds.SizeText(m.Monitor.DownloadRate)}/s", $"{FileKinds.SizeText(m.Monitor.UploadRate)}/s", m.OpenConnections);
    }).ToList();

    /// <summary>Elke seconde: wat klaar is, gaat naar Bestanden en verdwijnt uit de lijst.</summary>
    public async Task CheckFinishedAsync()
    {
        foreach (var (id, manager) in _running.Where(r => r.Value is { Complete: true, State: TorrentState.Seeding, Torrent: not null } && _finishing.Add(r.Key)).ToList())
        {
            try
            {
                var saved = _saved.First(t => t.Id == id);
                await manager.StopAsync(TimeSpan.FromSeconds(3));
                foreach (var file in manager.Files.Where(f => f.Length >= 0 && !f.Path.Contains(".pad")))
                {
                    await using var data = SealedWriter.OpenRead(_folder, file.FullPath, saved.Key, file.Length);
                    var added = await _files.AddAsync(data, Path.GetFileName(file.Path.Replace('\\', '/')), "torrent " + saved.Name);
                    Finished?.Invoke(added);
                }
                await RemoveAsync(id);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TorrentException or InvalidOperationException) { Problem?.Invoke($"Overzetten naar Bestanden lukte niet: {ex.Message}"); }
            finally { _finishing.Remove(id); }
        }
    }

    /// <summary>Een bron rechtstreeks opgeven; gebruikt in tests.</summary>
    public async Task AddPeerAsync(string id, string address) { if (_running.TryGetValue(id, out var manager)) await manager.AddPeerAsync(new PeerInfo(new Uri(address))); }
    public IReadOnlyList<SavedTorrent> Saved => _saved;

    private byte[] KeyOf(string id) => _saved.FirstOrDefault(t => t.Id == id)?.Key ?? throw new IOException("Deze torrent is verwijderd.");

    private static void TryDelete(string folder) { try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }

    public void Dispose()
    {
        if (_engine is not { } engine) return;
        _engine = null;
        try { engine.StopAllAsync(TimeSpan.FromSeconds(1)).Wait(1500); } catch (AggregateException) { }
        engine.Dispose();
    }

    private sealed class Connector(Torrents owner) : ISocketConnector
    {
        public async ReusableTask<Socket> ConnectAsync(Uri uri, CancellationToken token)
        {
            // Een vreemde torrent mag niet bij toestellen in je thuisnetwerk aankloppen.
            if (!owner.AllowLocalPeers && Firewall.IsLocal(uri.IdnHost)) throw new SocketException((int)SocketError.AccessDenied);
            try { return await Socks.ConnectAsync(owner._route, uri.IdnHost.Trim('[', ']'), uri.Port, token).ConfigureAwait(false); }
            catch (IOException) { throw new SocketException((int)SocketError.HostUnreachable); }
        }
    }

    /// <summary>
    /// Schrijft stukken versleuteld op hun plaats (AES-256 in tellermodus, met per bestand een eigen teller). De controle op echtheid doet de torrent zelf,
    /// met de hash van elk stuk. Namen op schijf zeggen niets.
    /// </summary>
    public sealed class SealedWriter(string root, Func<string, byte[]> keyOf, int most) : IPieceWriter
    {
        private readonly Dictionary<string, FileStream> _open = [];
        private readonly SemaphoreSlim _lock = new(1, 1);
        public int OpenFiles => _open.Count;
        public int MaximumOpenFiles { get; private set; } = Math.Max(1, most);

        private static (string Id, string Disk, byte[] Start) Place(string root, string fullPath)
        {
            var inside = Path.GetRelativePath(root, fullPath);
            var id = inside.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
            if (id.Length != 32) throw new IOException("Onverwachte plaats van een torrent.");
            var hash = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(inside.Replace('\\', '/')));
            return (id, Path.Combine(root, id, Convert.ToHexString(hash, 0, 16) + ".deel"), hash[16..24]);
        }

        private static void Mask(byte[] key, byte[] start, long offset, Span<byte> data)
        {
            using var aes = Aes.Create();
            aes.Key = key;
            long first = offset / 16;
            int skip = (int)(offset % 16), blocks = (skip + data.Length + 15) / 16;
            var counters = new byte[blocks * 16];
            for (int i = 0; i < blocks; i++) { start.CopyTo(counters, i * 16); BinaryPrimitives.WriteInt64BigEndian(counters.AsSpan(i * 16 + 8), first + i); }
            var stream = aes.EncryptEcb(counters, PaddingMode.None);
            for (int i = 0; i < data.Length; i++) data[i] ^= stream[skip + i];
        }

        private FileStream Open(string disk)
        {
            if (_open.TryGetValue(disk, out var stream)) return stream;
            if (_open.Count >= MaximumOpenFiles) { var oldest = _open.First(); oldest.Value.Dispose(); _open.Remove(oldest.Key); }
            Directory.CreateDirectory(Path.GetDirectoryName(disk)!);
            return _open[disk] = new FileStream(disk, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite, 1);
        }

        public async ReusableTask<int> ReadAsync(ITorrentManagerFile file, long offset, Memory<byte> buffer)
        {
            var (id, disk, start) = Place(root, file.FullPath);
            int read = 0;
            await _lock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!File.Exists(disk)) return 0;
                var stream = Open(disk);
                stream.Position = offset;
                read = await stream.ReadAtLeastAsync(buffer, buffer.Length, false).ConfigureAwait(false);
            }
            finally { _lock.Release(); }
            Mask(keyOf(id), start, offset, buffer.Span[..read]);
            return read;
        }

        public async ReusableTask WriteAsync(ITorrentManagerFile file, long offset, ReadOnlyMemory<byte> buffer)
        {
            var (id, disk, start) = Place(root, file.FullPath);
            var data = buffer.ToArray();
            Mask(keyOf(id), start, offset, data);
            await _lock.WaitAsync().ConfigureAwait(false);
            try { var stream = Open(disk); stream.Position = offset; await stream.WriteAsync(data).ConfigureAwait(false); }
            finally { _lock.Release(); }
        }

        public async ReusableTask CloseAsync(ITorrentManagerFile file)
        {
            var disk = Place(root, file.FullPath).Disk;
            await _lock.WaitAsync().ConfigureAwait(false);
            try { if (_open.Remove(disk, out var stream)) stream.Dispose(); } finally { _lock.Release(); }
        }

        public async ReusableTask FlushAsync(ITorrentManagerFile file)
        {
            var disk = Place(root, file.FullPath).Disk;
            await _lock.WaitAsync().ConfigureAwait(false);
            try { if (_open.TryGetValue(disk, out var stream)) await stream.FlushAsync().ConfigureAwait(false); } finally { _lock.Release(); }
        }

        public ReusableTask<bool> ExistsAsync(ITorrentManagerFile file) => ReusableTask.FromResult(File.Exists(Place(root, file.FullPath).Disk));
        public ReusableTask MoveAsync(ITorrentManagerFile file, string fullPath, bool overwrite) => throw new NotSupportedException();
        public ReusableTask SetMaximumOpenFilesAsync(int maximumOpenFiles) { MaximumOpenFiles = Math.Max(1, maximumOpenFiles); return ReusableTask.CompletedTask; }
        public void Dispose() { foreach (var stream in _open.Values) stream.Dispose(); _open.Clear(); }

        public static Stream OpenRead(string root, string fullPath, byte[] key, long length)
        {
            var (_, disk, start) = Place(root, fullPath);
            return length == 0 && !File.Exists(disk) ? new MemoryStream() : new Reader(disk, key, start);
        }

        private sealed class Reader(string disk, byte[] key, byte[] start) : Stream
        {
            private readonly FileStream _file = new(disk, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            public override int Read(byte[] buffer, int offset, int count)
            {
                long at = _file.Position;
                int read = _file.Read(buffer, offset, count);
                Mask(key, start, at, buffer.AsSpan(offset, read));
                return read;
            }
            public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
            public override long Length => _file.Length; public override long Position { get => _file.Position; set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            protected override void Dispose(bool disposing) { if (disposing) _file.Dispose(); base.Dispose(disposing); }
        }
    }
}

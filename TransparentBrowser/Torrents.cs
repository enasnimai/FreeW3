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
    public int Priority { get; set; }                              // 1: eerst, -1: laatst.
    public bool Forced { get; set; }                               // Buiten de wachtrij om.
    public bool Choose { get; set; }                               // Eerst bestanden kiezen zodra de inhoud van de magneetlink bekend is.
    public string Label { get; set; } = "";
    public Dictionary<int, int> Priorities { get; set; } = [];     // Per bestand; wat er niet in staat, is gewoon.
    public bool Sequential { get; set; }
    public int MaxDown { get; set; }
    public int MaxUp { get; set; }
    public int? SeedAfter { get; set; }                            // null: zoals bij Instellingen.
    public List<string> MoreTrackers { get; set; } = [];
    public List<string> LessTrackers { get; set; } = [];
    public bool Own { get; set; }                                  // Zelf gemaakt: de bestanden zijn van jou en gaan niet naar Bestanden.
    public List<int> Delivered { get; set; } = [];
    public DateTime Done { get; set; }
    public long Down { get; set; }
    public long Up { get; set; }
    public int Seeded { get; set; }                                // Seconden.
}

/// <summary>Wat het tabblad van een torrent toont.</summary>
public sealed record TorrentRow(string Id, string Name, string State, string Done, string Size, string Down, string Up, int Peers)
{
    public int Number { get; init; }
    public string Ratio { get; init; } = "";
    public string Left { get; init; } = "";
    public string Label { get; init; } = "";
    public string Added { get; init; } = "";
    public string Priority { get; init; } = "";
    public TorrentGroup Group { get; init; }
    public override string ToString() => Name;
}

public enum TorrentGroup { Downloading, Sharing, Waiting, Paused, Finished, Problem }
public sealed record TorrentFileRow(int Index, string Name, string Size, string Done, string Priority) { public override string ToString() => Name; }
public sealed record TorrentPeerRow(string Address, string Client, string Has, string Down, string Up, string Traits) { public override string ToString() => $"{Address}  {Client}"; }
public sealed record TorrentTrackerRow(string Address, string State, string Sources) { public override string ToString() => Address; }

/// <summary>
/// Torrents (MonoTorrent). Onvolledige bestanden staan versleuteld op schijf; elk bestand dat klaar is, gaat naar Bestanden.
/// Met de VPN aan gaat alles door de tunnel, en valt die weg, dan stopt het verkeer: er is geen andere weg.
/// </summary>
public sealed class Torrents : IDisposable
{
    private readonly string _folder;
    private readonly FileStore _files;
    private readonly List<SavedTorrent> _saved;
    private readonly Dictionary<string, TorrentManager> _running = [];
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly HashSet<string> _finishing = [], _asked = [], _extended = [];
    private readonly Dictionary<string, (long Down, long Up)> _counted = [];
    private readonly HashSet<string> _halting = [];
    private readonly Dictionary<string, Queue<(long Down, long Up)>> _speeds = [];
    private readonly TorrentOptions _options;
    private ClientEngine? _engine;
    private VpnRoute? _route;
    private IpFilter? _filter;
    private (int, int, bool) _limits;
    private DateTime _lastTick, _lastSave = DateTime.UtcNow;
    private volatile bool _changed;

    /// <summary>Alleen in tests: ook toestellen op het eigen netwerk als bron toelaten.</summary>
    public bool AllowLocalPeers { get; init; }
    public event Action<StoredFile>? Finished;
    public event Action<string>? Problem;
    /// <summary>De inhoud van een magneetlink is bekend; de gebruiker wilde eerst kiezen.</summary>
    public event Action<SavedTorrent>? Choosing;
    /// <summary>De laatste download is klaar.</summary>
    public event Action? AllDone;

    public Torrents(string root, FileStore files, TorrentOptions? options = null)
    {
        (_folder, _files, _options) = (Path.Combine(root, "torrents"), files, options ?? new());
        _saved = File.Exists(ListFile) ? JsonSerializer.Deserialize<List<SavedTorrent>>(Secrets.Unprotect(File.ReadAllBytes(ListFile))) ?? [] : [];
        if (Directory.Exists(_folder)) foreach (var folder in Directory.GetDirectories(_folder)) if (_saved.All(t => t.Id != Path.GetFileName(folder))) TryDelete(folder);
    }

    private string ListFile => Path.Combine(_folder, "lijst.dat");
    public string FilterFile => Path.Combine(_folder, "blokkeerlijst.dat");
    private void Save() { _changed = false; _lastSave = DateTime.UtcNow; Secrets.Write(ListFile, Secrets.Protect(JsonSerializer.SerializeToUtf8Bytes(_saved))); }
    public void Remember() => Save();
    public bool Any => _saved.Count > 0;
    public bool Running => _engine is not null;
    public bool ViaVpn => _route is not null;
    public int Blocked => _filter?.Count ?? 0;
    /// <summary>Is er nog iets aan het binnenkomen?</summary>
    public bool Busy => _running.Any(r => r.Value.State is TorrentState.Downloading or TorrentState.Metadata or TorrentState.Hashing);
    public (long Down, long Up) Speed => _engine is { } e ? (e.TotalDownloadRate, e.TotalUploadRate) : (0, 0);
    public IReadOnlyCollection<(long Down, long Up)> SpeedsOf(string id) => _speeds.TryGetValue(id, out var q) ? q : [];

    // ---- Starten en stoppen ----

    private EngineSettings Settings(VpnRoute? route)
    {
        var (down, up, _) = _options.Limits(DateTime.Now);
        // Binnenkomende verbindingen kunnen niet door de tunnel; met de VPN aan luistert FreeW3 daarom nooit.
        bool listen = route is null && _options.Listen;
        return new EngineSettingsBuilder
        {
            AllowLocalPeerDiscovery = false, AllowPortForwarding = listen && _options.Upnp, AutoSaveLoadDhtCache = false, AutoSaveLoadFastResume = false, AutoSaveLoadMagnetLinkMetadata = false,
            CacheDirectory = Path.Combine(_folder, "werk"),
            ListenEndPoints = listen ? new() { ["ipv4"] = new(IPAddress.Any, _options.Port), ["ipv6"] = new(IPAddress.IPv6Any, _options.Port) } : [],
            DhtEndPoint = route is null && _options.Dht ? new IPEndPoint(IPAddress.Any, 0) : null, // Door de VPN zoekt TorrentSearch in DHT.
            MaximumUploadRate = up * 1024, MaximumDownloadRate = down * 1024, MaximumConnections = _options.MaxConnections, DiskCacheBytes = _options.CacheMb * 1024 * 1024,
            AllowedEncryption = _options.Encryption switch
            {
                0 => [EncryptionType.PlainText, EncryptionType.RC4Header, EncryptionType.RC4Full],
                1 => [EncryptionType.RC4Header, EncryptionType.RC4Full, EncryptionType.PlainText],
                _ => [EncryptionType.RC4Full, EncryptionType.RC4Header]
            }
        }.ToSettings();
    }

    /// <summary>Een voorrangstorrent krijgt meer verbindingen, een lage minder.</summary>
    public static int Share(int normal, int priority) => priority > 0 ? normal * 2 : priority < 0 ? Math.Max(2, normal / 3) : normal;

    private MonoTorrent.Client.TorrentSettings Settings(SavedTorrent saved) => new TorrentSettingsBuilder
    {
        CreateContainingDirectory = false, AllowDht = _route is null && _options.Dht, AllowPeerExchange = _options.Exchange, MaximumConnections = Share(_options.MaxPerTorrent, saved.Priority),
        UploadSlots = Share(_options.UploadSlots, saved.Priority), MaximumDownloadRate = saved.MaxDown * 1024, MaximumUploadRate = saved.MaxUp * 1024
    }.ToSettings();

    public async Task StartAsync(VpnRoute? route)
    {
        await _gate.WaitAsync();
        try
        {
            await StopInsideAsync();
            _route = route;
            LoadFilter();
            var connector = new Connector(this);
            var factories = Factories.Default
                .WithSocketConnectorCreator(() => connector)
                .WithPeerConnectionCreator("ipv4", uri => new SocketPeerConnection(uri, connector)) // Zonder deze twee zouden bronnen buiten de VPN om gaan.
                .WithPeerConnectionCreator("ipv6", uri => new SocketPeerConnection(uri, connector))
                .WithHttpClientCreator(_ => VpnRoute.CreateHttpClient(route))
                .WithPieceWriterCreator(most => new SealedWriter(_folder, KeyOf, most));
            // MonoTorrent geeft WithHttpClientCreator niet door aan zijn trackers: die maken anders hun eigen verbinding, los van de VPN. Daarom allemaal zelf.
            foreach (var kind in (string[])["http", "https"]) factories = factories.WithTrackerCreator(kind, uri => new MonoTorrent.Trackers.Tracker(new MonoTorrent.Connections.Tracker.HttpTrackerConnection(uri, _ => VpnRoute.CreateHttpClient(route), AddressFamily.InterNetwork)));
            if (route is not null) factories = factories.WithTrackerCreator("udp", uri => route.Scheme == "socks5" ? new MonoTorrent.Trackers.Tracker(new TunnelTracker(uri, route)) : throw new NotSupportedException("UDP cannot go through this proxy."));
            _search = route is { Scheme: "socks5" } ? SearchThrough(route) : null;
            _limits = _options.Limits(DateTime.Now);
            _engine = new ClientEngine(Settings(route), factories);
            // Geldt ook voor wie bij ons aanklopt.
            _engine.ConnectionManager.BanPeer += (_, e) => { if (Refuses(e.Peer.ConnectionUri.Host)) e.BanPeer = true; };
            foreach (var torrent in _saved.ToList()) await AddInsideAsync(torrent);
            await QueueInsideAsync();
        }
        finally { _gate.Release(); }
    }

    private bool Refuses(string host) => !AllowLocalPeers && Firewall.IsLocal(host) || _filter?.Blocks(host) == true;

    private void LoadFilter()
    {
        _filter = null;
        if (!_options.UseBlocklist || !File.Exists(FilterFile)) return;
        try { using var data = File.OpenRead(FilterFile); _filter = IpFilter.Parse(data); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { Problem?.Invoke($"The blocklist cannot be read: {ex.Message}"); }
    }

    /// <summary>Kijkt een nieuwe blokkeerlijst na en bewaart ze pas als ze klopt.</summary>
    public int SetFilter(Stream data)
    {
        using var copy = new MemoryStream();
        data.CopyTo(copy);
        copy.Position = 0;
        int count = IpFilter.Parse(copy).Count;
        Directory.CreateDirectory(_folder);
        File.WriteAllBytes(FilterFile, copy.ToArray());
        LoadFilter();
        return count;
    }

    /// <summary>De instellingen zijn gewijzigd: toepassen zonder te herstarten.</summary>
    public async Task ApplyAsync()
    {
        await _gate.WaitAsync();
        try
        {
            LoadFilter();
            if (_engine is null) return;
            _limits = _options.Limits(DateTime.Now);
            await _engine.UpdateSettingsAsync(Settings(_route));
            foreach (var saved in _saved) if (_running.TryGetValue(saved.Id, out var manager)) await manager.UpdateSettingsAsync(Settings(saved));
            _extended.Clear();
            await QueueInsideAsync();
        }
        catch (Exception ex) when (ex is TorrentException or ArgumentException or InvalidOperationException or SocketException) { Problem?.Invoke($"Could not apply: {ex.Message}"); }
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
        Count(0);
        if (_changed) Save();
        _engine = null;
        _running.Clear();
        _counted.Clear();
        _extended.Clear();
        _speeds.Clear();
        _alone.Clear();
        _search = null;
        _searchStop.Cancel();
        _searchStop = new();
        _searched.Clear();
        try { await engine.StopAllAsync(TimeSpan.FromSeconds(3)); } catch (Exception ex) when (ex is TorrentException or IOException or OperationCanceledException or InvalidOperationException) { }
        engine.Dispose();
    }

    private static readonly System.Reflection.EventInfo? MetadataEvent = typeof(TorrentManager).GetEvent("MetadataReceived", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    private async Task AddInsideAsync(SavedTorrent saved)
    {
        try
        {
            var folder = Path.Combine(_folder, saved.Id);
            var manager = saved.File.Length > 0 ? await _engine!.AddAsync(await Torrent.LoadAsync(saved.File), folder, Settings(saved)) : await _engine!.AddAsync(MagnetLink.Parse(saved.Magnet), folder, Settings(saved));
            // Zo hoeft een magneetlink zijn inhoud maar één keer op te zoeken. MonoTorrent zou ze anders leesbaar op schijf zetten.
            if (saved.File.Length == 0) MetadataEvent?.GetAddMethod(true)?.Invoke(manager, [(EventHandler<ReadOnlyMemory<byte>>)((_, data) => { saved.File = data.ToArray(); if (manager.Torrent is { } t) saved.Name = Clean(t.Name); _changed = true; })]);
            await ChooseOrderAsync(manager, saved);
            await PrioritiseAsync(manager, saved);
            _running[saved.Id] = manager;
        }
        catch (Exception ex) when (ex is TorrentException or FormatException or IOException or InvalidOperationException) { Problem?.Invoke($"{saved.Name}: {ex.Message}"); }
    }

    private static Task ChooseOrderAsync(TorrentManager manager, SavedTorrent saved) =>
        manager.ChangePickerAsync(new MonoTorrent.PiecePicking.StandardPieceRequester(new MonoTorrent.PiecePicking.PieceRequesterSettings(allowRandomised: !saved.Sequential, allowRarestFirst: !saved.Sequential)));

    private static async Task PrioritiseAsync(TorrentManager manager, SavedTorrent saved)
    {
        if (!manager.HasMetadata) return;
        for (int i = 0; i < manager.Files.Count; i++) await manager.SetFilePriorityAsync(manager.Files[i], (Priority)saved.Priorities.GetValueOrDefault(i, (int)Priority.Normal));
    }

    // ---- Bekijken terwijl het nog binnenkomt ----

    /// <summary>Een stroom die wacht tot het gevraagde stuk er is; de motor haalt dan eerst wat de speler nodig heeft.</summary>
    public async Task<Stream> PlayAsync(string id, int index)
    {
        var saved = _saved.FirstOrDefault(s => s.Id == id);
        if (saved is null || !_running.TryGetValue(id, out var manager) || !manager.HasMetadata) throw new InvalidOperationException("The contents of this torrent are not known yet. Try again in a moment.");
        if (saved.Paused) await PauseAsync(id, false);
        var file = manager.Files[index];
        if (file.Priority == Priority.DoNotDownload) await PrioritiseAsync(id, new Dictionary<int, int> { [index] = (int)Priority.Normal });
        for (int i = 0; i < 40 && manager.State is TorrentState.Stopped or TorrentState.Stopping or TorrentState.Starting; i++) await Task.Delay(250);
        if (manager.State is TorrentState.Stopped or TorrentState.Stopping or TorrentState.Error) throw new InvalidOperationException("This torrent is not running: it is waiting its turn, or the VPN is off.");
        if (_playing.TryGetValue(id, out var other)) other.Dispose(); // De motor kan per torrent maar één plaats volgen.
        await OrderAsync(manager, () => manager.ChangePickerAsync(new MonoTorrent.PiecePicking.StreamingPieceRequester()));
        if (manager.StreamProvider is not { } provider || manager.State is TorrentState.Stopped or TorrentState.Error) throw new InvalidOperationException("This torrent cannot be played now. Try again in a moment.");
        PlayStream? stream = null;
        stream = new PlayStream(await provider.CreateStreamAsync(file, prebuffer: false), () =>
        {
            if (_playing.TryGetValue(id, out var now) && now == stream) _playing.TryRemove(id, out _);
            // Alles binnen: dan doet de volgorde er niet meer toe, en hoeft het delen niet even te stoppen.
            if (!manager.Complete) _ = Task.Run(async () => { try { await Task.Delay(1500); if (!_playing.ContainsKey(id)) await OrderAsync(manager, () => ChooseOrderAsync(manager, saved)); } catch (Exception ex) when (ex is TorrentException or InvalidOperationException or ObjectDisposedException or OperationCanceledException) { } });
        });
        _playing[id] = stream;
        return stream;
    }

    /// <summary>De motor laat een andere volgorde alleen toe bij een torrent die stilstaat.</summary>
    private async Task OrderAsync(TorrentManager manager, Func<Task> change)
    {
        await _gate.WaitAsync();
        try
        {
            if (_engine is null) return;
            await HaltAsync(manager);
            await change();
            await QueueInsideAsync();
        }
        finally { _gate.Release(); }
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, PlayStream> _playing = new();

    private sealed class PlayStream(Stream inner, Action closed) : Stream
    {
        private readonly CancellationTokenSource _stop = new();
        private int _closed;
        public override bool CanRead => true; public override bool CanSeek => true; public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override int Read(byte[] buffer, int offset, int count)
        {
            // De speler leest op een eigen draad; daar mag wachten.
            try { return inner.ReadAsync(buffer, offset, count, _stop.Token).GetAwaiter().GetResult(); }
            catch (Exception ex) when (ex is OperationCanceledException or TorrentException or InvalidOperationException) { throw new IOException("The torrent was stopped.", ex); }
        }
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing && Interlocked.Exchange(ref _closed, 1) == 0) { _stop.Cancel(); inner.Dispose(); closed(); }
            base.Dispose(disposing);
        }
    }

    // ---- De wachtrij ----

    /// <summary>Wie mag er lopen? Bovenaan de lijst gaat voor. Zuiver rekenwerk, los van de motor.</summary>
    public static HashSet<string> Turn(IEnumerable<SavedTorrent> list, TorrentOptions options, bool stopped, Func<SavedTorrent, bool> shares)
    {
        var turn = new HashSet<string>();
        if (stopped) return turn;
        int downloads = 0, seeds = 0;
        foreach (var t in list.OrderByDescending(t => t.Priority)) // Blijft verder in de volgorde van de lijst.
        {
            if (t.Paused) continue;
            bool done = t.Done != default;
            if (done && !shares(t)) continue;
            if (t.Forced || (done ? seeds < Math.Max(1, options.MaxSeeds) : downloads < Math.Max(1, options.MaxDownloads))) { turn.Add(t.Id); if (!t.Forced) { if (done) seeds++; else downloads++; } }
        }
        return turn;
    }

    private bool Shares(SavedTorrent saved) => (saved.Own ? 2 : saved.SeedAfter ?? _options.SeedAfter) switch
    {
        0 => false,
        1 => !((_options.SeedRatio > 0 && saved.Up * 100 >= SizeOf(saved) * _options.SeedRatio) || (_options.SeedMinutes > 0 && saved.Seeded >= _options.SeedMinutes * 60) || (_options.SeedRatio <= 0 && _options.SeedMinutes <= 0)),
        _ => true
    };

    /// <summary>Hoeveel je van deze torrent wilt hebben.</summary>
    private long SizeOf(SavedTorrent saved) => _running.TryGetValue(saved.Id, out var m) && m.Torrent is not null ? Math.Max(1, m.Files.Where(f => f.Priority != Priority.DoNotDownload).Sum(f => f.Length)) : Math.Max(1, saved.Down);

    private async Task QueueInsideAsync()
    {
        if (_engine is null) return;
        var turn = Turn(_saved, _options, _limits.Item3, Shares);
        foreach (var saved in _saved.ToList())
        {
            if (!_running.TryGetValue(saved.Id, out var manager) || _finishing.Contains(saved.Id)) continue;
            bool run = turn.Contains(saved.Id) && !(saved.Choose && manager.HasMetadata);
            try
            {
                if (run && (manager.State is TorrentState.Stopped or TorrentState.Paused)) await manager.StartAsync();
                else if (!run && manager.State is not (TorrentState.Stopped or TorrentState.Stopping or TorrentState.Error)) await HaltAsync(manager);
            }
            catch (Exception ex) when (ex is TorrentException or InvalidOperationException or OperationCanceledException) { }
        }
    }

    // ---- Toevoegen en bedienen ----

    public static bool IsMagnet(string text) => MagnetLink.TryParse(text.Trim(), out _);

    /// <param name="setup">Keuzes vooraf: bestanden, label, gepauzeerd…</param>
    /// <returns>Een foutmelding, of null.</returns>
    public async Task<string?> AddAsync(string magnet, byte[]? file, Action<SavedTorrent>? setup = null)
    {
        var saved = new SavedTorrent { Id = Guid.NewGuid().ToString("N"), Key = RandomNumberGenerator.GetBytes(32), Added = DateTime.Now, Paused = _options.StartPaused };
        string hash;
        if (file is not null)
        {
            if (!Torrent.TryLoad(file, out var torrent)) return "This is not a valid torrent file.";
            (saved.File, saved.Name, hash) = (file, Clean(torrent.Name), torrent.InfoHashes.V1OrV2.ToHex());
        }
        else
        {
            if (!MagnetLink.TryParse(magnet.Trim(), out var link)) return "This is not a valid magnet link.";
            (saved.Magnet, saved.Name, hash) = (magnet.Trim(), Clean(link.Name ?? "Magnet link"), link.InfoHashes.V1OrV2.ToHex());
        }
        if (_saved.Any(s => HashOf(s) == hash)) return "This torrent is already in your list.";
        setup?.Invoke(saved);
        await _gate.WaitAsync();
        try
        {
            _saved.Add(saved);
            Save();
            if (_engine is not null) { await AddInsideAsync(saved); await QueueInsideAsync(); }
        }
        finally { _gate.Release(); }
        return null;
    }

    private static string HashOf(SavedTorrent s) => s.File.Length > 0 ? Torrent.TryLoad(s.File, out var t) ? t.InfoHashes.V1OrV2.ToHex() : "" : MagnetLink.TryParse(s.Magnet, out var m) ? m.InfoHashes.V1OrV2.ToHex() : "";
    private static string Clean(string name) => FileKinds.CleanName(name);

    public Task PauseAsync(string id, bool pause) => ChangeAsync(id, s => { s.Paused = pause; if (pause) s.Forced = false; });
    public Task ForceAsync(string id) => ChangeAsync(id, s => (s.Paused, s.Forced) = (false, true));

    /// <summary>Wijzigt een torrent en laat de wachtrij opnieuw kiezen.</summary>
    public async Task ChangeAsync(string id, Action<SavedTorrent> change)
    {
        await _gate.WaitAsync();
        try
        {
            if (_saved.FirstOrDefault(t => t.Id == id) is not { } saved) return;
            bool order = saved.Sequential;
            change(saved);
            Save();
            if (_running.TryGetValue(id, out var manager))
            {
                await manager.UpdateSettingsAsync(Settings(saved));
                if (order != saved.Sequential) { await HaltAsync(manager); await ChooseOrderAsync(manager, saved); }
            }
            await QueueInsideAsync();
        }
        catch (Exception ex) when (ex is TorrentException or InvalidOperationException) { Problem?.Invoke(ex.Message); }
        finally { _gate.Release(); }
    }

    /// <summary>De motor zet zijn tellers op nul zodra een torrent stilstaat: vlak ervoor tellen, en daarna opnieuw vanaf nul.</summary>
    private async Task HaltAsync(TorrentManager manager)
    {
        if (manager.State == TorrentState.Stopped) return;
        var id = _running.FirstOrDefault(r => r.Value == manager).Key;
        Count(0);
        if (id is not null) _halting.Add(id); // Niet tellen terwijl de teller terugspringt.
        try
        {
            await manager.StopAsync(TimeSpan.FromSeconds(3));
            if (id is not null && manager.State == TorrentState.Stopped) _counted.Remove(id);
        }
        finally { if (id is not null) _halting.Remove(id); }
    }

    /// <summary>Kiest per bestand: niet, laag, gewoon of hoog.</summary>
    public async Task PrioritiseAsync(string id, IReadOnlyDictionary<int, int> priorities)
    {
        await _gate.WaitAsync();
        try
        {
            if (_saved.FirstOrDefault(t => t.Id == id) is not { } saved) return;
            foreach (var (index, value) in priorities) if (value == (int)Priority.Normal) saved.Priorities.Remove(index); else saved.Priorities[index] = value;
            saved.Choose = false;
            _asked.Remove(id);
            // Kwam er iets bij dat nog niet binnen is, dan is de torrent niet meer klaar.
            if (saved.Done != default && !saved.Own && _running.TryGetValue(id, out var m) && Enumerable.Range(0, m.Files.Count).Any(i => saved.Priorities.GetValueOrDefault(i, 4) != 0 && !saved.Delivered.Contains(i) && !IsPadding(m.Files[i]))) saved.Done = default;
            Save();
            if (_running.TryGetValue(id, out var manager)) await PrioritiseAsync(manager, saved);
            await QueueInsideAsync();
        }
        finally { _gate.Release(); }
    }

    public async Task RemoveAsync(string id)
    {
        await _gate.WaitAsync();
        try
        {
            if (_running.Remove(id, out var manager) && _engine is { } engine)
                try { await HaltAsync(manager); await engine.RemoveAsync(manager); } catch (Exception ex) when (ex is TorrentException or InvalidOperationException) { }
            _saved.RemoveAll(t => t.Id == id);
            _counted.Remove(id); _speeds.Remove(id); _asked.Remove(id); _extended.Remove(id);
            Save();
            TryDelete(Path.Combine(_folder, id));
            await QueueInsideAsync();
        }
        finally { _gate.Release(); }
    }

    /// <summary>Hoger of lager in de wachtrij; int.MinValue is helemaal bovenaan.</summary>
    public async Task MoveAsync(string id, int by)
    {
        await _gate.WaitAsync();
        try
        {
            int at = _saved.FindIndex(t => t.Id == id);
            if (at < 0) return;
            var saved = _saved[at];
            _saved.RemoveAt(at);
            _saved.Insert((int)Math.Clamp((long)at + by, 0, _saved.Count), saved);
            Save();
            await QueueInsideAsync();
        }
        finally { _gate.Release(); }
    }

    /// <summary>Leest alles opnieuw van schijf en vergelijkt het met de torrent.</summary>
    public async Task RecheckAsync(string id)
    {
        await _gate.WaitAsync();
        try
        {
            if (!_running.TryGetValue(id, out var manager) || !manager.HasMetadata) return;
            await HaltAsync(manager);
            await manager.SetNeedsHashCheckAsync();
            await manager.HashCheckAsync(false);
            await QueueInsideAsync();
        }
        catch (Exception ex) when (ex is TorrentException or InvalidOperationException) { Problem?.Invoke($"Could not check: {ex.Message}"); }
        finally { _gate.Release(); }
    }

    /// <summary>Vraagt de trackers en DHT meteen om nieuwe bronnen.</summary>
    public async Task AnnounceAsync(string id)
    {
        if (!_running.TryGetValue(id, out var manager)) return;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            if (manager.CanUseDht) await manager.DhtAnnounceAsync();
            _searched.Remove(id); // Door de VPN: bij de volgende tik.
            await manager.TrackerManager.AnnounceAsync(limit.Token);
        }
        catch (Exception ex) when (ex is TorrentException or InvalidOperationException or OperationCanceledException) { }
    }

    public bool IsPrivate(string id) => _running.TryGetValue(id, out var m) ? m.Torrent?.IsPrivate == true : _saved.FirstOrDefault(t => t.Id == id) is { File.Length: > 0 } s && Torrent.TryLoad(s.File, out var t) && t.IsPrivate;

    public Task ChangeTrackersAsync(string id, IEnumerable<string> add, IEnumerable<string> remove) => ChangeAsync(id, s =>
    {
        foreach (var url in add) { s.LessTrackers.Remove(url); if (!s.MoreTrackers.Contains(url)) s.MoreTrackers.Add(url); }
        foreach (var url in remove) { s.MoreTrackers.Remove(url); if (!s.LessTrackers.Contains(url)) s.LessTrackers.Add(url); }
        _extended.Remove(id);
        _extended.Remove(id + "?");
    });

    /// <summary>Eigen trackers erbij en ongewenste eraf. Een besloten torrent mag alleen zijn eigen trackers gebruiken, dus dat kan pas als de inhoud bekend is.</summary>
    private async Task ExtendAsync(SavedTorrent saved, TorrentManager manager)
    {
        // Zolang de inhoud van een magneetlink niet bekend is, tellen alleen de trackers die je er zelf bij zette: juist dan heb je ze nodig.
        bool known = manager.Torrent is not null;
        if (!_extended.Add(known ? saved.Id : saved.Id + "?") || manager.Torrent?.IsPrivate == true || manager.TrackerManager.Private) return;
        var have = manager.TrackerManager.Tiers.SelectMany(t => t.Trackers).ToList();
        foreach (var tracker in have.Where(t => saved.LessTrackers.Contains(t.Uri.OriginalString))) await manager.TrackerManager.RemoveTrackerAsync(tracker);
        bool more = false;
        foreach (var url in (known ? TorrentOptions.Trackers(_options.ExtraTrackers) : []).Concat(saved.MoreTrackers).Distinct().Where(u => !saved.LessTrackers.Contains(u) && have.All(h => h.Uri.OriginalString != u)))
            try { await manager.TrackerManager.AddTrackerAsync(new Uri(url)); more = true; } catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException) { } // UDP kan niet door elke proxy.
        if (more) _ = AnnounceAsync(saved.Id); // Een nieuwe tracker meteen vragen.
    }

    /// <summary>De trackers van een torrent zoals jij ze wil, ook als hij stilstaat.</summary>
    public List<string> OwnTrackers(string id)
    {
        if (_saved.FirstOrDefault(t => t.Id == id) is not { } s) return [];
        IEnumerable<string> own = s.File.Length > 0 ? Torrent.TryLoad(s.File, out var t) ? t.AnnounceUrls.SelectMany(u => u) : [] : MagnetLink.TryParse(s.Magnet, out var m) ? m.AnnounceUrls ?? [] : [];
        if (!IsPrivate(id)) own = own.Concat(TorrentOptions.Trackers(_options.ExtraTrackers)); // Uit Instellingen, voor elke open torrent.
        return own.Concat(s.MoreTrackers).Distinct().Where(u => !s.LessTrackers.Contains(u)).ToList();
    }

    /// <summary>Vervangt de hele lijst.</summary>
    public Task SetTrackersAsync(string id, IReadOnlyCollection<string> wanted)
    {
        var now = OwnTrackers(id);
        return ChangeTrackersAsync(id, wanted.Except(now), now.Except(wanted));
    }

    // ---- Een eigen torrent ----

    public static async Task<byte[]> MakeAsync(string path, IReadOnlyList<string> trackers, string comment, bool closed, Action<double>? progress, CancellationToken stop)
    {
        var maker = new TorrentCreator(TorrentType.V1Only) { Comment = comment, Private = closed, CreatedBy = "" };
        maker.PieceLength = TorrentCreator.RecommendedPieceSize(new TorrentFileSource(path).Files);
        foreach (var tracker in trackers) maker.Announces.Add([tracker]);
        if (progress is not null) maker.Hashed += (_, e) => progress(e.OverallCompletion);
        return (await maker.CreateAsync(new TorrentFileSource(path), stop)).Encode();
    }

    /// <summary>Deelt eigen bestanden. FreeW3 maakt een versleutelde kopie; het origineel blijft onaangeroerd.</summary>
    public async Task<string?> ShareAsync(byte[] torrent, string path)
    {
        if (_engine is null) return "Torrents are paused. Turn on the VPN first, or allow torrents without a VPN.";
        SavedTorrent? own = null;
        if (await AddAsync("", torrent, s => (s.Own, s.Paused, own) = (true, true, s)) is { } problem) return problem;
        try
        {
            foreach (var file in _running[own!.Id].Files.Where(f => f.Length > 0))
            {
                await using var from = File.OpenRead(File.Exists(path) ? path : Path.Combine(path, file.Path));
                await SealedWriter.ImportAsync(_folder, file.FullPath, own.Key, from);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await RemoveAsync(own!.Id); return ex.Message; }
        await ChangeAsync(own.Id, s => (s.Paused, s.Done) = (false, DateTime.Now));
        return null;
    }

    // ---- Tonen ----

    private static string Rate(long bytes) => bytes == 0 ? "" : $"{FileKinds.SizeText(bytes)}/s";
    private static string Span(double seconds) => seconds switch { < 60 => $"{seconds:0} s", < 3600 => $"{seconds / 60:0} min", < 86400 => $"{(int)(seconds / 3600)} h {(int)(seconds / 60) % 60} min", < 8640000 => $"{(int)(seconds / 86400)} d {(int)(seconds / 3600) % 24} h", _ => "∞" };

    public List<TorrentRow> Rows() => _saved.Select((s, i) =>
    {
        var row = new TorrentRow(s.Id, s.Name, "stopped", "", "", "", "", 0) { Number = i + 1, Label = s.Label, Added = $"{s.Added:dd/MM/yyyy HH:mm}", Priority = s.Priority > 0 ? "high" : s.Priority < 0 ? "low" : "normal", Group = s.Paused ? TorrentGroup.Paused : TorrentGroup.Waiting };
        if (!_running.TryGetValue(s.Id, out var m)) return row;
        bool asks = s.Choose && m.HasMetadata, idle = m.State is TorrentState.Stopped or TorrentState.Paused;
        var (state, group) = _finishing.Contains(s.Id) ? ("to Files…", TorrentGroup.Downloading) : m.State switch
        {
            TorrentState.Error => ($"error: {m.Error?.Exception.Message}", TorrentGroup.Problem),
            _ when asks => ("choose the files", TorrentGroup.Waiting),
            _ when idle && s.Done != default && (s.Paused || !Shares(s)) => ("done", TorrentGroup.Finished),
            _ when idle && s.Paused => ("paused", TorrentGroup.Paused),
            _ when idle => (_limits.Item3 ? "paused by schedule" : "queued", TorrentGroup.Waiting),
            TorrentState.Metadata or TorrentState.Downloading when Lonely(s.Id) => ("no one found yet", TorrentGroup.Downloading),
            TorrentState.Metadata => ("finding contents", TorrentGroup.Downloading), TorrentState.Hashing or TorrentState.FetchingHashes => ("checking", TorrentGroup.Downloading),
            TorrentState.Downloading => (m.OpenConnections == 0 ? "finding peers" : "downloading", TorrentGroup.Downloading),
            TorrentState.Seeding => ("seeding", TorrentGroup.Sharing), TorrentState.Stopping => ("stopping…", TorrentGroup.Paused), _ => ("start…", TorrentGroup.Waiting)
        };
        long size = m.Torrent is null ? 0 : SizeOf(s), down = m.Monitor.DownloadRate;
        double done = m.PartialProgress;
        return row with
        {
            Name = m.Torrent is { } t ? Clean(t.Name) : s.Name, State = state, Group = group, Done = m.Torrent is null ? "" : $"{done:0.0}%", Size = m.Torrent is null ? "" : FileKinds.SizeText(size), Down = Rate(down), Up = Rate(m.Monitor.UploadRate), Peers = m.OpenConnections,
            Ratio = m.Torrent is null ? "" : $"{(double)s.Up / size:0.00}", Left = m.State == TorrentState.Downloading && done < 100 ? down > 0 ? Span(size * (1 - done / 100) / down) : "∞" : ""
        };
    }).ToList();

    // ---- DHT door de VPN ----

    private TorrentSearch? _search;
    private CancellationTokenSource _searchStop = new();
    private Task _searching = Task.CompletedTask;
    private readonly Dictionary<string, DateTime> _searched = [];
    private string _searchProblem = "";
    /// <summary>Voor de tests: andere eerste adressen.</summary>
    public Func<VpnRoute, TorrentSearch> SearchThrough { get; init; } = route => new(route);

    /// <summary>Eén zoektocht tegelijk, en alleen voor wie nog iets nodig heeft. Weinig bronnen: vaker.</summary>
    private void SearchNext()
    {
        if (_search is not { } search || !_options.Dht || !_searching.IsCompleted) return;
        var next = _running.Where(r => r.Value.State is TorrentState.Metadata or TorrentState.Downloading && r.Value.Torrent?.IsPrivate != true)
            .Where(r => !_searched.TryGetValue(r.Key, out var at) || DateTime.UtcNow - at > TimeSpan.FromMinutes(r.Value.OpenConnections < 5 ? 2 : 15))
            .OrderBy(r => _searched.GetValueOrDefault(r.Key)).Select(r => (r.Key, r.Value)).FirstOrDefault();
        if (next.Value is not { } manager) return;
        _searched[next.Key] = DateTime.UtcNow;
        _searching = SearchAsync(search, manager, _searchStop.Token);
    }

    private async Task SearchAsync(TorrentSearch search, TorrentManager manager, CancellationToken stop)
    {
        try
        {
            var hash = manager.InfoHashes.V1OrV2.Truncate().Span.ToArray();
            var found = new List<IPEndPoint>();
            await Task.Run(() => search.FindAsync(hash, peer => { lock (found) found.Add(peer); }, stop), stop);
            _searchProblem = "";
            if (stop.IsCancellationRequested) return;
            foreach (var peer in found) await manager.AddPeerAsync(new PeerInfo(new Uri($"ipv4://{peer}")));
        }
        catch (IOException ex) { _searchProblem = ex.Message; }
        catch (Exception ex) when (ex is OperationCanceledException or TorrentException or InvalidOperationException or SocketException or ObjectDisposedException) { }
    }

    // Sinds wanneer een torrent niemand vindt.
    private readonly Dictionary<string, DateTime> _alone = [];
    public bool Lonely(string id) => _alone.TryGetValue(id, out var since) && DateTime.UtcNow - since > TimeSpan.FromMinutes(1);

    /// <summary>Waarom er niets gebeurt, en wat je eraan kan doen.</summary>
    public static string WhyAlone(bool vpn, bool udp, bool dht, bool freeProton) => "No one with this torrent was found yet. "
        + (freeProton ? "You use a free server of Proton VPN, and those block torrents. FreeW3 cannot change that. Use a VPN that allows torrents, for example a paid Proton VPN plan with a P2P server."
            : vpn && !udp ? "This proxy does not carry UDP, so DHT and udp trackers do not work; only http and https trackers do. Add one under Trackers, or use a WireGuard VPN."
            : dht && vpn ? "Perhaps nobody is sharing it right now, or your VPN blocks torrents: free servers often do. FreeW3 keeps looking."
            : dht ? "Perhaps nobody is sharing it right now. FreeW3 keeps looking." : "DHT is off. Turn it on under Settings, Connection, to find more people.");
    public string WhyAlone(string id) => WhyAlone(_route is not null, _search is not null && _searchProblem.Length == 0, _options.Dht, _route is not null && FreeVpn);
    /// <summary>De VPN is een gratis server van Proton, en die laat geen torrents door.</summary>
    public bool FreeVpn { get; set; }
    /// <summary>Proton zet het land en FREE in de naam van een gratis server, bijvoorbeeld NL-FREE#12.</summary>
    public static bool FreeProton(string text) => System.Text.RegularExpressions.Regex.IsMatch(text, @"\b[A-Z]{2}-FREE\b");

    private static bool IsPadding(ITorrentManagerFile file) => file.Path.Contains(".pad");
    public static readonly (int Value, string Text)[] Levels = [(0, "no"), (2, "low"), (4, "normal"), (8, "high")];

    public List<TorrentFileRow> FilesOf(string id) => _running.TryGetValue(id, out var m) && m.Torrent is not null
        ? m.Files.Select((f, i) => (f, i)).Where(x => !IsPadding(x.f)).Select(x => new TorrentFileRow(x.i, x.f.Path, FileKinds.SizeText(x.f.Length), x.f.Length == 0 ? "100%" : $"{x.f.BitField.PercentComplete:0}%", Levels.FirstOrDefault(l => l.Value == (int)x.f.Priority, Levels[2]).Text)).ToList() : [];

    public async Task<List<TorrentPeerRow>> PeersOfAsync(string id) => _running.TryGetValue(id, out var m)
        ? (await m.GetPeersAsync()).Select(p => new TorrentPeerRow($"{p.Uri.Host}:{p.Uri.Port}", p.ClientApp.Client.ToString(), $"{p.BitField.PercentComplete:0}%", Rate(p.Monitor.DownloadRate), Rate(p.Monitor.UploadRate),
            string.Join(", ", new[] { p.ConnectionDirection == Direction.Incoming ? "connected to you" : "", p.EncryptionType == EncryptionType.PlainText ? "" : "encrypted", p.IsSeeder ? "has everything" : "" }.Where(x => x.Length > 0)))).OrderByDescending(p => p.Has.Length).ToList() : [];

    public List<TorrentTrackerRow> TrackersOf(string id)
    {
        if (!_running.TryGetValue(id, out var m)) return OwnTrackers(id).Select(u => new TorrentTrackerRow(u, "not running", "")).ToList();
        var rows = m.TrackerManager.Tiers.SelectMany(t => t.Trackers.Select(k => new TorrentTrackerRow(k.Uri.OriginalString,
            k.Status switch { MonoTorrent.Trackers.TrackerState.Ok => "working", MonoTorrent.Trackers.TrackerState.Connecting => "connecting…", MonoTorrent.Trackers.TrackerState.Offline => "no response", MonoTorrent.Trackers.TrackerState.InvalidResponse => $"error: {k.FailureMessage}", _ => "not asked yet" },
            t.ScrapeInfo.Values.FirstOrDefault() is var s && s.Complete + s.Incomplete > 0 ? $"{s.Complete} complete, {s.Incomplete} busy" : ""))).ToList();
        rows.Add(new("DHT", m.CanUseDht && _engine?.Settings.DhtEndPoint is not null ? "on" : _search is not null && _options.Dht && m.Torrent?.IsPrivate != true ? _searchProblem.Length > 0 ? $"error: {_searchProblem}" : _search.Answered > 0 ? $"on, through the VPN: {_search.Answered} answers" : "on, through the VPN: no answer yet" : _route is not null && _options.Dht && _search is null ? "not possible through this proxy" : "off", ""));
        rows.Add(new("Peers via peers (PEX)", m.Settings.AllowPeerExchange && m.Torrent?.IsPrivate != true ? "on" : "off", ""));
        return rows;
    }

    /// <summary>Alles over één torrent, als tekst.</summary>
    public async Task<string> AboutAsync(string id)
    {
        if (_saved.FirstOrDefault(t => t.Id == id) is not { } s) return "";
        var lines = new List<string>();
        if (Lonely(id)) lines.AddRange([WhyAlone(id), ""]);
        lines.Add($"Downloaded: {FileKinds.SizeText(s.Down)}    Uploaded: {FileKinds.SizeText(s.Up)}    Time seeded: {Span(s.Seeded)}");
        if (_running.TryGetValue(id, out var m))
        {
            var peers = await m.GetPeersAsync();
            if (m.Torrent is { } t)
            {
                var copies = new int[m.Bitfield.Length];
                foreach (var peer in peers) for (int i = 0; i < copies.Length && i < peer.BitField.Length; i++) if (peer.BitField[i]) copies[i]++;
                int least = copies.Min();
                lines.Add($"Available from connected peers: {least + (double)copies.Count(c => c > least) / copies.Length:0.00} copies");
                lines.Add($"Pieces: {m.Bitfield.TrueCount} of {m.Bitfield.Length}, each {FileKinds.SizeText(t.PieceLength)}    Rejected: {m.HashFails}");
                if (t.IsPrivate) lines.Add("Private torrent: only its own trackers, no DHT.");
                if (t.Comment.Length > 0) lines.Add($"Comment: {t.Comment}");
                if (t.CreatedBy.Length > 0 || t.CreationDate.Year > 1980) lines.Add($"Created: {t.CreationDate:dd/MM/yyyy} {t.CreatedBy}");
            }
            lines.Add($"Peers: {m.OpenConnections} connected, {m.Peers.Available} known");
            lines.Add($"Hash: {m.InfoHashes.V1OrV2.ToHex().ToLowerInvariant()}");
        }
        lines.Add($"Added: {s.Added:dd/MM/yyyy HH:mm}" + (s.Done == default ? "" : $"    Done: {s.Done:dd/MM/yyyy HH:mm}"));
        return string.Join("\n", lines);
    }

    public string MagnetOf(string id)
    {
        if (_saved.FirstOrDefault(t => t.Id == id) is not { } s) return "";
        if (s.Magnet.Length > 0) return s.Magnet;
        if (!Torrent.TryLoad(s.File, out var t)) return "";
        return new MagnetLink(t.InfoHashes, t.Name, t.IsPrivate ? null : t.AnnounceUrls.SelectMany(u => u).ToList()).ToV1String();
    }

    // ---- Elke seconde ----

    private void Count(double seconds)
    {
        foreach (var saved in _saved)
        {
            if (_halting.Contains(saved.Id) || !_running.TryGetValue(saved.Id, out var m)) continue;
            var (down, up) = _counted.GetValueOrDefault(saved.Id);
            var now = (m.Monitor.DataBytesReceived, m.Monitor.DataBytesSent);
            if (now.DataBytesReceived < down || now.DataBytesSent < up) (down, up) = (0, 0); // De motor telt na een nieuwe start weer vanaf nul.
            if (now != (down, up)) { saved.Down += now.DataBytesReceived - down; saved.Up += now.DataBytesSent - up; _counted[saved.Id] = now; _changed = true; }
            if (m.State == TorrentState.Seeding && seconds > 0) { saved.Seeded += (int)Math.Round(seconds); _changed = true; }
            if (m.State is TorrentState.Metadata or TorrentState.Downloading && m.OpenConnections == 0) _alone.TryAdd(saved.Id, DateTime.UtcNow); else _alone.Remove(saved.Id);
            if (seconds > 0) Note(saved.Id, m.Monitor.DownloadRate, m.Monitor.UploadRate);
        }
        if (seconds > 0) Note("", Speed.Down, Speed.Up);
        void Note(string id, long d, long u) { if (!_speeds.TryGetValue(id, out var q)) _speeds[id] = q = new(); q.Enqueue((d, u)); if (q.Count > 300) q.Dequeue(); }
    }

    /// <summary>Elke seconde: wat klaar is, gaat naar Bestanden; de wachtrij en het tijdplan schuiven op.</summary>
    public async Task CheckFinishedAsync()
    {
        if (_engine is null) return;
        var now = DateTime.UtcNow;
        double passed = _lastTick == default ? 1 : Math.Min(5, (now - _lastTick).TotalSeconds);
        _lastTick = now;
        Count(passed);
        if (_limits != _options.Limits(DateTime.Now)) await ApplyAsync();
        SearchNext();
        bool finished = false;
        foreach (var (id, manager) in _running.ToList())
        {
            if (_saved.FirstOrDefault(t => t.Id == id) is not { } saved) continue;
            if (manager.Torrent is null) { await ExtendAsync(saved, manager); continue; }
            if (saved.Choose) { if (_asked.Add(id)) { await QueueAsync(); Choosing?.Invoke(saved); } continue; }
            await ExtendAsync(saved, manager);
            if (saved.Own || saved.Done != default || manager.State is not (TorrentState.Downloading or TorrentState.Seeding)) continue;
            if (!_finishing.Add(id)) continue;
            try
            {
                bool all = true;
                for (int i = 0; i < manager.Files.Count; i++)
                {
                    var file = manager.Files[i];
                    if (saved.Delivered.Contains(i) || file.Priority == Priority.DoNotDownload || IsPadding(file)) continue;
                    if (file.Length > 0 && !file.BitField.AllTrue) { all = false; continue; }
                    if (_engine is { } engine) await engine.DiskManager.FlushAsync(manager);
                    StoredFile added;
                    await using (var data = SealedWriter.OpenRead(_folder, file.FullPath, saved.Key, file.Length)) added = await _files.AddAsync(data, Path.GetFileName(file.Path.Replace('\\', '/')), "torrent " + saved.Name);
                    saved.Delivered.Add(i);
                    Save();
                    Finished?.Invoke(added);
                }
                if (!all || manager.State != TorrentState.Seeding) continue;
                (saved.Done, finished) = (DateTime.Now, true);
                Save();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TorrentException or InvalidOperationException)
            {
                saved.Paused = true; // Anders probeert het elke seconde opnieuw.
                Problem?.Invoke($"Could not move to Files: {ex.Message}");
            }
            finally { _finishing.Remove(id); }
        }
        // Klaar met delen: uit de lijst, tenzij je alles wilt houden.
        foreach (var saved in _saved.Where(s => s.Done != default && !s.Own && !s.Paused && !Shares(s)).ToList())
            if (_options.KeepFinished) { if (_running.TryGetValue(saved.Id, out var m) && m.State != TorrentState.Stopped) await QueueAsync(); } else await RemoveAsync(saved.Id);
        if (finished) { await QueueAsync(); if (_saved.All(s => s.Done != default || s.Paused)) AllDone?.Invoke(); }
        if (_changed && DateTime.UtcNow - _lastSave > TimeSpan.FromMinutes(1)) Save();
    }

    private async Task QueueAsync() { await _gate.WaitAsync(); try { await QueueInsideAsync(); } finally { _gate.Release(); } }

    /// <summary>Een bron rechtstreeks opgeven.</summary>
    public async Task AddPeerAsync(string id, string address) { if (_running.TryGetValue(id, out var manager)) await manager.AddPeerAsync(new PeerInfo(new Uri(address))); }
    public IReadOnlyList<SavedTorrent> Saved => _saved;

    private byte[] KeyOf(string id) => _saved.FirstOrDefault(t => t.Id == id)?.Key ?? throw new IOException("This torrent has been removed.");

    private static void TryDelete(string folder) { try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }

    public void Dispose()
    {
        if (_engine is not { } engine) return;
        Count(0);
        if (_changed) try { Save(); } catch (IOException) { }
        _engine = null;
        _searchStop.Cancel();
        try { engine.StopAllAsync(TimeSpan.FromSeconds(1)).Wait(1500); } catch (AggregateException) { }
        engine.Dispose();
    }

    private sealed class Connector(Torrents owner) : ISocketConnector
    {
        public async ReusableTask<Socket> ConnectAsync(Uri uri, CancellationToken token)
        {
            // Een vreemde torrent mag niet bij toestellen in je thuisnetwerk aankloppen.
            if (owner.Refuses(uri.IdnHost)) throw new SocketException((int)SocketError.AccessDenied);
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
            if (id.Length != 32) throw new IOException("Unexpected location of a torrent.");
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

        /// <summary>Zet een gewoon bestand versleuteld op zijn plaats, om het te delen.</summary>
        public static async Task ImportAsync(string root, string fullPath, byte[] key, Stream from)
        {
            var (_, disk, start) = Place(root, fullPath);
            Directory.CreateDirectory(Path.GetDirectoryName(disk)!);
            await using var to = new FileStream(disk, FileMode.Create, FileAccess.Write);
            var buffer = new byte[1 << 20];
            long at = 0;
            for (int n; (n = await from.ReadAtLeastAsync(buffer, buffer.Length, false)) > 0; at += n) { Mask(key, start, at, buffer.AsSpan(0, n)); await to.WriteAsync(buffer.AsMemory(0, n)); }
        }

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

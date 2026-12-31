using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Security.Cryptography;
using MonoTorrent.BEncoding;
using MonoTorrent.Connections.Tracker;
using MonoTorrent.Trackers;
using ReusableTasks;

namespace TransparentBrowser;

/// <summary>
/// Zoekt in DHT wie een torrent heeft, volledig door de VPN. Een eigen, kleine zoeker: die van MonoTorrent vraagt de namen van de eerste servers aan Windows,
/// en dat gaat buiten de tunnel om. Deze vraagt alleen en biedt niets aan, want door de VPN kan niemand bij ons aankloppen.
/// </summary>
public sealed class TorrentSearch(VpnRoute route)
{
    private sealed record Node(BigInteger Id, string Host, int Port);

    public static readonly (string Host, int Port)[] Doors = [("router.bittorrent.com", 6881), ("dht.transmissionbt.com", 6881), ("router.utorrent.com", 6881), ("dht.libtorrent.org", 25401), ("dht.aelitis.com", 6881)];
    private const int AtOnce = 16, Closest = 16, MostNodes = 160;

    private readonly byte[] _me = RandomNumberGenerator.GetBytes(20);
    private readonly SemaphoreSlim _one = new(1, 1);
    private List<Node> _known = [];

    /// <summary>De eerste adressen, anders dan de gewone. Voor de tests.</summary>
    public (string Host, int Port)[] Start { get; init; } = Doors;
    /// <summary>Hoeveel toestellen de vorige keer antwoordden.</summary>
    public int Answered { get; private set; }

    /// <summary>Zoekt en meldt elk gevonden adres meteen.</summary>
    /// <exception cref="IOException">De VPN laat geen UDP door.</exception>
    public async Task<int> FindAsync(byte[] hash, Action<IPEndPoint> found, CancellationToken stop)
    {
        await _one.WaitAsync(stop);
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(TimeSpan.FromSeconds(45));
            using var udp = await SocksUdp.OpenAsync(route, limit.Token);
            var goal = Number(hash);
            var waiting = new Dictionary<string, (Node Node, DateTime Sent)>(); // Per nummer van een vraag.
            var seen = new HashSet<string>();
            var peers = new HashSet<string>();
            var good = new List<Node>();
            var ahead = new List<Node>();
            int asked = 0;
            void Add(Node node) { if (seen.Add($"{node.Host}:{node.Port}")) ahead.Add(node); }
            foreach (var node in _known) Add(node);
            foreach (var (host, port) in Start) Add(new(goal, host, port)); // Vooraan: van hen kennen we het nummer niet.

            var receive = udp.ReceiveAsync(limit.Token);
            try
            {
                while (true)
                {
                    foreach (var late in waiting.Where(w => DateTime.UtcNow - w.Value.Sent > TimeSpan.FromSeconds(4)).Select(w => w.Key).ToList()) waiting.Remove(late);
                    ahead.Sort((a, b) => (a.Id ^ goal).CompareTo(b.Id ^ goal));
                    // Klaar zodra de dichtste al geantwoord hebben en wie overblijft verder weg zit.
                    var edge = good.Count < Closest ? (BigInteger?)null : good.Select(n => n.Id ^ goal).Order().ElementAt(Closest - 1);
                    while (waiting.Count < AtOnce && ahead.Count > 0 && asked < MostNodes && (edge is null || (ahead[0].Id ^ goal) < edge))
                    {
                        var node = ahead[0];
                        ahead.RemoveAt(0);
                        var number = asked++;
                        var id = new[] { (byte)(number >> 8), (byte)number };
                        waiting[Convert.ToHexString(id)] = (node, DateTime.UtcNow);
                        var question = new BEncodedDictionary
                        {
                            ["a"] = new BEncodedDictionary { ["id"] = new BEncodedString(_me), ["info_hash"] = new BEncodedString(hash) },
                            ["q"] = new BEncodedString("get_peers"), ["ro"] = new BEncodedNumber(1), ["t"] = new BEncodedString(id), ["y"] = new BEncodedString("q")
                        };
                        await udp.SendAsync(node.Host, node.Port, question.Encode(), limit.Token);
                    }
                    if (waiting.Count == 0) break;
                    if (await Task.WhenAny(receive, Task.Delay(500, limit.Token)) != receive) { limit.Token.ThrowIfCancellationRequested(); continue; }
                    var (from, port, message) = await receive;
                    receive = udp.ReceiveAsync(limit.Token);
                    if (Read(message) is not { } answer || !waiting.TryGetValue(answer.Question, out var asker)) continue;
                    // Vroegen we het aan een naam, dan mag het antwoord ook van een nummer komen: niet elke proxy geeft de naam terug.
                    bool byName = !IPAddress.TryParse(asker.Node.Host, out _);
                    if (!byName && (asker.Node.Host != from || asker.Node.Port != port)) continue;
                    waiting.Remove(answer.Question);
                    if (IPAddress.TryParse(from, out _)) good.Add(new(answer.Id, from, port));
                    foreach (var node in answer.Nodes) Add(node);
                    foreach (var peer in answer.Peers) if (peers.Add(peer.ToString())) found(peer);
                }
            }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested) { } // De tijd is om: wat we hebben, telt.
            catch (SocketException) when (good.Count > 0) { } // Het doorgeefluik viel weg; de volgende keer een nieuw.
            catch (SocketException ex) { throw new IOException("The VPN stopped carrying UDP.", ex); }
            finally { _ = receive.ContinueWith(t => t.Exception, TaskScheduler.Default); }
            Answered = good.Count;
            if (good.Count > 0) _known = good.TakeLast(40).ToList();
            return peers.Count;
        }
        finally { _one.Release(); }
    }

    private static BigInteger Number(ReadOnlySpan<byte> id) => new(id, isUnsigned: true, isBigEndian: true);

    private static (string Question, BigInteger Id, List<Node> Nodes, List<IPEndPoint> Peers)? Read(byte[] message)
    {
        // Van een onbekende: alles kan erin staan.
        try
        {
            if (BEncodedValue.Decode(message) is not BEncodedDictionary all || !all.TryGetValue("t", out var t) || t is not BEncodedString question
                || !all.TryGetValue("r", out var r) || r is not BEncodedDictionary answer || !answer.TryGetValue("id", out var i) || i is not BEncodedString { Span.Length: 20 } id) return null;
            var nodes = new List<Node>();
            if (answer.TryGetValue("nodes", out var n) && n is BEncodedString list)
                for (int at = 0; at + 26 <= list.Span.Length && nodes.Count < 32; at += 26)
                    if (Place(list.Span.Slice(at + 20, 6)) is { } place) nodes.Add(new(Number(list.Span.Slice(at, 20)), place.Address.ToString(), place.Port));
            var peers = new List<IPEndPoint>();
            if (answer.TryGetValue("values", out var v) && v is BEncodedList values)
                foreach (var value in values.OfType<BEncodedString>().Take(200))
                    if (value.Span.Length == 6 && Place(value.Span) is { } place) peers.Add(place);
            return (Convert.ToHexString(question.Span), Number(id.Span), nodes, peers);
        }
        catch (Exception ex) when (ex is BEncodingException or ArgumentException or InvalidCastException or OverflowException or FormatException or EndOfStreamException) { return null; }
    }

    private static IPEndPoint? Place(ReadOnlySpan<byte> data)
    {
        int port = data[4] << 8 | data[5];
        return port == 0 || data[0] is 0 or >= 224 ? null : new(new IPAddress(data[..4]), port);
    }
}

/// <summary>Een udp-tracker door de VPN. MonoTorrent praat met een doorgeefluik op deze pc, en dat stuurt alles door de tunnel.</summary>
public sealed class TunnelTracker(Uri uri, VpnRoute route) : ITrackerConnection
{
    public bool CanScrape => true;
    public Uri Uri => uri;

    public async ReusableTask<AnnounceResponse> AnnounceAsync(AnnounceRequest parameters, CancellationToken token)
    {
        try { return await ThroughAsync(async inner => await inner.AnnounceAsync(parameters, token), token); }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException) { return new AnnounceResponse(TrackerState.Offline, failureMessage: ex.Message); }
    }

    public async ReusableTask<ScrapeResponse> ScrapeAsync(ScrapeRequest parameters, CancellationToken token)
    {
        try { return await ThroughAsync(async inner => await inner.ScrapeAsync(parameters, token), token); }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException) { return new ScrapeResponse(TrackerState.Offline, failureMessage: ex.Message); }
    }

    private async Task<T> ThroughAsync<T>(Func<ITrackerConnection, Task<T>> ask, CancellationToken token)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var far = await SocksUdp.OpenAsync(route, token);
        using var near = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        near.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        EndPoint asker = new IPEndPoint(IPAddress.Loopback, 0);
        async Task Out()
        {
            var buffer = new byte[65536];
            while (true)
            {
                var got = await near.ReceiveFromAsync(buffer, SocketFlags.None, new IPEndPoint(IPAddress.Loopback, 0), stop.Token);
                asker = got.RemoteEndPoint;
                await far.SendAsync(uri.IdnHost, uri.Port, buffer.AsMemory(0, got.ReceivedBytes), stop.Token);
            }
        }
        async Task Back()
        {
            while (true)
            {
                var (_, _, message) = await far.ReceiveAsync(stop.Token);
                if (((IPEndPoint)asker).Port != 0) await near.SendToAsync(message, SocketFlags.None, asker, stop.Token);
            }
        }
        var both = Task.WhenAll(Out(), Back());
        try { return await ask(new UdpTrackerConnection(new Uri($"udp://127.0.0.1:{((IPEndPoint)near.LocalEndPoint!).Port}"), AddressFamily.InterNetwork) { RetryDelay = TimeSpan.FromSeconds(5) }); }
        finally
        {
            stop.Cancel();
            _ = both.ContinueWith(t => t.Exception, TaskScheduler.Default);
        }
    }
}

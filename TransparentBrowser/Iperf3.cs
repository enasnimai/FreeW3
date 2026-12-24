using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TransparentBrowser;

/// <summary>Het TCP-deel van het iperf3-protocol, zodat het samenwerkt met iperf3 op een ander toestel.</summary>
public static class Iperf3
{
    private const byte TestStart = 1, TestRunning = 2, TestEnd = 4, ParamExchange = 9, CreateStreams = 10, ExchangeResults = 13, DisplayResults = 14, Done = 16;
    private const byte Denied = 255, ServerError = 254;
    private const int Block = 128 * 1024;

    public sealed record Result(double SentMbps, double ReceivedMbps);

    private sealed class Counter { public long Bytes; }

    public static async Task<Result> ClientAsync(string host, int port, int seconds, int streams, bool download, Action<double> eachSecond, CancellationToken stop)
    {
        var cookie = Encoding.ASCII.GetBytes(RandomNumberGenerator.GetString("abcdefghijklmnopqrstuvwxyz234567", 36) + "\0");
        using var control = await ConnectAsync(host, port, cookie, stop);
        await ExpectAsync(control, ParamExchange, stop);
        var parameters = new Dictionary<string, object>
        {
            ["tcp"] = true, ["omit"] = 0, ["time"] = seconds, ["num"] = 0, ["blockcount"] = 0, ["parallel"] = streams,
            ["len"] = Block, ["pacing_timer"] = 1000, ["client_version"] = "3.16"
        };
        if (download) parameters["reverse"] = true; // iperf3 kijkt alleen of dit veld er staat, niet naar de waarde.
        await WriteJsonAsync(control, parameters, stop);
        await ExpectAsync(control, CreateStreams, stop);
        var sockets = new List<Socket>();
        try
        {
            for (int i = 0; i < streams; i++) sockets.Add(await ConnectAsync(host, port, cookie, stop));
            await ExpectAsync(control, TestStart, stop);
            await ExpectAsync(control, TestRunning, stop);

            using var ending = CancellationTokenSource.CreateLinkedTokenSource(stop);
            var counters = sockets.Select(_ => new Counter()).ToList();
            var work = sockets.Select((s, i) => Task.Run(() => download ? ReceiveAsync(s, counters[i], stop) : SendAsync(s, counters[i], ending.Token))).ToList();
            double took = await WatchAsync(counters, seconds, eachSecond, null, stop);
            ending.Cancel();
            var mine = counters.Select(c => Interlocked.Read(ref c.Bytes)).ToList();
            await SendStateAsync(control, TestEnd, stop);
            await ExpectAsync(control, ExchangeResults, stop);
            await WriteJsonAsync(control, Report(mine, took, sender: !download), stop);
            long theirs = Total(await ReadJsonAsync(control, stop));
            await ExpectAsync(control, DisplayResults, stop);
            await SendStateAsync(control, Done, stop);
            double own = Mbps(mine.Sum(), took), other = Mbps(theirs, took);
            return download ? new(other, own) : new(own, other);
        }
        finally { foreach (var s in sockets) s.Dispose(); }
    }

    /// <summary>Wacht op tests van andere toestellen, tot je stopt.</summary>
    public static async Task ServerAsync(int port, Action<string> onClient, Action<double> eachSecond, Action<string, bool, Result> onResult, CancellationToken stop)
    {
        using var listener = new Socket(SocketType.Stream, ProtocolType.Tcp); // IPv4 en IPv6 samen, als Windows beide heeft.
        try { listener.Bind(new IPEndPoint(listener.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, port)); }
        catch (SocketException) { throw new IOException($"Poort {port} is al in gebruik door een ander programma."); }
        listener.Listen();
        while (true)
        {
            using var control = await listener.AcceptAsync(stop);
            var client = ((IPEndPoint)control.RemoteEndPoint!).Address;
            var name = (client.IsIPv4MappedToIPv6 ? client.MapToIPv4() : client).ToString();
            var sockets = new List<Socket>();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(TimeSpan.FromSeconds(10)); // Een ander programma dat zomaar verbindt, mag de server niet ophouden.
            try
            {
                var cookie = await ReadAsync(control, 37, limit.Token);
                await SendStateAsync(control, ParamExchange, limit.Token);
                var parameters = await ReadJsonAsync(control, limit.Token);
                int Get(string key, int otherwise) => parameters.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : otherwise;
                bool upload = !(parameters.TryGetProperty("reverse", out var r) && r.ValueKind == JsonValueKind.True); // Van de klant naar ons.
                int seconds = Get("time", 10), streams = Get("parallel", 1);
                if (!parameters.TryGetProperty("tcp", out var tcp) || tcp.ValueKind != JsonValueKind.True || streams is < 1 or > 128 || seconds is < 1 or > 3600 || parameters.TryGetProperty("bidirectional", out _))
                {
                    await SendStateAsync(control, Denied, limit.Token);
                    onClient($"{name} vroeg een test die hier niet kan. Alleen TCP, in één richting.");
                    continue;
                }
                onClient($"{name} test nu…");
                await SendStateAsync(control, CreateStreams, limit.Token);
                while (sockets.Count < streams)
                {
                    var s = await listener.AcceptAsync(limit.Token);
                    if ((await ReadAsync(s, 37, limit.Token)).AsSpan().SequenceEqual(cookie)) sockets.Add(s); else s.Dispose();
                }
                limit.CancelAfter(TimeSpan.FromSeconds(seconds + 30));
                await SendStateAsync(control, TestStart, limit.Token);
                await SendStateAsync(control, TestRunning, limit.Token);
                using var ending = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
                var counters = sockets.Select(_ => new Counter()).ToList();
                var work = sockets.Select((s, i) => Task.Run(() => upload ? ReceiveAsync(s, counters[i], ending.Token) : SendAsync(s, counters[i], ending.Token))).ToList();
                double took = await WatchAsync(counters, seconds + 20, eachSecond, ExpectAsync(control, TestEnd, limit.Token), limit.Token);
                var mine = counters.Select(c => Interlocked.Read(ref c.Bytes)).ToList();
                ending.Cancel();
                await SendStateAsync(control, ExchangeResults, limit.Token);
                long theirs = Total(await ReadJsonAsync(control, limit.Token));
                await WriteJsonAsync(control, Report(mine, took, sender: !upload), limit.Token);
                await SendStateAsync(control, DisplayResults, limit.Token);
                await ReadAsync(control, 1, limit.Token);
                double own = Mbps(mine.Sum(), took), other = Mbps(theirs, took);
                onResult(name, upload, upload ? new(other, own) : new(own, other));
            }
            catch (Exception ex) when (!stop.IsCancellationRequested && ex is IOException or SocketException or OperationCanceledException or JsonException or InvalidOperationException)
            {
                onClient($"De test van {name} is afgebroken.");
            }
            finally { foreach (var s in sockets) s.Dispose(); }
        }
    }

    // ---- Protocol ----

    private static double Mbps(long bytes, double seconds) => seconds <= 0 ? 0 : bytes * 8 / seconds / 1e6;

    /// <returns>Hoelang er echt gemeten is.</returns>
    private static async Task<double> WatchAsync(List<Counter> counters, int seconds, Action<double> eachSecond, Task? until, CancellationToken stop)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        long before = 0;
        double last = 0;
        for (int i = 1; i <= seconds; i++)
        {
            var wait = Task.Delay(TimeSpan.FromSeconds(Math.Max(0, i - clock.Elapsed.TotalSeconds)), stop);
            if (await Task.WhenAny(until ?? wait, wait) == until) { await until; break; }
            await wait;
            double now = clock.Elapsed.TotalSeconds;
            long total = counters.Sum(c => Interlocked.Read(ref c.Bytes));
            eachSecond(Mbps(total - before, now - last));
            (before, last) = (total, now);
        }
        return clock.Elapsed.TotalSeconds;
    }

    private static async Task SendAsync(Socket socket, Counter counter, CancellationToken stop)
    {
        var data = new byte[Block];
        RandomNumberGenerator.Fill(data);
        try { while (true) Interlocked.Add(ref counter.Bytes, await socket.SendAsync(data, stop)); }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException) { }
    }

    private static async Task ReceiveAsync(Socket socket, Counter counter, CancellationToken stop)
    {
        var data = new byte[Block];
        try { while (await socket.ReceiveAsync(data, stop) is > 0 and var n) Interlocked.Add(ref counter.Bytes, n); }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException) { }
    }

    private static async Task<Socket> ConnectAsync(string host, int port, byte[] cookie, CancellationToken stop)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(TimeSpan.FromSeconds(6));
            await socket.ConnectAsync(host, port, limit.Token);
            await socket.SendAsync(cookie, stop);
            return socket;
        }
        catch (Exception ex) when (!stop.IsCancellationRequested && ex is SocketException or OperationCanceledException)
        {
            socket.Dispose();
            throw new IOException($"Geen iperf3-server gevonden op {host}, poort {port}. Start daar eerst 'iperf3 -s' en kijk of de firewall de poort doorlaat.");
        }
    }

    private static async Task<byte[]> ReadAsync(Socket socket, int count, CancellationToken stop)
    {
        var data = new byte[count];
        for (int at = 0; at < count;)
        {
            int n = await socket.ReceiveAsync(data.AsMemory(at), stop);
            if (n == 0) throw new IOException("De andere kant heeft de verbinding gesloten.");
            at += n;
        }
        return data;
    }

    private static async Task ExpectAsync(Socket control, byte state, CancellationToken stop)
    {
        byte got = (await ReadAsync(control, 1, stop))[0];
        if (got == state) return;
        if (got == Denied) throw new IOException("De iperf3-server is bezig met een andere test. Probeer het straks opnieuw.");
        throw new IOException(got == ServerError ? "De iperf3-server meldt een fout." : "Onverwacht antwoord van de iperf3-server.");
    }

    private static async Task SendStateAsync(Socket control, byte state, CancellationToken stop) => await control.SendAsync(new[] { state }, stop);

    private static async Task WriteJsonAsync(Socket control, object value, CancellationToken stop)
    {
        var text = JsonSerializer.SerializeToUtf8Bytes(value);
        var size = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(size, text.Length);
        await control.SendAsync((byte[])[.. size, .. text], stop);
    }

    private static async Task<JsonElement> ReadJsonAsync(Socket control, CancellationToken stop)
    {
        int size = BinaryPrimitives.ReadInt32BigEndian(await ReadAsync(control, 4, stop));
        if (size is < 2 or > 1_000_000) throw new IOException("Onverwacht antwoord van de andere kant.");
        using var json = JsonDocument.Parse(await ReadAsync(control, size, stop));
        return json.RootElement.Clone();
    }

    private static object Report(List<long> bytes, double seconds, bool sender) => new Dictionary<string, object>
    {
        ["cpu_util_total"] = 0.0, ["cpu_util_user"] = 0.0, ["cpu_util_system"] = 0.0, ["sender_has_retransmits"] = sender ? 0 : -1,
        // iperf3 nummert zijn stromen 1, 3, 4, 5…
        ["streams"] = bytes.Select((b, i) => new Dictionary<string, object>
        {
            ["id"] = i == 0 ? 1 : i + 2, ["bytes"] = b, ["retransmits"] = -1, ["jitter"] = 0.0, ["errors"] = 0, ["omitted_errors"] = 0,
            ["packets"] = 0, ["omitted_packets"] = 0, ["start_time"] = 0.0, ["end_time"] = seconds
        }).ToList()
    };

    private static long Total(JsonElement report) => report.GetProperty("streams").EnumerateArray().Sum(s => s.GetProperty("bytes").GetInt64());
}

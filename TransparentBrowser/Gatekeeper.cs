using System.Buffers;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace TransparentBrowser;

/// <summary>Eén server waarmee de motor verbinding zocht.</summary>
public sealed class EngineContact(string host)
{
    public string Host { get; } = host;
    public DateTime First { get; } = DateTime.Now;
    public DateTime Last { get; set; } = DateTime.Now;
    public int Count, Refused;
    public long Up, Down;
    /// <summary>Geen enkele pagina vroeg hierom: de motor doet dit zelf, of een site langs een weg die FreeW3 anders niet ziet.</summary>
    public bool ByEngine { get; set; }
    public string Address { get; set; } = "";
    public string Problem { get; set; } = "";
}

/// <summary>
/// De poortwachter. De motor is van Microsoft en gesloten; daarom gaat al haar verkeer langs deze eigen doorgang op de pc zelf (SOCKS5).
/// FreeW3 ziet zo met wie ze praat, ook buiten de pagina's om, en kan dat weigeren. De inhoud blijft versleuteld en onleesbaar, ook voor FreeW3.
/// </summary>
public sealed class Gatekeeper : IDisposable
{
    /// <summary>Hoe het verkeer naar buiten gaat. Closed: de VPN hoort aan te staan, maar werkt niet.</summary>
    public readonly record struct Exit(bool Closed, VpnRoute? Route);

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Func<Exit> _exit;
    private readonly Func<string, bool> _denied;
    private readonly ConcurrentDictionary<string, EngineContact> _contacts = new();
    private readonly ConcurrentDictionary<Socket, (string Host, Socket Server)> _live = new();
    private readonly ConcurrentDictionary<string, byte> _asked = new(), _opened = new(), _public = new(), _private = new();

    /// <summary>Een server voor het eerst gezien. Komt niet van de schermdraad.</summary>
    public event Action<EngineContact>? Seen;
    /// <summary>Een site die je zelf opende, staat op je thuisnetwerk. Komt niet van de schermdraad.</summary>
    public event Action<string>? AtHome;
    /// <summary>In de tests: namen opzoeken zonder internet.</summary>
    public Func<string, CancellationToken, Task<IPAddress[]>> Resolve { get; init; } = Dns.GetHostAddressesAsync;

    public int Port { get; }

    /// <param name="exit">Wordt bij elke verbinding opnieuw gevraagd, zodat de VPN nooit stil wegvalt.</param>
    /// <param name="denied">Mag de motor niet met deze server praten?</param>
    public Gatekeeper(Func<Exit> exit, Func<string, bool> denied)
    {
        (_exit, _denied) = (exit, denied);
        _listener.Start(256);
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = ListenAsync();
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        Close(_ => true); // Niets mag via de oude weg doorlopen.
    }

    /// <summary>Na een nieuwe keuze: ook wat al openstond en nu niet meer mag, stopt meteen.</summary>
    public void Recheck() => Close(_denied);

    private void Close(Func<string, bool> which)
    {
        foreach (var (client, (host, server)) in _live) if (which(host)) { client.Dispose(); server.Dispose(); }
    }

    public IReadOnlyList<EngineContact> Contacts => _contacts.Values.OrderByDescending(c => c.Last).ToList();
    public EngineContact? Of(string host) => _contacts.GetValueOrDefault(Clean(host));
    public void Forget() => _contacts.Clear();

    /// <summary>Een pagina vraagt iets aan deze server.</summary>
    public void Asked(string host) { if (_asked.Count > 5000) _asked.Clear(); host = Clean(host); _asked[host] = 0; if (_contacts.TryGetValue(host, out var contact)) contact.ByEngine = false; } // Soms verbindt de motor al net vóór de pagina erom vraagt.
    /// <summary>Deze site koos je zelf (adresbalk, favoriet, startpagina): die mag op je thuisnetwerk staan. Een link of omleiding van een website telt niet.</summary>
    public void Opened(string host) { if (_opened.Count > 5000) _opened.Clear(); _opened[Clean(host)] = 0; Asked(host); }
    /// <summary>Je zit op een ander netwerk: een naam mag nu elders uitkomen.</summary>
    public void NetworkChanged() { _public.Clear(); _private.Clear(); }

    /// <summary>Staat deze site op je eigen netwerk?</summary>
    public bool IsAtHome(string host) => Firewall.IsLocal(host) || _private.ContainsKey(Clean(host));

    private static string Clean(string host) => host.Trim('[', ']').TrimEnd('.').ToLowerInvariant();

    private async Task ListenAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            Socket client;
            try { client = await _listener.AcceptSocketAsync(_stop.Token).ConfigureAwait(false); }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { return; }
            catch (SocketException) { if (_stop.IsCancellationRequested) return; await Task.Delay(50).ConfigureAwait(false); continue; }
            _ = Task.Run(() => ServeAsync(client));
        }
    }

    private async Task ServeAsync(Socket client)
    {
        using (client)
            try
            {
                client.NoDelay = true;
                using var hurry = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                hurry.CancelAfter(TimeSpan.FromSeconds(60));
                var greeting = await ReadAsync(client, 2, hurry.Token).ConfigureAwait(false);
                if (greeting[0] != 5) return;
                if (!(await ReadAsync(client, greeting[1], hurry.Token).ConfigureAwait(false)).Contains((byte)0)) { await client.SendAsync(new byte[] { 5, 255 }, hurry.Token).ConfigureAwait(false); return; }
                await client.SendAsync(new byte[] { 5, 0 }, hurry.Token).ConfigureAwait(false);
                var head = await ReadAsync(client, 4, hurry.Token).ConfigureAwait(false);
                string? host = head[3] switch
                {
                    1 => new IPAddress(await ReadAsync(client, 4, hurry.Token).ConfigureAwait(false)).ToString(),
                    4 => new IPAddress(await ReadAsync(client, 16, hurry.Token).ConfigureAwait(false)).ToString(),
                    3 => Encoding.ASCII.GetString(await ReadAsync(client, (await ReadAsync(client, 1, hurry.Token).ConfigureAwait(false))[0], hurry.Token).ConfigureAwait(false)),
                    _ => null
                };
                if (host is not { Length: > 0 }) { await AnswerAsync(client, 8).ConfigureAwait(false); return; }
                var end = await ReadAsync(client, 2, hurry.Token).ConfigureAwait(false);
                if (head[1] != 1) { await AnswerAsync(client, 7).ConfigureAwait(false); return; } // Alleen gewone verbindingen.
                host = Clean(host);
                if (host.EndsWith(".transparentbrowser.internal", StringComparison.Ordinal)) { await AnswerAsync(client, 2).ConfigureAwait(false); return; } // Onze eigen pagina's: die komen nooit van het net.
                var contact = Note(host);
                Socket server;
                try { server = await ConnectAsync(host, end[0] << 8 | end[1], contact, hurry.Token).ConfigureAwait(false); }
                catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException)
                {
                    if (_stop.IsCancellationRequested) return;
                    Interlocked.Increment(ref contact.Refused);
                    (byte code, contact.Problem) = ex switch
                    {
                        RefusedException refused => ((byte)2, refused.Message),
                        SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain } => ((byte)4, $"{host} cannot be found. Check the address, or your internet connection."),
                        SocketException { SocketErrorCode: SocketError.ConnectionRefused } => ((byte)5, $"{host} refuses the connection."),
                        OperationCanceledException => ((byte)4, $"{host} does not answer."),
                        _ => ((byte)3, $"{host} cannot be reached: {ex.Message}")
                    };
                    await AnswerAsync(client, code).ConfigureAwait(false);
                    return;
                }
                using (server)
                {
                    contact.Problem = "";
                    _live[client] = (host, server);
                    try
                    {
                        if (_stop.IsCancellationRequested || _denied(host)) return; // Net in die tussentijd geweigerd.
                        await AnswerAsync(client, 0).ConfigureAwait(false);
                        await Task.WhenAll(PumpAsync(client, server, n => Interlocked.Add(ref contact.Up, n)), PumpAsync(server, client, n => Interlocked.Add(ref contact.Down, n))).ConfigureAwait(false);
                    }
                    finally { _live.TryRemove(client, out _); }
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { } // De motor of de server hing op.
    }

    private EngineContact Note(string host)
    {
        if (_contacts.Count > 3000) _contacts.Clear();
        bool fresh = false;
        var contact = _contacts.GetOrAdd(host, h => { fresh = true; return new EngineContact(h) { ByEngine = !_asked.ContainsKey(h) }; });
        contact.Last = DateTime.Now;
        Interlocked.Increment(ref contact.Count);
        if (fresh) Seen?.Invoke(contact);
        return contact;
    }

    private sealed class RefusedException(string message) : IOException(message);

    private async Task<Socket> ConnectAsync(string host, int port, EngineContact contact, CancellationToken stop)
    {
        if (_denied(host)) throw new RefusedException("FreeW3 blocks this server for the engine.");
        var exit = _exit();
        if (exit.Closed) throw new RefusedException("The VPN is on but not connected. Nothing is loaded.");
        if (exit.Route is { } route) { contact.Address = "via the VPN"; return await Socks.ConnectAsync(route, host, port, stop).ConfigureAwait(false); }

        var addresses = IPAddress.TryParse(host, out var literal) ? [literal] : Allowed(host, await Resolve(host, stop).ConfigureAwait(false));
        var socket = await RaceAsync(addresses, port, stop).ConfigureAwait(false);
        contact.Address = ((IPEndPoint)socket.RemoteEndPoint!).Address is { IsIPv4MappedToIPv6: true } mapped ? mapped.MapToIPv4().ToString() : ((IPEndPoint)socket.RemoteEndPoint!).Address.ToString();
        return socket;
    }

    /// <summary>
    /// Een gewone naam die naar je thuisnetwerk wijst, is een bekende truc om bij je router te raken. Dat mag alleen voor een site die je zelf opent
    /// en die niet eerst ergens anders stond, en voor wat bij die site hoort.
    /// </summary>
    private IPAddress[] Allowed(string host, IPAddress[] found)
    {
        if (found.Length == 0) throw new SocketException((int)SocketError.HostNotFound);
        if (found.All(a => a.Equals(IPAddress.Any) || a.Equals(IPAddress.IPv6Any))) throw new RefusedException($"Your DNS server blocks {host}.");
        if (Firewall.IsLocal(host)) return found;
        var inside = found.Where(a => Subnet.IsPrivate(a) || a.Equals(IPAddress.Any) || a.Equals(IPAddress.IPv6Any)).ToArray();
        if (inside.Length < found.Length)
        {
            if (_private.ContainsKey(host)) throw new RefusedException($"{host} was on your home network and now points elsewhere. If you trust that, restart FreeW3.");
            _public[host] = 0;
            return found.Except(inside).ToArray();
        }
        var site = Domains.Registrable(host);
        if (!_public.ContainsKey(host) && (_opened.ContainsKey(host) || _private.Keys.Any(p => Domains.Registrable(p) == site))) { if (_private.TryAdd(host, 0)) AtHome?.Invoke(host); return found; }
        throw new RefusedException($"{host} points to your home network. FreeW3 blocks that, because a website could reach your devices that way. Is it your own device? Type the address yourself and press Enter.");
    }

    /// <summary>Probeert alle adressen kort na elkaar en neemt het eerste dat antwoordt: een kapot IPv6 houdt je zo niet op.</summary>
    private static async Task<Socket> RaceAsync(IPAddress[] addresses, int port, CancellationToken stop)
    {
        var six = addresses.Where(a => a.AddressFamily == AddressFamily.InterNetworkV6).ToList();
        var four = addresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).ToList();
        var order = Enumerable.Range(0, Math.Max(six.Count, four.Count)).SelectMany(i => six.Skip(i).Take(1).Concat(four.Skip(i).Take(1))).Take(8).ToList();
        using var enough = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var running = new List<Task<Socket>>();
        Exception last = new SocketException((int)SocketError.HostUnreachable);
        int next = 0;
        while (next < order.Count || running.Count > 0)
        {
            if (next < order.Count) running.Add(OpenAsync(order[next++], port, enough.Token));
            var pause = next < order.Count ? Task.Delay(250, enough.Token) : null;
            while (running.Count > 0)
            {
                var done = await Task.WhenAny(pause is null ? running : [.. running, pause]).ConfigureAwait(false);
                if (done == pause) break;
                running.Remove((Task<Socket>)done);
                if (done.IsCompletedSuccessfully)
                {
                    enough.Cancel();
                    foreach (var loser in running) _ = loser.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Dispose(); else _ = t.Exception; }, TaskScheduler.Default);
                    return ((Task<Socket>)done).Result;
                }
                last = done.Exception?.InnerException ?? new OperationCanceledException();
                if (next < order.Count) break; // Mislukt: meteen het volgende.
            }
            stop.ThrowIfCancellationRequested();
        }
        throw last;

        static async Task<Socket> OpenAsync(IPAddress address, int port, CancellationToken stop)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try { await socket.ConnectAsync(new IPEndPoint(address, port), stop).ConfigureAwait(false); return socket; }
            catch { socket.Dispose(); throw; }
        }
    }

    private static async Task PumpAsync(Socket from, Socket to, Action<int> count)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(1 << 16);
        try
        {
            for (int n; (n = await from.ReceiveAsync(buffer.AsMemory(), SocketFlags.None).ConfigureAwait(false)) > 0;)
            {
                count(n);
                for (int sent = 0; sent < n;) sent += await to.SendAsync(buffer.AsMemory(sent, n - sent), SocketFlags.None).ConfigureAwait(false);
            }
            to.Shutdown(SocketShutdown.Send); // De andere kant mag nog uitpraten.
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // Afgebroken: dan ook de andere richting stoppen.
            from.Dispose();
            to.Dispose();
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static async Task AnswerAsync(Socket client, byte code) => await client.SendAsync(new byte[] { 5, code, 0, 1, 0, 0, 0, 0, 0, 0 }).ConfigureAwait(false);

    private static async Task<byte[]> ReadAsync(Socket socket, int count, CancellationToken stop)
    {
        var data = new byte[count];
        for (int have = 0; have < count;)
        {
            int n = await socket.ReceiveAsync(data.AsMemory(have), stop).ConfigureAwait(false);
            have += n > 0 ? n : throw new IOException("The connection was closed.");
        }
        return data;
    }
}

/// <summary>Bekende servers van Microsoft waar de motor zelf mee praat.</summary>
/// <summary>Hoe streng FreeW3 voor de motor is. Never: geen enkele stand houdt dit tegen.</summary>
public enum EngineLevel { Normal, Strict, Needed, Never }

/// <summary>Wat er voor de motor dicht is. Een momentopname: de poortwachter leest ze op een andere draad.</summary>
public sealed record EngineRules(EngineLevel Level, bool TelemetryOff, bool SmartScreen, IReadOnlyList<string> Blocked, IReadOnlyList<string> Allowed);

public static class EngineServices
{
    public sealed record Service(string Ending, string Text, bool Telemetry = false, bool Keep = false, EngineLevel From = EngineLevel.Never, bool SmartScreen = false);

    public static readonly Service[] All =
    [
        new("events.data.microsoft.com", "Microsoft usage data (telemetry)", Telemetry: true),
        new("events.data.msn.com", "Microsoft usage data (telemetry)", Telemetry: true),
        new("telemetry.microsoft.com", "Microsoft usage data (telemetry)", Telemetry: true),
        new("config.edge.skype.com", "Microsoft settings and experiments for the engine", From: EngineLevel.Strict),
        new("msedge.api.cdp.microsoft.com", "Safety updates of the engine, such as withdrawn certificates", Keep: true),
        new("dl.delivery.mp.microsoft.com", "Downloads of engine updates", Keep: true),
        new("edgeupdates.microsoft.com", "Version check of the engine", Keep: true),
        new("telem-edge.smartscreen.microsoft.com", "SmartScreen usage data (telemetry)", Telemetry: true),
        new("smartscreen.microsoft.com", "SmartScreen: is this site dangerous?", Keep: true, SmartScreen: true),
        new("smartscreen-prod.microsoft.com", "SmartScreen: is this site dangerous?", Keep: true, SmartScreen: true),
        new("edge.microsoft.com", "Services of the engine, such as extension updates", From: EngineLevel.Needed),
        new("edgeassetservice.azureedge.net", "Extra files for the engine", From: EngineLevel.Strict),
        new("msn.com", "Microsoft"), new("bing.com", "Microsoft"), new("microsoft.com", "Microsoft"), new("live.com", "Microsoft"), new("skype.com", "Microsoft"), new("azureedge.net", "Microsoft cloud"), new("windows.net", "Microsoft cloud")
    ];

    public static Service? Of(string host) => All.FirstOrDefault(s => Under(host, s.Ending));
    /// <summary>Zeker een dienst van de motor zelf. Een ander adres van Microsoft, of in hun cloud, kan ook een site zijn die je bezocht.</summary>
    public static bool IsOwn(string host) => Of(host) is { Text: not ("Microsoft" or "Microsoft cloud") };
    public static bool Under(string host, string ending) => host == ending || host.EndsWith("." + ending, StringComparison.Ordinal);

    /// <summary>Weigert FreeW3 dit voor de motor? Je eigen keuze gaat voor.</summary>
    public static bool Denied(string host, EngineRules rules) => Why(host, rules) != EngineDenial.None;

    /// <summary>Updates van de motor en ingetrokken certificaten houdt geen enkele stand tegen: zonder die twee word je juist minder veilig.</summary>
    public static EngineDenial Why(string host, EngineRules rules)
    {
        if (rules.Allowed.Contains(host)) return EngineDenial.None;
        if (rules.Blocked.Contains(host)) return EngineDenial.You;
        if (Of(host) is not { } service) return EngineDenial.None;
        if (rules.TelemetryOff && service.Telemetry) return EngineDenial.Telemetry;
        // SmartScreen is een eigen keuze in Instellingen; staat het uit, dan heeft de motor daar niets te zoeken.
        if (rules.Level > EngineLevel.Normal && service.SmartScreen && !rules.SmartScreen) return EngineDenial.Level;
        return rules.Level >= service.From ? EngineDenial.Level : EngineDenial.None;
    }
}

public enum EngineDenial { None, You, Telemetry, Level }

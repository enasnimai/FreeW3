using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Authentication;

namespace TransparentBrowser;

/// <summary>
/// Zoekt namen op via een versleutelde verbinding (DNS over HTTPS) in plaats van via Windows. Je provider ziet dan niet meer welke namen je opzoekt.
/// Antwoordt de dienst niet, dan valt FreeW3 nooit stil terug op de gewone weg. Namen van je thuisnetwerk kent alleen je eigen router, dus die blijven daar.
/// </summary>
public sealed class SecureDns : IDisposable
{
    public sealed record Service(string Id, string Name, string Url, string[] Addresses);

    public static readonly Service[] Known =
    [
        new("quad9", "Quad9 (Switzerland, also stops known dangerous sites)", "https://dns.quad9.net/dns-query", ["9.9.9.9", "149.112.112.112", "2620:fe::fe"]),
        new("mullvad", "Mullvad (Sweden)", "https://dns.mullvad.net/dns-query", ["194.242.2.2", "2a07:e340::2"]),
        new("adguard", "AdGuard (Cyprus, also stops ads and trackers)", "https://dns.adguard-dns.com/dns-query", ["94.140.14.14", "94.140.15.15"]),
        new("cloudflare", "Cloudflare (United States)", "https://cloudflare-dns.com/dns-query", ["1.1.1.1", "1.0.0.1", "2606:4700:4700::1111"])
    ];

    /// <summary>De gekozen dienst. Null: Windows zoekt op, zoals vroeger.</summary>
    public static SecureDns? Active { get; private set; }

    /// <param name="choice">Leeg, een bekende naam of een eigen https-adres.</param>
    public static void Use(string choice, IEnumerable<string> home)
    {
        var old = Active;
        Active = Check(choice) is null && choice.Length > 0 ? new SecureDns(choice, home) : null;
        old?.Dispose();
    }

    /// <returns>Wat er mis is met een eigen adres, of null.</returns>
    public static string? Check(string choice) => choice.Length == 0 || Known.Any(k => k.Id == choice)
        || Uri.TryCreate(choice, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.Host.Length > 0 && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0
        ? null : "Use a full https address for your own encrypted DNS, for example https://dns.example.com/dns-query.";

    /// <summary>De weg voor al wat FreeW3 zelf opzoekt.</summary>
    public static Task<IPAddress[]> LookUpAsync(string host, CancellationToken stop) => Active is { } dns ? dns.ResolveAsync(host, stop) : Dns.GetHostAddressesAsync(host, stop);

    private sealed record Kept(IPAddress[] Found, DateTime Until);
    private readonly ConcurrentDictionary<string, Kept> _kept = new();
    private readonly HttpClient _http;
    private readonly Uri _url;
    private readonly HashSet<string> _home;
    public string Name { get; }
    public TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(6);

    /// <param name="handler">Alleen in de tests.</param>
    public SecureDns(string choice, IEnumerable<string> home, HttpMessageHandler? handler = null)
    {
        var known = Known.FirstOrDefault(k => k.Id == choice);
        _url = new Uri(known?.Url ?? choice);
        Name = known?.Name.Split(" (")[0] ?? _url.Host;
        _home = home.Select(Clean).Where(h => h.Length > 0).ToHashSet();
        _http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            UseProxy = false, AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(10), ConnectTimeout = TimeSpan.FromSeconds(5),
            ConnectCallback = async (context, stop) =>
            {
                // De dienst zelf opzoeken kan niet via de dienst. Bekende adressen zitten in FreeW3; het certificaat bewijst wie er antwoordt.
                var found = known is not null ? known.Addresses.Select(IPAddress.Parse).ToArray() : await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, stop).ConfigureAwait(false);
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try { await socket.ConnectAsync(found, context.DnsEndPoint.Port, stop).ConfigureAwait(false); return new NetworkStream(socket, ownsSocket: true); }
                catch { socket.Dispose(); throw; }
            }
        }) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public void Dispose() => _http.Dispose();
    /// <summary>Je zit op een ander netwerk.</summary>
    public void Forget() => _kept.Clear();

    private static string Clean(string host) => host.Trim().Trim('[', ']').TrimStart('*').Trim('.').ToLowerInvariant();

    /// <summary>Kent alleen je eigen netwerk deze naam? Dan gaat de vraag niet naar buiten.</summary>
    public bool StaysHome(string host)
    {
        host = Clean(host);
        return Firewall.IsLocal(host) || host.EndsWith(".test", StringComparison.Ordinal) || _home.Any(h => host == h || host.EndsWith("." + h, StringComparison.Ordinal)) || HostsFile.Has(host);
    }

    public async Task<IPAddress[]> ResolveAsync(string host, CancellationToken stop)
    {
        if (IPAddress.TryParse(host.Trim('[', ']'), out var literal)) return [literal];
        try { host = Clean(new System.Globalization.IdnMapping().GetAscii(host.TrimEnd('.'))); }
        catch (ArgumentException) { throw new SocketException((int)SocketError.HostNotFound); }
        if (StaysHome(host)) return await Dns.GetHostAddressesAsync(host, stop).ConfigureAwait(false);
        if (_kept.TryGetValue(host, out var kept) && kept.Until > DateTime.UtcNow) return kept.Found;

        var asked = await Task.WhenAll(TryAsync(host, "A", stop), TryAsync(host, "AAAA", stop)).ConfigureAwait(false);
        stop.ThrowIfCancellationRequested();
        var records = asked.Where(a => a.Answer is not null).SelectMany(a => a.Answer!.Records).Where(r => r.Type is "A" or "AAAA").ToList();
        if (records.Count == 0)
        {
            // Een echt "bestaat niet" telt; een storing niet, anders lijkt een werkende site verdwenen.
            if (asked.FirstOrDefault(a => a.Problem is not null).Problem is { } problem) throw new IOException($"{Name} (encrypted DNS) {problem} FreeW3 did not look the name up elsewhere. You can choose another service in Settings, Security.");
            throw new SocketException((int)SocketError.HostNotFound);
        }
        var found = records.Select(r => IPAddress.Parse(r.Data)).Distinct().ToArray();
        if (_kept.Count > 3000) _kept.Clear();
        // Ontbreekt de helft door een storing, dan niet lang onthouden.
        var life = asked.Any(a => a.Problem is not null) ? 10u : 3600u;
        life = Math.Min(life, records.Min(r => r.Ttl)); // Nooit langer dan de site zelf vraagt.
        if (life > 0) _kept[host] = new(found, DateTime.UtcNow.AddSeconds(life));
        return found;
    }

    /// <summary>Een dienst hapert wel eens een keer; een tweede poging lost dat bijna altijd op.</summary>
    private async Task<(DnsAnswer? Answer, string? Problem)> TryAsync(string host, string type, CancellationToken stop)
    {
        var first = await OnceAsync(host, type, stop).ConfigureAwait(false);
        if (first.Problem is null || stop.IsCancellationRequested) return first;
        try { await Task.Delay(200, stop).ConfigureAwait(false); } catch (OperationCanceledException) { return first; }
        return await OnceAsync(host, type, stop).ConfigureAwait(false);
    }

    private async Task<(DnsAnswer? Answer, string? Problem)> OnceAsync(string host, string type, CancellationToken stop)
    {
        // Ook voor de inhoud van het antwoord, niet alleen voor het begin ervan.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(Patience);
        stop = limit.Token;
        try
        {
            using var ask = new HttpRequestMessage(HttpMethod.Post, _url) { Version = HttpVersion.Version20, VersionPolicy = HttpVersionPolicy.RequestVersionOrLower, Content = new ByteArrayContent(DnsQuery.Build(0, host, type == "A" ? (ushort)1 : (ushort)28)) };
            ask.Content.Headers.ContentType = new MediaTypeHeaderValue("application/dns-message");
            ask.Headers.Accept.Add(new("application/dns-message"));
            using var answer = await _http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, stop).ConfigureAwait(false);
            if (answer.StatusCode != HttpStatusCode.OK || answer.Content.Headers.ContentType?.MediaType != "application/dns-message") return (null, $"gives an unexpected answer ({(int)answer.StatusCode}).");
            await answer.Content.LoadIntoBufferAsync(65_535, stop).ConfigureAwait(false);
            var parsed = DnsQuery.Parse(await answer.Content.ReadAsByteArrayAsync(stop).ConfigureAwait(false));
            return parsed.Status is "" or "does not exist" ? (parsed, null) : (null, $"could not find {host}: {parsed.Status}.");
        }
        catch (OperationCanceledException) { return (null, "does not answer."); }
        catch (FormatException) { return (new DnsAnswer("does not exist", false, []), null); } // Zo'n naam kan niet bestaan.
        catch (HttpRequestException ex) when (ex.InnerException is AuthenticationException) { return (null, "has a certificate that is not valid. Maybe this network wants you to sign in first, or someone is intercepting the connection."); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or SocketException or ObjectDisposedException or InvalidOperationException) { return (null, "cannot be reached."); }
    }

    /// <summary>Wie in Windows een naam zelf een adres gaf, bijvoorbeeld om iets te blokkeren, houdt dat.</summary>
    private static class HostsFile
    {
        private static readonly string Place = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts");
        private static (DateTime Written, HashSet<string> Names) _read = (default, []);

        public static bool Has(string host)
        {
            try
            {
                var written = File.GetLastWriteTimeUtc(Place);
                if (written != _read.Written)
                    _read = (written, File.ReadLines(Place).SelectMany(l => l.Split('#')[0].Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries).Skip(1)).Select(n => n.ToLowerInvariant()).ToHashSet());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
            return _read.Names.Contains(host);
        }
    }
}

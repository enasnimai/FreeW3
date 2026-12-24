using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace TransparentBrowser;

/// <summary>Alle hulpmiddelen onder de knop Tools.</summary>
public static class NetTools
{
    private const string OwnDevice = "Gebruik dit alleen op toestellen en netwerken die van jou zijn of waar je toestemming voor hebt.";

    private static ToolInput Host(string label = "Naam of IP-adres") => new("host", label);

    public static readonly IReadOnlyList<Tool> All =
    [
        new("ping", "Ping", "\uE9D9", "Meet elke seconde hoelang een antwoord onderweg is.", Reach.Direct,
            ["Meting", "Waarde"], [Host()], PingAsync) { Chart = "ms" },
        new("route", "Traceroute", "\uE816", "Toont elke stap naar een server, met verlies en vertraging per stap. Een stap zonder antwoord is vaak gewoon een router die niet reageert.", Reach.Direct,
            ["Stap", "Adres", "Naam", "Land en provider", "Verlies", "Laatste", "Gemiddeld"], [Host()], RouteAsync),
        new("dns", "DNS-opzoeking", "\uE82D", "Stelt dezelfde vraag aan verschillende DNS-servers. Verschillen kunnen op blokkering wijzen, of op een site met veel servers.", Reach.Direct,
            ["Server", "Antwoord", "TTL", "DNSSEC", "Tijd"],
            [Host(), new("type", "Soort", "A", InputKind.Choice, DnsQuery.TypeNames), new("own", "Eigen DNS-server (mag leeg)")], DnsAsync),
        new("ports", "Poorttest", "\uE968", $"Kijkt welke TCP-poorten open staan op één toestel. {OwnDevice}", Reach.Direct,
            ["Poort", "Gebruik", "Toestand"], [Host(), new("ports", "Poorten", "21-23,25,53,80,110,139,143,443,445,554,587,993,995,1883,3306,3389,5000,5001,5432,5900,8080,8123,8443,9100")], PortsAsync),
        new("lan", "Toestellen in je netwerk", "\uE772", $"Zoekt toestellen in je eigen netwerk. {OwnDevice}", Reach.Direct,
            ["IP-adres", "Naam", "MAC-adres", "Opmerking"], [new("net", "Netwerk")], LanAsync) { OwnNames = [1] },
        new("connections", "Open verbindingen", "\uE71B", "Toont welk programma op deze pc waarmee verbonden is.", Reach.None,
            ["Programma", "Soort", "Lokaal", "Naar", "Land en provider", "Toestand"], [new("all", "Ook luisterende poorten", "False", InputKind.Check)], ConnectionsAsync) { RunsAtOnce = true, OwnAddresses = [2] },
        new("tls", "Certificaat en TLS", "\uEB95", "Controleert het certificaat van een server en welke TLS-versies hij aanvaardt.", Reach.Web,
            ["Onderdeel", "Waarde"], [Host(), new("port", "Poort", "443")], TlsAsync),
        new("http", "HTTP-headers en redirects", "\uE8A5", "Volgt elke omleiding en toont wat de server meestuurt.", Reach.Web,
            ["Stap", "Header", "Waarde"], [Host("Adres")], HttpAsync),
        new("wol", "Wake-on-LAN", "\uE7E8", "Zet een toestel in je netwerk aan. Het moet Wake-on-LAN ondersteunen en meestal met een kabel aangesloten zijn.", Reach.Direct,
            ["Netwerk", "Resultaat"], [new("mac", "MAC-adres")], WakeAsync),
        new("subnet", "Subnetcalculator", "\uE8EF", "Rekent een netwerk uit, voor IPv4 en IPv6.", Reach.None,
            ["Onderdeel", "Waarde"], [new("net", "Adres met prefix of masker", "192.168.1.0/24")], SubnetAsync),
        new("wifi", "Wifi in de buurt", "\uE701", "Toont signaal, kanaal en beveiliging van de netwerken in de buurt.", Reach.None,
            ["Naam", "Signaal", "dBm", "Kanaal", "Beveiliging", "Toegangspunt"], [], WifiAsync) { RunsAtOnce = true, OwnNames = [0] },
        new("leak", "Lektest", "\uEB42", "Vergelijkt wat sites zien via de browser met wat ze zonder VPN zouden zien. Vraagt dit aan ipify.org, ip-api.com en stun.cloudflare.com, ook één keer buiten de VPN om.", Reach.Web,
            ["Test", "In de browser", "Zonder VPN", "Oordeel"], [], LeakAsync) { OwnAddresses = [1, 2] },
        new("whois", "Whois", "\uE77B", "Wie registreerde een domein of IP-adres? Vraagt het aan de beheerder via rdap.org, of met Whois als die geen RDAP heeft, zoals bij .be.", Reach.Web,
            ["Onderdeel", "Waarde"], [Host("Domein, IP-adres of AS-nummer")], WhoisAsync),
        new("network", "Netwerk achter een IP", "\uE909", "Bij welk netwerk hoort een IP-adres, en waar meld je misbruik? Gegevens van RIPEstat.", Reach.Web,
            ["Onderdeel", "Waarde"], [Host()], NetworkAsync),
        new("places", "Land en provider", "\uE707", $"Zoekt op deze pc op waar een server staat en van wie hij is. Haalt daarvoor maandelijks een lijst op. {IpPlaces.Credit}.", Reach.Web,
            ["Onderdeel", "Waarde"], [Host("Naam of IP-adres (mag leeg)"), new("panel", "Ook tonen in het netwerkpaneel van Pro Mode", "True", InputKind.Check)], PlacesAsync),
        new("password", "Gelekt wachtwoord", "\uE8D7", "Komt een wachtwoord voor in bekende datalekken? Alleen de eerste 5 tekens van de hash gaan naar Have I Been Pwned, nooit het wachtwoord.", Reach.Web,
            ["Resultaat"], [new("password", "Wachtwoord", "", InputKind.Password)], PasswordAsync),
        new("score", "Beveiligingsscore van een site", "\uEA18", "Laat MDN HTTP Observatory de beveiligingsheaders van een site beoordelen. Let op: iedereen kan de scans van een domein terugzien.", Reach.Web,
            ["Onderdeel", "Waarde"], [Host("Site")], ScoreAsync),
        new("speed", "Snelheid in je netwerk (iperf3)", "\uEC4A", "Meet de snelheid tussen deze pc en een toestel met iperf3, of met deze browser als server.", Reach.Direct,
            ["Test", "Verstuurd", "Ontvangen"],
            [Host("Server"), new("port", "Poort", "5201"), new("direction", "Richting", "Versturen", InputKind.Choice, "Versturen", "Ontvangen", "Deze pc is de server"),
             new("seconds", "Seconden", "10"), new("streams", "Verbindingen", "1")], SpeedAsync) { Chart = "Mbit/s" }
    ];

    // Datums en getallen in het Nederlands, ook op een Engelstalige Windows.
    private static readonly System.Globalization.CultureInfo Dutch = new("nl-BE");
    private static string Day(DateTime date) => date.ToString("d MMMM yyyy", Dutch);
    private static string Ms(double ms) => ms < 1 ? "<1 ms" : $"{ms:0.#} ms";

    // ---- Ping en route ----

    private static async Task PingAsync(ToolRun run)
    {
        var ip = await run.ResolveAsync(ToolRun.HostOf(run.Need("host", "een naam of IP-adres")), alwaysDirect: true);
        var rows = new[] { "Adres", "Laatste", "Gemiddeld", "Kortste", "Langste", "Schommeling", "Verlies" }.Select(n => run.Add(n, "")).ToList();
        rows[0][1] = ip.ToString();
        using var ping = new Ping();
        var times = new List<double>();
        for (int sent = 1; ; sent++)
        {
            var next = Task.Delay(1000, run.Stop);
            var reply = await ping.SendPingAsync(ip, TimeSpan.FromSeconds(2), new byte[32], null, run.Stop);
            bool ok = reply.Status == IPStatus.Success;
            if (ok) times.Add(reply.RoundtripTime);
            run.OnPoint(ok ? reply.RoundtripTime : null);
            rows[1][1] = ok ? Ms(reply.RoundtripTime) : "geen antwoord";
            if (times.Count > 0) (rows[2][1], rows[3][1], rows[4][1]) = (Ms(times.Average()), Ms(times.Min()), Ms(times.Max()));
            if (times.Count > 1) rows[5][1] = Ms(times.Zip(times.Skip(1), (a, b) => Math.Abs(a - b)).Average());
            rows[6][1] = $"{100.0 * (sent - times.Count) / sent:0.#}% ({sent - times.Count} van {sent})";
            await next;
        }
    }

    private static async Task RouteAsync(ToolRun run)
    {
        var target = await run.ResolveAsync(ToolRun.HostOf(run.Need("host", "een naam of IP-adres")), alwaysDirect: true);
        var places = run.Places is null ? null : await run.Places();
        var rows = new List<ToolRow>();
        var seen = new List<IPAddress?>();
        var (sent, lost, total) = (new int[31], new int[31], new double[31]);
        int last = 30;
        var note = "";
        run.Say($"Route naar {target}…");
        for (int round = 1; ; round++)
        {
            while (rows.Count < last) { rows.Add(run.Add($"{rows.Count + 1}", "*", "", "", "", "", "")); seen.Add(null); }
            // Alle stappen tegelijk: anders duurt een route met zwijgende routers een minuut per ronde.
            var replies = await Task.WhenAll(Enumerable.Range(1, last).Select(async hop =>
            {
                using var ping = new Ping();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var reply = await ping.SendPingAsync(target, TimeSpan.FromSeconds(2), new byte[32], new PingOptions(hop, true), run.Stop);
                return (Reply: reply, Ms: clock.Elapsed.TotalMilliseconds);
            })).WaitAsync(run.Stop);
            int arrived = Array.FindIndex(replies, x => x.Reply.Status == IPStatus.Success) + 1;
            for (int hop = 1; hop <= (arrived > 0 ? arrived : last); hop++)
            {
                var (reply, ms) = replies[hop - 1];
                var row = rows[hop - 1];
                sent[hop]++;
                if (reply.Status is not (IPStatus.Success or IPStatus.TtlExpired)) lost[hop]++;
                else
                {
                    total[hop] += ms;
                    row[5] = Ms(ms);
                    row[6] = Ms(total[hop] / (sent[hop] - lost[hop]));
                    if (!reply.Address.Equals(seen[hop - 1]))
                    {
                        seen[hop - 1] = reply.Address;
                        row[1] = reply.Address.ToString();
                        row[3] = places?.Describe(reply.Address) ?? "";
                        _ = NameAsync(reply.Address, row, 2);
                    }
                }
                row[4] = $"{100 * lost[hop] / sent[hop]}%";
            }
            if (round == 1)
            {
                // Zonder antwoord van de bestemming: tot één stap na de laatste router die wel reageerde.
                last = arrived > 0 ? arrived : Math.Max(1, Math.Min(30, seen.FindLastIndex(x => x is not null) + 2));
                while (rows.Count > last) { run.Remove(rows[^1]); rows.RemoveAt(rows.Count - 1); seen.RemoveAt(seen.Count - 1); }
                if (arrived == 0) note = " De bestemming antwoordt niet op ping; je ziet de stappen tot waar het lukt.";
            }
            run.Say($"Ronde {round} naar {target}.{note}");
            await Task.Delay(500, run.Stop);
        }
    }

    private static async Task NameAsync(IPAddress ip, ToolRow row, int cell)
    {
        try { row[cell] = (await Dns.GetHostEntryAsync(ip.ToString(), AddressFamily.Unspecified)).HostName is var n && n != ip.ToString() ? n : ""; }
        catch (Exception ex) when (ex is SocketException or ArgumentException) { }
    }

    // ---- DNS ----

    private static async Task DnsAsync(ToolRun run)
    {
        var type = run["type"];
        var name = ToolRun.HostOf(run.Need("host", "een naam in"));
        if (IPAddress.TryParse(name, out var ip)) (type, name) = ("PTR", DnsQuery.ReverseName(ip));
        else if (type == "PTR") throw new FormatException("Geef voor PTR een IP-adres in.");
        var servers = DnsQuery.SystemServers().Take(2).Select(a => ($"Windows ({a})", a)).ToList();
        servers.AddRange([("Cloudflare (1.1.1.1)", IPAddress.Parse("1.1.1.1")), ("Google (8.8.8.8)", IPAddress.Parse("8.8.8.8")), ("Quad9 (9.9.9.9)", IPAddress.Parse("9.9.9.9"))]);
        if (run["own"].Length > 0) servers.Insert(0, (run["own"], IPAddress.TryParse(run["own"], out var own) ? own : throw new FormatException("Geef als eigen DNS-server een IP-adres in.")));
        await Task.WhenAll(servers.Select(async server =>
        {
            var row = run.Add(server.Item1, "…", "", "", "");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var answer = await DnsQuery.AskAsync(server.Item2, name, type, TimeSpan.FromSeconds(4), run.Stop);
                row[4] = Ms(clock.Elapsed.TotalMilliseconds);
                row[1] = answer.Status.Length > 0 ? answer.Status : answer.Records.Count == 0 ? $"geen {type}-record"
                    : string.Join("  |  ", answer.Records.Select(r => r.Type == type ? r.Data : $"{r.Type} {r.Data}"));
                row[2] = answer.Records.Count > 0 ? $"{answer.Records.Min(r => r.Ttl)} s" : "";
                row[3] = answer.Verified ? "in orde" : "niet bevestigd";
            }
            catch (Exception ex) when (ex is IOException or TimeoutException) { row[1] = ex.Message; }
        }));
    }

    // ---- Eigen netwerk ----

    private static readonly Dictionary<int, string> Services = new()
    {
        [21] = "FTP", [22] = "SSH", [23] = "Telnet (onveilig)", [25] = "SMTP", [53] = "DNS", [80] = "HTTP", [110] = "POP3", [139] = "NetBIOS", [143] = "IMAP", [443] = "HTTPS",
        [445] = "Windows-bestandsdeling", [554] = "RTSP (camera)", [587] = "SMTP met aanmelding", [853] = "DNS via TLS", [993] = "IMAPS", [995] = "POP3S", [1883] = "MQTT", [3306] = "MySQL",
        [3389] = "Extern bureaublad", [5000] = "webpaneel", [5001] = "webpaneel", [5201] = "iperf3", [5432] = "PostgreSQL", [5900] = "VNC", [8080] = "HTTP", [8123] = "Home Assistant", [8443] = "HTTPS", [9100] = "printer"
    };

    public static List<int> ParsePorts(string text)
    {
        var ports = new SortedSet<int>();
        foreach (var part in text.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            var ends = part.Split('-');
            if (ends.Length > 2 || !int.TryParse(ends[0], out int from) || !int.TryParse(ends[^1], out int to) || from < 1 || to > 65535 || from > to)
                throw new FormatException("Gebruik poorten zoals 80,443 of 8000-8100.");
            for (int p = from; p <= to; p++) ports.Add(p);
        }
        return ports.Count > 0 ? [.. ports] : throw new FormatException("Vul eerst een of meer poorten in.");
    }

    private static async Task PortsAsync(ToolRun run)
    {
        var ports = ParsePorts(run["ports"]);
        var ip = await run.ResolveAsync(ToolRun.HostOf(run.Need("host", "een naam of IP-adres")), alwaysDirect: true);
        int done = 0, open = 0, refused = 0;
        using var gate = new SemaphoreSlim(100);
        await Task.WhenAll(ports.Select(async port =>
        {
            await gate.WaitAsync(run.Stop);
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(run.Stop);
                limit.CancelAfter(2600); // Windows probeert een geweigerde poort eerst nog twee keer; dat duurt 2 seconden.
                using var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    await socket.ConnectAsync(ip, port, limit.Token);
                    open++;
                    run.Add($"{port}", Services.GetValueOrDefault(port, ""), "open");
                }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused) { refused++; }
                catch (Exception ex) when (ex is SocketException or OperationCanceledException && !run.Stop.IsCancellationRequested) { }
            }
            finally { gate.Release(); }
            if (++done % 20 == 0) run.Say($"{done} van {ports.Count} poorten…");
        }));
        run.Say($"{ip}: {open} open, {refused} gesloten, {ports.Count - open - refused} zonder antwoord (firewall of toestel uit).");
    }

    /// <summary>Het netwerk van deze pc, als voorstel in het venster.</summary>
    public static string OwnNetwork() => OwnAddresses().Select(a => new Subnet(a.Address, Math.Max(a.PrefixLength, 22)))
        .Select(s => $"{s.First}/{s.Prefix}").FirstOrDefault() ?? "192.168.1.0/24";

    private static IEnumerable<UnicastIPAddressInformation> OwnAddresses() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
        .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Count)
        .SelectMany(n => n.GetIPProperties().UnicastAddresses).Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && a.PrefixLength is > 0 and < 32);

    private static async Task LanAsync(ToolRun run)
    {
        var net = Subnet.Parse(run.Need("net", "een netwerk"));
        if (!net.IsV4 || !Subnet.IsPrivate(net.First) || !Subnet.IsPrivate(net.Last)) throw new FormatException("Dit werkt alleen voor een lokaal IPv4-netwerk, zoals 192.168.1.0/24.");
        if (net.Prefix < 22) throw new FormatException("Dit netwerk is te groot. Gebruik /22 of kleiner.");
        var hosts = net.AllHosts().ToList();
        var own = OwnAddresses().Select(a => a.Address).ToHashSet();
        var gateways = NetworkInterface.GetAllNetworkInterfaces().SelectMany(n => n.GetIPProperties().GatewayAddresses).Select(g => g.Address).ToHashSet();
        int done = 0, found = 0;
        using var gate = new SemaphoreSlim(64);
        await Task.WhenAll(hosts.Select(async ip =>
        {
            await gate.WaitAsync(run.Stop);
            try
            {
                using var ping = new Ping();
                var reply = await ping.SendPingAsync(ip, TimeSpan.FromSeconds(1), new byte[32], null, run.Stop);
                // Ook toestellen die niet op ping reageren, moeten hun MAC-adres geven.
                var mac = OperatingSystem.IsWindows() ? await Task.Run(() => NativeNet.MacOf(ip), run.Stop) : null;
                if (mac is null && reply.Status != IPStatus.Success) return;
                found++;
                bool random = mac is not null && (Convert.ToByte(mac[..2], 16) & 2) != 0;
                var row = run.Add(ip.ToString(), "", mac is null ? "" : string.Join('-', mac.Chunk(2).Select(c => new string(c))),
                    own.Contains(ip) ? "deze pc" : gateways.Contains(ip) ? "router" : random ? "zelfgekozen of willekeurig MAC-adres" : "");
                await NameAsync(ip, row, 1);
            }
            finally { gate.Release(); if (++done % 16 == 0) run.Say($"{done} van {hosts.Count} adressen, {found} gevonden…"); }
        }));
        run.Say($"{found} toestellen gevonden in {net.First}/{net.Prefix}.");
    }

    private static async Task ConnectionsAsync(ToolRun run)
    {
        var places = run.Places is null ? null : await run.Places();
        var list = await Task.Run(NativeNet.Connections, run.Stop);
        bool all = run.Is("all");
        foreach (var c in list.Where(c => all || c.Remote is not null && c.State == "verbonden" && !IPAddress.IsLoopback(c.Remote.Address))
                     .OrderBy(c => c.Program, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.State))
            run.Add($"{c.Program} ({c.Pid})", c.Protocol, c.Local.ToString(), c.Remote?.ToString() ?? "", c.Remote is null ? "" : places?.Describe(c.Remote.Address) ?? "", c.State);
        run.Say($"Stand van {DateTime.Now:HH:mm:ss}. Klik op Starten om te vernieuwen.");
    }

    public static byte[] MagicPacket(string mac)
    {
        var hex = string.Concat(mac.Where(char.IsAsciiHexDigit));
        if (hex.Length != 12 || mac.Any(c => !char.IsAsciiHexDigit(c) && c is not (':' or '-' or '.' or ' '))) throw new FormatException("Gebruik een MAC-adres zoals 00-11-32-AB-CD-EF.");
        var bytes = Convert.FromHexString(hex);
        return [.. Enumerable.Repeat((byte)255, 6), .. Enumerable.Repeat(bytes, 16).SelectMany(b => b)];
    }

    private static async Task WakeAsync(ToolRun run)
    {
        var packet = MagicPacket(run.Need("mac", "een MAC-adres"));
        foreach (var address in OwnAddresses())
        {
            var broadcast = new Subnet(address.Address, address.PrefixLength).Last;
            try
            {
                using var udp = new UdpClient(new IPEndPoint(address.Address, 0)) { EnableBroadcast = true };
                await udp.SendAsync(packet, new IPEndPoint(broadcast, 9), run.Stop);
                run.Add($"{broadcast}", "verstuurd");
            }
            catch (SocketException ex) { run.Add($"{broadcast}", $"mislukt: {ex.Message}"); }
        }
        run.Say("Er komt geen bevestiging terug. Een toestel heeft vaak een minuut nodig om op te starten.");
    }

    private static Task SubnetAsync(ToolRun run)
    {
        var net = Subnet.Parse(run.Need("net", "een netwerk"));
        run.Add("Netwerk", $"{net.First}/{net.Prefix}");
        run.Add("Eerste toestel", net.Hosts.First.ToString());
        run.Add("Laatste toestel", net.Hosts.Last.ToString());
        if (net.IsV4)
        {
            run.Add("Broadcast", net.Prefix < 31 ? net.Last.ToString() : "geen");
            run.Add("Masker", net.Mask.ToString());
            run.Add("Wildcard", net.Wildcard.ToString());
        }
        run.Add("Aantal toestellen", (net is { IsV4: true, Prefix: < 31 } ? net.Size - 2 : net.Size).ToString("N0", Dutch));
        run.Add("Soort", Subnet.IsPrivate(net.First) ? "lokaal" : "publiek of speciaal bereik");
        run.Add("Omgekeerde DNS", DnsQuery.ReverseName(net.First));
        return Task.CompletedTask;
    }

    private static async Task WifiAsync(ToolRun run)
    {
        run.Say("Zoeken…");
        var list = await NativeNet.WifiAsync(run.Stop);
        foreach (var w in list) run.Add(w.Name.Length > 0 ? w.Name : "(verborgen)", $"{w.Signal}%", $"{w.Rssi}", NativeNet.Channel(w.Frequency), w.Security, w.Bssid);
        run.Say($"{list.Count} toegangspunten gevonden.");
    }

    private static async Task SpeedAsync(ToolRun run)
    {
        int port = run.Number("port", 1, 65535);
        static string Show(double mbps) => mbps >= 1000 ? $"{mbps / 1000:0.00} Gbit/s" : $"{mbps:0.0} Mbit/s";
        if (run["direction"].StartsWith("Deze"))
        {
            run.Say($"Wacht op poort {port}. Start op het andere toestel: iperf3 -c {OwnAddresses().Select(a => a.Address.ToString()).FirstOrDefault("dit adres")}{(port == 5201 ? "" : $" -p {port}")}");
            await Iperf3.ServerAsync(port, run.Say, v => run.OnPoint(v),
                (name, upload, r) => { run.Add(upload ? $"{name} → deze pc" : $"deze pc → {name}", Show(r.SentMbps), Show(r.ReceivedMbps)); run.Say("Klaar. Wacht op de volgende test."); }, run.Stop);
            return;
        }
        var host = ToolRun.HostOf(run.Need("host", "een server"));
        bool download = run["direction"] == "Ontvangen";
        int seconds = run.Number("seconds", 1, 600);
        run.Say("Meten…");
        var result = await Iperf3.ClientAsync(host, port, seconds, run.Number("streams", 1, 32), download, v => { run.OnPoint(v); run.Say($"Nu {Show(v)}"); }, run.Stop);
        run.Add(download ? $"{host} → deze pc" : $"deze pc → {host}", Show(result.SentMbps), Show(result.ReceivedMbps));
        run.Say("Klaar.");
    }

    // ---- Sites ----

    private sealed class ProbeDone : Exception;

    private sealed record Handshake(X509Certificate2 Certificate, SslPolicyErrors Errors, string ChainProblem, SslProtocols Protocol, string Cipher);

    private static async Task<Handshake?> ShakeAsync(string host, int port, SslProtocols versions, VpnRoute? route, CancellationToken stop)
    {
        X509Certificate2? certificate = null;
        Handshake? result = null;
        var (errors, problem) = (SslPolicyErrors.None, "");
        using var handler = new SocketsHttpHandler
        {
            UseProxy = route is not null, Proxy = route is null ? null : new WebProxy(route.Address), ConnectTimeout = TimeSpan.FromSeconds(8),
            SslOptions = new SslClientAuthenticationOptions
            {
                EnabledSslProtocols = versions,
                RemoteCertificateValidationCallback = (_, c, chain, e) =>
                {
                    if (c is not null) certificate = X509CertificateLoader.LoadCertificate(c.GetRawCertData());
                    errors = e;
                    problem = string.Join(", ", chain?.ChainStatus.Select(s => s.Status switch
                    {
                        X509ChainStatusFlags.NotTimeValid => "verlopen of nog niet geldig",
                        X509ChainStatusFlags.UntrustedRoot => "de uitgever is onbekend, of het certificaat is zelf ondertekend",
                        X509ChainStatusFlags.PartialChain => "de server stuurt niet alle tussencertificaten mee",
                        X509ChainStatusFlags.Revoked => "ingetrokken",
                        _ => s.StatusInformation.Trim()
                    }).Distinct() ?? []);
                    return true; // Alleen kijken; er wordt niets verstuurd.
                }
            },
            // Na de handdruk stoppen we: zo werkt dit ook voor mailservers en andere diensten.
            PlaintextStreamFilter = (context, _) =>
            {
                if (context.PlaintextStream is SslStream ssl && certificate is not null)
                    result = new(certificate, errors, problem, ssl.SslProtocol, ssl.NegotiatedCipherSuite.ToString());
                throw new ProbeDone();
            }
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) };
        try { using var _ = await http.GetAsync($"https://{(host.Contains(':') ? $"[{host}]" : host)}:{port}/", stop); }
        catch (Exception ex) when (result is not null && !stop.IsCancellationRequested) { _ = ex; }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.SecureConnectionError || ex.InnerException is AuthenticationException) { }
        catch (HttpRequestException ex) { throw new IOException($"Geen verbinding met {host}, poort {port}: {ex.InnerException?.Message ?? ex.Message}"); }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new IOException($"{host} antwoordt niet op poort {port}."); }
        return result;
    }

    private static async Task TlsAsync(ToolRun run)
    {
        var host = ToolRun.HostOf(run.Need("host", "een site"));
        int port = run.Number("port", 1, 65535);
        run.OnRequest($"TLS     {host}:{port}");
        var shake = await ShakeAsync(host, port, SslProtocols.None, run.Route, run.Stop)
            ?? throw new IOException($"{host} sprak op poort {port} geen TLS die deze pc aankan.");
        var c = shake.Certificate;
        var days = (c.NotAfter - DateTime.Now).TotalDays;
        run.Add("Oordeel", shake.Errors == SslPolicyErrors.None ? days < 14 ? $"in orde, maar verloopt over {days:0} dagen" : "in orde"
            : string.Join(", ", new[]
            {
                shake.Errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch) ? "NIET VOOR DEZE NAAM" : "",
                shake.Errors.HasFlag(SslPolicyErrors.RemoteCertificateChainErrors) ? $"NIET VERTROUWD: {shake.ChainProblem}" : ""
            }.Where(x => x.Length > 0)));
        run.Add("Uitgegeven aan", c.Subject.Length > 0 ? c.Subject : "(geen naam)");
        run.Add("Uitgegeven door", c.Issuer);
        run.Add("Geldig", $"{Day(c.NotBefore)} tot {Day(c.NotAfter)} ({(days < 0 ? "verlopen" : $"nog {days:0} dagen")})");
        run.Add("Namen", string.Join(", ", c.Extensions.OfType<X509SubjectAlternativeNameExtension>().SelectMany(x => x.EnumerateDnsNames().Concat(x.EnumerateIPAddresses().Select(a => a.ToString()))).Take(60)));
        run.Add("Sleutel", $"{c.PublicKey.Oid.FriendlyName} {c.GetRSAPublicKey()?.KeySize ?? c.GetECDsaPublicKey()?.KeySize} bits, handtekening {c.SignatureAlgorithm.FriendlyName}");
        run.Add("SHA-256", c.GetCertHashString(HashAlgorithmName.SHA256));
        run.Add("Verbinding", $"{shake.Protocol.ToString().Replace("Tls1", "TLS 1.").TrimEnd('.')}, {shake.Cipher}");
#pragma warning disable SYSLIB0039, CS0618 // Oude versies proberen we net om te weten of de server ze nog aanvaardt.
        foreach (var (version, name) in ((SslProtocols, string)[])[(SslProtocols.Tls13, "TLS 1.3"), (SslProtocols.Tls12, "TLS 1.2"), (SslProtocols.Tls11, "TLS 1.1 (verouderd)"), (SslProtocols.Tls, "TLS 1.0 (verouderd)")])
#pragma warning restore SYSLIB0039, CS0618
        {
            var row = run.Add(name, "…");
            try { row[1] = await ShakeAsync(host, port, version, run.Route, run.Stop) is not null ? "aanvaard" : "geweigerd, door de server of door Windows"; }
            catch (IOException) { row[1] = "geen antwoord"; }
        }
    }

    private static readonly (string Name, string Why)[] Wanted =
    [
        ("Strict-Transport-Security", "dwingt https af"), ("Content-Security-Policy", "beperkt vreemde scripts"),
        ("X-Content-Type-Options", "voorkomt verkeerd gelezen bestanden"), ("Referrer-Policy", "beperkt wat andere sites zien")
    ];

    private static async Task HttpAsync(ToolRun run)
    {
        var text = run.Need("host", "een adres");
        if (!text.Contains("://")) text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) throw new FormatException("Gebruik een webadres, zoals hln.be of https://www.hln.be/.");
        using var http = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseCookies = false, UseProxy = run.Route is not null, Proxy = run.Route is null ? null : new WebProxy(run.Route.Address)
        }) { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) FreeW3");
        for (int step = 1; step <= 12; step++)
        {
            run.OnRequest($"GET     {Redactor.Url(uri.AbsoluteUri)}");
            using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, run.Stop);
            run.Add($"{step}", $"{(int)response.StatusCode} {response.ReasonPhrase}", uri.AbsoluteUri);
            foreach (var h in response.Headers.Concat(response.Content.Headers))
                foreach (var value in h.Value) run.Add("", h.Key, Redactor.Header(h.Key, value));
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
            {
                uri = new Uri(uri, location);
                if (uri.Scheme is "http" or "https") continue;
                run.Say($"Stuurt door naar iets anders dan een site: {uri.Scheme}.");
                return;
            }
            foreach (var (name, why) in Wanted)
                if (!response.Headers.Contains(name)) run.Add("", name, $"ontbreekt ({why})");
            run.Say($"Eindigt na {step - 1} omleidingen op {uri.Host}{(uri.Scheme == "http" ? ", zonder versleuteling" : "")}.");
            return;
        }
        run.Say("Gestopt na 12 omleidingen: deze site stuurt je in een kring rond.");
    }

    private static async Task ScoreAsync(ToolRun run)
    {
        var host = ToolRun.HostOf(run.Need("host", "een site"));
        var url = $"https://observatory-api.mdn.mozilla.net/api/v2/scan?host={Uri.EscapeDataString(host)}";
        run.OnRequest($"POST    {url}");
        run.Say("Scannen…");
        using var http = run.Http();
        using var response = await http.PostAsync(url, null, run.Stop);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(run.Stop));
        var r = json.RootElement;
        string Get(string key) => r.TryGetProperty(key, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Object) ? v.ToString() : "";
        if (Get("grade").Length == 0) throw new IOException($"MDN kon deze site niet scannen. {Get("message")}{Get("error")}");
        run.Add("Cijfer", Get("grade"));
        run.Add("Score", $"{Get("score")} (100 is goed, meer kan met extra punten)");
        run.Add("Tests", $"{Get("tests_passed")} van {Get("tests_quantity")} geslaagd");
        run.Add("Gescand", Get("scanned_at"));
        run.Add("Details", Get("details_url"));
        run.Say("Klaar.");
    }

    // ---- Wie zit erachter ----

    private static async Task WhoisAsync(ToolRun run)
    {
        var text = run.Need("host", "een domein, IP-adres of AS-nummer");
        string kind, name;
        if (text.StartsWith("AS", StringComparison.OrdinalIgnoreCase) && uint.TryParse(text[2..], out uint number)) (kind, name) = ("autnum", $"{number}");
        else
        {
            name = ToolRun.HostOf(text);
            kind = IPAddress.TryParse(name, out _) ? "ip" : "domain";
            if (kind == "domain") name = Domains.Registrable(name);
        }
        var url = $"https://rdap.org/{kind}/{name}";
        run.OnRequest($"GET     {url}");
        using (var http = run.Http())
        using (var response = await http.GetAsync(url, run.Stop))
        {
            if (response.IsSuccessStatusCode)
            {
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(run.Stop));
                foreach (var (part, value) in Rdap(json.RootElement)) run.Add(part, value);
                run.Say($"Antwoord van {response.RequestMessage!.RequestUri!.Host}.");
                return;
            }
            if (response.StatusCode == HttpStatusCode.TooManyRequests) throw new IOException("Te veel vragen kort na elkaar. Probeer het over een minuut opnieuw.");
        }
        if (run.Route is not null) throw new IOException($"Voor {name} bestaat geen RDAP-antwoord. De oude Whois kan niet door de VPN; zet die eerst uit als je dat wil.");
        var server = "whois.iana.org";
        for (int i = 0; i < 2; i++)
        {
            run.OnRequest($"WHOIS   {server} {name}");
            var answer = await WhoisLinesAsync(server, name, run.Stop);
            var next = answer.FirstOrDefault(l => l.StartsWith("refer:", StringComparison.OrdinalIgnoreCase))?[6..].Trim();
            if (i == 0 && next is not null) { server = next; continue; }
            var section = "";
            foreach (var line in answer.Where(l => l.Trim().Length > 0 && l[0] is not ('%' or '#' or '>')).Take(200))
            {
                int colon = line.IndexOf(':');
                var value = colon < 0 ? line.Trim() : line[(colon + 1)..].Trim();
                if (colon > 0 && value.Length == 0) { section = line[..colon].Trim(); continue; }
                run.Add(colon < 0 ? section : line[..colon].Trim(), value);
            }
            break;
        }
        run.Say($"Antwoord van {server}.");
    }

    private static async Task<List<string>> WhoisLinesAsync(string server, string name, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(server, 43, limit.Token);
            await tcp.GetStream().WriteAsync(Encoding.ASCII.GetBytes(name + "\r\n"), limit.Token);
            using var reader = new StreamReader(tcp.GetStream(), Encoding.UTF8);
            var lines = new List<string>();
            while (lines.Count < 1000 && await reader.ReadLineAsync(limit.Token) is { } line) lines.Add(line);
            return lines;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException && !stop.IsCancellationRequested) { throw new IOException($"{server} antwoordt niet."); }
    }

    public static List<(string, string)> Rdap(JsonElement r)
    {
        var rows = new List<(string, string)>();
        string Text(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.String or JsonValueKind.Number ? v.ToString() : "";
        IEnumerable<JsonElement> Items(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];
        void Add(string part, string value) { if (value.Length > 0) rows.Add((part, value)); }
        Add("Naam", Text(r, "ldhName"));
        Add("Netwerk", Text(r, "name"));
        Add("Kenmerk", Text(r, "handle"));
        if (Text(r, "startAddress").Length > 0) Add("Bereik", $"{Text(r, "startAddress")} – {Text(r, "endAddress")}");
        Add("Land", IpPlaces.CountryName(Text(r, "country")));
        foreach (var e in Items(r, "events"))
        {
            var what = Text(e, "eventAction") switch { "registration" => "Geregistreerd", "expiration" => "Verloopt", "last changed" => "Gewijzigd", _ => "" };
            if (what.Length > 0) Add(what, DateTime.TryParse(Text(e, "eventDate"), out var d) ? Day(d) : Text(e, "eventDate"));
        }
        Add("Toestand", string.Join(", ", Items(r, "status").Select(s => s.ToString())));
        void Entities(JsonElement of)
        {
            foreach (var e in Items(of, "entities"))
            {
                var roles = string.Join(", ", Items(e, "roles").Select(x => x.ToString() switch
                {
                    "registrar" => "Registrar", "registrant" => "Houder", "abuse" => "Misbruik melden", "technical" => "Technisch contact", "administrative" => "Beheercontact", var other => other
                }));
                var facts = new List<string>();
                if (e.TryGetProperty("vcardArray", out var card) && card.ValueKind == JsonValueKind.Array && card.GetArrayLength() > 1)
                    foreach (var p in card[1].EnumerateArray())
                        if (p.ValueKind == JsonValueKind.Array && p.GetArrayLength() > 3 && p[0].ToString() is "fn" or "email" or "tel" or "org" && p[3].ValueKind == JsonValueKind.String && p[3].ToString().Length > 0) facts.Add(p[3].ToString().Replace("tel:", ""));
                Add(roles.Length > 0 ? roles : "Contact", string.Join(", ", facts.Distinct()));
                Entities(e);
            }
        }
        Entities(r);
        Add("Nameservers", string.Join(", ", Items(r, "nameservers").Select(n => Text(n, "ldhName").ToLowerInvariant())));
        if (r.TryGetProperty("secureDNS", out var dnssec) && dnssec.TryGetProperty("delegationSigned", out var signed)) Add("DNSSEC", signed.ValueKind == JsonValueKind.True ? "ja" : "nee");
        return rows;
    }

    private static async Task NetworkAsync(ToolRun run)
    {
        var ip = await run.ResolveAsync(ToolRun.HostOf(run.Need("host", "een naam of IP-adres")));
        if (Subnet.IsPrivate(ip)) throw new FormatException($"{ip} is een lokaal adres en hoort bij je eigen netwerk.");
        async Task<JsonElement> Ask(string what, string resource)
        {
            using var json = JsonDocument.Parse(await run.GetAsync($"https://stat.ripe.net/data/{what}/data.json?resource={Uri.EscapeDataString(resource)}&sourceapp=transparentbrowser"));
            return json.RootElement.GetProperty("data").Clone();
        }
        run.Add("IP-adres", ip.ToString());
        var info = await Ask("network-info", ip.ToString());
        run.Add("Blok", info.GetProperty("prefix").ToString());
        foreach (var asn in info.GetProperty("asns").EnumerateArray())
            run.Add("Netwerk", $"AS{asn}, {(await Ask("as-overview", $"AS{asn}")).GetProperty("holder")}");
        run.Add("Misbruik melden", string.Join(", ", (await Ask("abuse-contact-finder", ip.ToString())).GetProperty("abuse_contacts").EnumerateArray().Select(x => x.ToString())));
        run.Say("Gegevens van RIPEstat (RIPE NCC).");
    }

    private static async Task PlacesAsync(ToolRun run)
    {
        run.Say("Lijst laden…");
        var places = await run.Places!();
        if (run["host"].Length > 0)
        {
            var ip = await run.ResolveAsync(ToolRun.HostOf(run["host"]));
            run.Add("IP-adres", ip.ToString());
            run.Add("Land", Subnet.IsPrivate(ip) ? "lokaal netwerk" : IpPlaces.CountryName(places.Country(ip)));
            run.Add("Provider", places.Provider(ip));
        }
        run.Say($"Lijst van {Day(places.Date)}. {IpPlaces.Credit}.");
    }

    // ---- Privacy ----

    private static async Task PasswordAsync(ToolRun run)
    {
        var password = run.Raw("password");
        if (password.Length == 0) throw new FormatException("Vul eerst een wachtwoord in.");
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(password)));
        using var http = run.Http();
        http.DefaultRequestHeaders.Add("Add-Padding", "true"); // Ook de grootte van het antwoord verraadt dan niets.
        run.OnRequest($"GET     https://api.pwnedpasswords.com/range/{hash[..5]}");
        var count = PwnedCount(await http.GetStringAsync($"https://api.pwnedpasswords.com/range/{hash[..5]}", run.Stop), hash[5..]);
        run.Add(count > 0 ? $"GELEKT: {count.ToString("N0", Dutch)} keer gezien in datalekken. Gebruik dit wachtwoord nergens meer." : "Niet gevonden in bekende datalekken. Dat betekent nog niet dat het een sterk wachtwoord is.");
    }

    public static long PwnedCount(string answer, string rest) => answer.Split('\n')
        .Select(l => l.Trim().Split(':')).Where(p => p.Length == 2 && p[0].Equals(rest, StringComparison.OrdinalIgnoreCase)).Select(p => long.Parse(p[1])).FirstOrDefault();

    private static async Task LeakAsync(ToolRun run)
    {
        bool vpn = run.Route is not null;
        async Task<string> Try(Func<Task<string>> ask)
        {
            try { return (await ask()).Trim(); }
            catch (Exception ex) when (!run.Stop.IsCancellationRequested && ex is HttpRequestException or IOException or OperationCanceledException or JsonException or KeyNotFoundException or TimeoutException) { return ""; }
        }
        static string Resolver(string json) => JsonDocument.Parse(json).RootElement.GetProperty("dns") is var d ? $"{d.GetProperty("ip")} ({d.GetProperty("geo")})" : "";
        string DnsUrl() => $"http://{RandomNumberGenerator.GetString("abcdefghijklmnopqrstuvwxyz0123456789", 32)}.edns.ip-api.com/json";
        static string OnlyIp(string text) => IPAddress.TryParse(text, out var ip) ? ip.ToString() : "";

        var direct = new Dictionary<string, string>();
        async Task Compare(string name, Func<Task<string>> browser, Func<Task<string>>? without)
        {
            var row = run.Add(name, "…", "", "");
            var (a, b) = (await Try(browser), without is null ? direct.GetValueOrDefault(name, "") : await Try(without));
            direct[name] = b;
            (row[1], row[2]) = (a.Length > 0 ? a : "geen", without is null ? "" : b.Length > 0 ? b : "geen");
            row[3] = Verdict(vpn, a, b);
            // Een DNS-dienst heeft veel servers: een ander adres bij dezelfde provider is dus geen geruststelling.
            if (row[3] == "geen lek" && name == "DNS-server" && SameProvider(a, b))
                row[3] = "mogelijk lek: zelfde DNS-provider als zonder VPN";
        }
        await Compare("Publiek IPv4-adres", async () => OnlyIp(await run.BrowserText!("https://api.ipify.org/", run.Stop)), async () => OnlyIp(await run.GetAsync("https://api.ipify.org/", direct: true)));
        await Compare("Publiek IPv6-adres", async () => OnlyIp(await run.BrowserText!("https://api6.ipify.org/", run.Stop)), async () => OnlyIp(await run.GetAsync("https://api6.ipify.org/", direct: true)));
        await Compare("DNS-server", async () => Resolver(await run.BrowserText!(DnsUrl(), run.Stop)), async () => Resolver(await run.GetAsync(DnsUrl(), direct: true)));

        var rtc = run.Add("WebRTC", "…", "", "");
        var found = await run.BrowserWebRtc!(run.Stop);
        var open = found.Where(f => IPAddress.TryParse(f, out var ip) && !Subnet.IsPrivate(ip)).ToList();
        rtc[1] = found.Length == 0 ? "geen adressen" : string.Join(", ", found);
        rtc[3] = !vpn ? "VPN staat uit" : open.Any(direct.ContainsValue) ? "LEK: toont je echte adres" : "geen lek";
        run.Say(vpn ? "Klaar." : "De VPN staat uit, dus beide kolommen horen gelijk te zijn. Zet de VPN aan en test opnieuw om lekken te vinden.");
    }

    /// <summary>Vergelijkt "1.2.3.4 (Belgium - Proximus NV)" op land en het eerste woord van de provider; dezelfde provider staat soms anders gespeld.</summary>
    public static bool SameProvider(string a, string b)
    {
        static string Key(string x) => System.Text.RegularExpressions.Regex.Match(x, @"\((.+? - [^\s,)]+)") is { Success: true } m ? m.Groups[1].Value.ToLowerInvariant() : "";
        return Key(a).Length > 0 && Key(a) == Key(b);
    }

    public static string Verdict(bool vpn, string browser, string without) =>
        !vpn ? "VPN staat uit" : browser.Length == 0 ? "geen lek" : without.Length == 0 ? "niet te vergelijken" : browser == without ? "LEK: zelfde als zonder VPN" : "geen lek";
}

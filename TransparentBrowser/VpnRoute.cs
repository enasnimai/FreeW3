using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace TransparentBrowser;

/// <summary>De proxy waar alleen deze browser door gaat. Windows en andere programma's merken er niets van.</summary>
public sealed record VpnRoute(string Scheme, string Host, int Port)
{
    public string Address => Host.Contains(':') ? $"{Scheme}://[{Host}]:{Port}" : $"{Scheme}://{Host}:{Port}";

    public static VpnRoute Parse(string text)
    {
        text = text.Trim();
        if (!text.Contains("://")) text = "socks5://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("socks5" or "http" or "https")
            || uri.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6)
            || uri.Host.Length == 0 || uri.AbsolutePath is not ("" or "/") || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            throw new FormatException("Use an address such as socks5://proxy.example.com:1080 or http://10.0.0.5:3128.");
        if (uri.UserInfo.Length > 0)
            throw new FormatException("A proxy with user name and password is not supported.");
        int port = uri.Port > 0 ? uri.Port : 1080;
        return new VpnRoute(uri.Scheme, uri.IdnHost.Trim('[', ']'), port);
    }

    /// <summary>Opstartopties voor de WebView2-motor.</summary>
    /// <param name="hideLocal">Zonder VPN: videobellen toont alleen het openbare adres, niet de adressen van je thuisnetwerk.</param>
    /// <param name="gate">De poort van onze eigen poortwachter; 0 als die niet draait.</param>
    public static string BrowserArguments(VpnRoute? route, bool hideLocal = true, int gate = 0)
    {
        var arguments = new List<string>();
        if (gate > 0 || route is not null)
        {
            var proxy = gate > 0 ? new VpnRoute("socks5", "127.0.0.1", gate) : route!;
            arguments.Add($"--proxy-server=\"{proxy.Address}\"");
            // Geen DNS-vragen buiten de doorgang om: de andere kant zoekt namen op.
            arguments.Add($"--host-resolver-rules=\"MAP * ~NOTFOUND , EXCLUDE {proxy.Host}{(gate > 0 ? " , EXCLUDE localhost , EXCLUDE *.localhost" : "")}\"");
            arguments.Add("--disable-quic"); // Gaat niet door een proxy; zo probeert de motor het ook niet.
        }
        if (route is not null)
        {
            // WebRTC mag het echte IP-adres niet rechtstreeks via UDP tonen.
            arguments.Add("--force-webrtc-ip-handling-policy=disable_non_proxied_udp");
            arguments.Add("--webrtc-ip-handling-policy=disable_non_proxied_udp");
        }
        else if (hideLocal) arguments.Add("--webrtc-ip-handling-policy=default_public_interface_only");
        return string.Join(' ', arguments);
    }

    public static HttpClient CreateHttpClient(VpnRoute? route, bool redirect = true) =>
        new(new SocketsHttpHandler
        {
            AllowAutoRedirect = redirect,
            UseProxy = route is not null,
            Proxy = route is null ? null : new WebProxy(route.Address),
            // Zonder VPN: dezelfde weg om namen op te zoeken als de pagina's zelf.
            ConnectCallback = route is not null ? null : async (context, stop) => new NetworkStream(await Socks.ConnectAsync(null, context.DnsEndPoint.Host, context.DnsEndPoint.Port, stop).ConfigureAwait(false), ownsSocket: true)
        }) { Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>Controleert een WireGuard-bestand voordat het gebruikt wordt. Geeft een foutmelding of null.</summary>
    public static string? ValidateWireGuard(string path)
    {
        if (!File.Exists(path)) return "The WireGuard file does not exist.";
        return new FileInfo(path).Length > WireGuardFile.Largest ? "This file is too large for a WireGuard file." : ValidateWireGuardText(File.ReadAllText(path));
    }

    public static string? ValidateWireGuardText(string text)
    {
        string section = "";
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Split('#')[0].Trim();
            if (line.StartsWith('[')) { section = line.Trim('[', ']').Trim(); continue; }
            int equals = line.IndexOf('=');
            if (equals > 0 && line[(equals + 1)..].Trim().Length > 0) found.Add($"{section}.{line[..equals].Trim()}");
        }
        foreach (var needed in (string[])["Interface.PrivateKey", "Interface.Address", "Peer.PublicKey", "Peer.Endpoint"])
            if (!found.Contains(needed)) return $"The WireGuard file is missing {needed.Replace(".", " → ")}.";
        if (!found.Contains("Interface.DNS"))
            return "The WireGuard file is missing Interface → DNS. Without that line, names would be looked up outside the VPN.";
        return null;
    }
}

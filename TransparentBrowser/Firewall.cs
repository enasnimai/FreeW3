using System.Net;

namespace TransparentBrowser;

public enum FirewallMode { Normal, Strict, Locked }
public enum FirewallReason { None, Rule, HomeNetwork, Insecure, ThirdParty, NotListed }

/// <summary>Wat de firewall apart kan weigeren. Bij een regel: over welke soort ze gaat; None is alles.</summary>
[Flags]
public enum FirewallParts
{
    None = 0, Home = 1, Insecure = 2, List = 4, Scripts = 8, Frames = 16, Data = 32, Images = 64, Styles = 128, Fonts = 256, Media = 512, Other = 1024,
    Kinds = Scripts | Frames | Data | Images | Styles | Fonts | Media | Other
}

/// <summary>Een eigen regel: op deze site (* is overal) mag dit doel (* is alles) wel of niet, eventueel alleen voor één soort of poort.</summary>
public sealed record FirewallRule(string Site, string Target, bool Allow, FirewallParts Kinds = FirewallParts.None, int Port = 0)
{
    public string What => (Target == "*" ? "everything" : Target) + (Port > 0 ? $", port {Port}" : "") + (Kinds == FirewallParts.None ? "" : $", only {Firewall.PartsText(Kinds)}");
    public override string ToString() => $"{(Allow ? "Allow" : "Deny")}: {What}{(Site == "*" ? " on all sites" : $" on {Site}")}";

    public bool Fits(string site, string target, FirewallParts kind, int port) => (Site == "*" || Site == site) && (Target == "*" || Target == target) && (Kinds == FirewallParts.None || Kinds.HasFlag(kind)) && (Port == 0 || Port == port);

    /// <summary>De nauwkeurigste regel wint: eerst het doel, dan de site, de soort en de poort.</summary>
    public int Precision => (Target == "*" ? 0 : 8) + (Site == "*" ? 0 : 4) + (Kinds == FirewallParts.None ? 0 : 2) + (Port == 0 ? 0 : 1);
    public bool Same(FirewallRule other) => (Site, Target, Kinds, Port) == (other.Site, other.Target, other.Kinds, other.Port);
}

/// <summary>
/// De firewall van de browser. Normaal schermt het thuisnetwerk af, Streng ook alles van derden dat code of gegevens uitwisselt
/// en onversleuteld verkeer, Slot laat alleen sites toe die op je lijst staan.
/// </summary>
public static class Firewall
{
    public const string Everywhere = "*";

    // Bedrijven die hun eigen site over meer domeinen verdelen; zonder dit werkt Streng bij hen niet.
    private static readonly string[][] Families =
    [
        ["google.com", "google.be", "google.nl", "gstatic.com", "googleapis.com", "googleusercontent.com", "youtube.com", "youtube-nocookie.com", "ytimg.com", "googlevideo.com", "ggpht.com"],
        ["microsoft.com", "live.com", "office.com", "office.net", "office365.com", "outlook.com", "microsoftonline.com", "msauth.net", "msftauth.net", "live.net", "bing.com", "sharepoint.com", "cloud.microsoft", "static.microsoft"],
        ["wikipedia.org", "wikimedia.org", "wikidata.org", "wiktionary.org"], ["github.com", "githubassets.com", "githubusercontent.com", "github.io"],
        ["facebook.com", "facebook.net", "fbcdn.net", "messenger.com", "instagram.com", "cdninstagram.com", "whatsapp.com", "whatsapp.net"],
        ["amazon.com", "amazon.com.be", "amazon.nl", "amazon.de", "amazon.fr", "media-amazon.com", "ssl-images-amazon.com"], ["claude.ai", "claude.com", "anthropic.com"], ["chatgpt.com", "openai.com", "oaistatic.com", "oaiusercontent.com"], ["grok.com", "x.ai"],
        ["hln.be", "dpgmedia.be", "dpgmedia.net", "vtm.be"], ["twitter.com", "x.com", "twimg.com"], ["apple.com", "icloud.com", "cdn-apple.com"], ["duckduckgo.com", "duck.co"], ["reddit.com", "redd.it", "redditstatic.com", "redditmedia.com"]
    ];

    private static readonly string[] LocalEndings = [".local", ".lan", ".home", ".internal", ".home.arpa", ".localhost", ".localdomain", ".fritz.box"];
    private static readonly string[] LocalNames = ["fritz.box", "myfritz.box", "routerlogin.net", "tplinkwifi.net", "speedport.ip"];

    /// <summary>Hoort dit adres bij je eigen pc of thuisnetwerk? Een gewone naam die stiekem naar een lokaal adres wijst, is hier niet te herkennen.</summary>
    public static bool IsLocal(string host)
    {
        host = host.Trim('[', ']').TrimEnd('.').ToLowerInvariant();
        if (IPAddress.TryParse(host, out var ip)) return Subnet.IsPrivate(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any);
        return host.Length > 0 && (!host.Contains('.') || LocalNames.Contains(host) || LocalEndings.Any(e => host.EndsWith(e, StringComparison.Ordinal)));
    }

    /// <summary>Waar een regel over gaat: een heel domein, of bij een lokaal adres precies dat toestel.</summary>
    public static string TargetOf(string host)
    {
        host = host.Trim('[', ']').TrimEnd('.').ToLowerInvariant();
        return IsLocal(host) ? host : Domains.Registrable(host);
    }

    public static bool SameOwner(string a, string b) => a == b || Families.Any(f => f.Contains(a) && f.Contains(b));

    /// <param name="page">De pagina in de adresbalk; leeg of about:blank als die er nog niet is.</param>
    /// <param name="main">true voor de pagina zelf, die je opent.</param>
    public static FirewallReason Decide(BrowserSettings settings, string page, Uri request, RequestType type, bool main)
    {
        var blocked = PartsOf(settings);
        var target = TargetOf(request.IdnHost);
        bool local = IsLocal(request.IdnHost);
        bool insecure = !local && request.Scheme is "http" or "ws" && !local && !settings.FirewallInsecure.Contains(target) && blocked.HasFlag(FirewallParts.Insecure);
        bool listed = settings.FirewallSites.Any(s => SameOwner(s, target));
        if (main) return blocked.HasFlag(FirewallParts.List) && !listed ? FirewallReason.NotListed : insecure ? FirewallReason.Insecure : FirewallReason.None;

        var site = Uri.TryCreate(page, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? uri : null;
        var from = site is null ? "" : TargetOf(site.IdnHost);
        var kind = PartOf(type);
        var rule = settings.AllFirewallRules.Where(r => r.Fits(from, target, kind, request.Port)).OrderBy(r => r.Precision).LastOrDefault(); // OrderBy houdt de volgorde: bij gelijke stand telt de laatste.
        // "Alles toestaan" opent nooit je thuisnetwerk; daarvoor moet het toestel zelf in de regel staan.
        if (rule is not null && !(rule.Allow && rule.Target == Everywhere && local)) return rule.Allow ? FirewallReason.None : FirewallReason.Rule;

        bool pageLocal = site is not null && IsLocal(site.IdnHost);
        if (local) return pageLocal || !blocked.HasFlag(FirewallParts.Home) ? FirewallReason.None : FirewallReason.HomeNetwork;
        if (site is null) return FirewallReason.None;
        if (insecure && !settings.FirewallInsecure.Contains(from)) return FirewallReason.Insecure;
        if (SameOwner(from, target) || blocked.HasFlag(FirewallParts.List) && listed || !blocked.HasFlag(kind)) return FirewallReason.None;
        return blocked.HasFlag(FirewallParts.List) ? FirewallReason.NotListed : FirewallReason.ThirdParty;
    }

    /// <summary>Wat een stand weigert. In Streng blijven beelden, opmaak, lettertypes en video werken: die voeren geen code uit.</summary>
    public static FirewallParts PartsOf(FirewallMode mode) => mode switch
    {
        FirewallMode.Strict => FirewallParts.Home | FirewallParts.Insecure | FirewallParts.Scripts | FirewallParts.Frames | FirewallParts.Data | FirewallParts.Other,
        FirewallMode.Locked => FirewallParts.Home | FirewallParts.Insecure | FirewallParts.List | FirewallParts.Kinds,
        _ => FirewallParts.Home
    };

    public static FirewallParts PartsOf(BrowserSettings settings) => settings.FirewallCustom ?? PartsOf(settings.Firewall);

    private static FirewallParts PartOf(RequestType type) => type switch
    {
        RequestType.Script => FirewallParts.Scripts, RequestType.Subdocument or RequestType.Document => FirewallParts.Frames, RequestType.Xhr or RequestType.WebSocket => FirewallParts.Data, RequestType.Image => FirewallParts.Images,
        RequestType.Stylesheet => FirewallParts.Styles, RequestType.Font => FirewallParts.Fonts, RequestType.Media => FirewallParts.Media, _ => FirewallParts.Other
    };

    /// <summary>De onderdelen met hun uitleg, in de volgorde van het tabblad.</summary>
    public static readonly (FirewallParts Part, string Name, string Text)[] Parts =
    [
        (FirewallParts.Home, "Home network and own PC", "Websites cannot reach your router, NAS, printer or programs on your PC. Best left on."),
        (FirewallParts.Insecure, "Without HTTPS", "Pages and parts that travel the internet unencrypted."),
        (FirewallParts.List, "Sites not on my list", "Only sites on your list open."),
        (FirewallParts.Scripts, "Scripts", "Code from other sites. Many sites need some of it, for example for payments or signing in."),
        (FirewallParts.Frames, "Embedded frames", "Another site inside part of the page, such as videos, maps and comments."),
        (FirewallParts.Data, "Data", "What a page exchanges with other sites in the background."),
        (FirewallParts.Images, "Images", "Including the invisible images trackers use to follow you."),
        (FirewallParts.Styles, "Styles", "Without styles from other sites, some pages look bare."),
        (FirewallParts.Fonts, "Fonts", "Without these, icons sometimes disappear too."),
        (FirewallParts.Media, "Video and sound", "Clips that come from another site."),
        (FirewallParts.Other, "Other", "Pings, reports and everything that fits nowhere else.")
    ];

    public static string PartsText(FirewallParts parts) => string.Join(", ", Parts.Where(p => parts.HasFlag(p.Part)).Select(p => p.Name.ToLowerInvariant().Replace(" pc", " PC").Replace("https", "HTTPS")));

    // ---- Uitvoeren en inlezen ----

    private sealed record Export(int FreeW3Firewall, FirewallMode Mode, FirewallParts? Custom, List<FirewallRule> Rules, List<string> Sites, List<string> Insecure);

    public static string ToJson(BrowserSettings s) =>
        System.Text.Json.JsonSerializer.Serialize(new Export(1, s.Firewall, s.FirewallCustom, s.FirewallRules, s.FirewallSites, s.FirewallInsecure), new System.Text.Json.JsonSerializerOptions { WriteIndented = true });

    /// <summary>Voegt regels uit een bestand toe. De stand zelf verandert niet, en wat niet klopt, wordt overgeslagen.</summary>
    /// <returns>Hoeveel regels erbij kwamen, of null als het geen bestand van FreeW3 is.</returns>
    public static int? Import(BrowserSettings s, string json)
    {
        Export? data;
        try { data = System.Text.Json.JsonSerializer.Deserialize<Export>(json); } catch (System.Text.Json.JsonException) { return null; }
        if (data is not { FreeW3Firewall: 1 }) return null;
        static bool Name(string? host) => host is { Length: > 0 and < 254 } && Uri.TryCreate($"http://{(host.Contains(':') ? $"[{host}]" : host)}/", UriKind.Absolute, out var uri) && TargetOf(uri.IdnHost) == host;
        int count = 0;
        foreach (var rule in data.Rules ?? [])
            if (rule is not null && (rule.Site == Everywhere || Name(rule.Site)) && (rule.Target == Everywhere || Name(rule.Target)) && rule.Port is >= 0 and <= 65535 && (rule.Kinds & ~FirewallParts.Kinds) == 0 && !s.FirewallRules.Contains(rule)) { s.SetFirewallRule(rule); count++; }
        foreach (var (from, to) in new[] { (data.Sites, s.FirewallSites), (data.Insecure, s.FirewallInsecure) }) foreach (var site in from ?? []) if (Name(site) && !to.Contains(site)) { to.Add(site); count++; }
        return count;
    }

    public static string Explain(FirewallReason reason) => reason switch
    {
        FirewallReason.Rule => "your rule",
        FirewallReason.HomeNetwork => "a website wants to reach a device on your home network or your PC",
        FirewallReason.Insecure => "not encrypted (http)",
        FirewallReason.ThirdParty => "code or data from another site",
        FirewallReason.NotListed => "not on your list",
        _ => ""
    };

    public static string Describe(FirewallMode mode) => mode switch
    {
        FirewallMode.Strict => "Strict: websites cannot reach your home network, scripts and data from other sites are denied, and so are http pages. If a site does not work, allow what it needs.",
        FirewallMode.Locked => "Lockdown: only sites on your list open. Everything else is denied, including what those sites load from elsewhere.",
        _ => "Normal: websites work as always, but cannot reach devices on your home network or programs on your PC."
    };

    public static string Name(BrowserSettings settings) => settings.FirewallCustom is null ? Name(settings.Firewall) : "Custom";
    public static string Describe(BrowserSettings settings) => settings.FirewallCustom is not { } parts ? Describe(settings.Firewall)
        : parts == FirewallParts.None ? "Custom: nothing is denied, except by your own rules." : $"Custom: denied are {PartsText(parts)}{((parts & FirewallParts.Kinds) == 0 ? "" : " from other sites")}, and whatever your own rules say.";
    public static string Name(FirewallMode mode) => mode switch { FirewallMode.Strict => "Strict", FirewallMode.Locked => "Lockdown", _ => "Normal" };

    /// <summary>De pagina die je ziet in plaats van een geweigerde site. Alleen met de code erin mag ze iets aan de browser vragen.</summary>
    public static string BlockPage(string url, FirewallReason reason, string code)
    {
        var uri = new Uri(url);
        string Safe(string text) => WebUtility.HtmlEncode(text);
        var host = Safe(uri.IdnHost);
        bool insecure = reason == FirewallReason.Insecure;
        var secure = new UriBuilder(uri) { Scheme = "https", Port = uri.IsDefaultPort ? -1 : uri.Port }.Uri.AbsoluteUri;
        return $$"""
            <!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>Denied: {{host}}</title><style>
            body{margin:0;min-height:100vh;display:grid;place-items:center;background:#0f1317;color:#d7dde2;font:17px/1.6 "Segoe UI Variable Text","Segoe UI",system-ui,sans-serif}
            main{max-width:560px;padding:32px 24px}h1{margin:0 0 12px;color:#fff;font-size:28px;line-height:1.25;overflow-wrap:anywhere}p{margin:0 0 16px}
            .b{display:inline-block;margin:6px 10px 6px 0;padding:10px 18px;border:0;border-radius:7px;font:inherit;text-decoration:none;cursor:pointer;background:#2b3640;color:#fff}.p{background:#00e5ff;color:#001a1f}
            :focus-visible{outline:2px solid #fff;outline-offset:3px}</style></head><body><main>
            <h1>{{(insecure ? $"{host} is not encrypted" : $"{host} is not on your list")}}</h1>
            <p>{{(insecure ? "The firewall is set to Strict or Lockdown and denies pages without HTTPS. Others on your network could read along." : "The firewall is set to Lockdown. Only sites you add yourself open.")}}</p>
            {{(insecure ? $"<a class=\"b p\" href=\"{Safe(secure)}\">Open with HTTPS</a><button class=\"b\" id=\"ok\">Open without HTTPS anyway</button>" : "<button class=\"b p\" id=\"ok\">Add to my list</button>")}}
            </main><script nonce="{{code}}">document.getElementById('ok').onclick=()=>{location.href='{{StartPage.Allow}}{{code}}'};</script></body></html>
            """;
    }

    public static string BlockHeaders(string code) =>
        $"Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nContent-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; script-src 'nonce-{code}'; frame-ancestors 'none'; base-uri 'none'";
}

/// <summary>Geweigerde verzoeken, samengeteld per site en doel.</summary>
public sealed class FirewallHit(string site, string target, FirewallReason reason)
{
    public string Site => site;
    public string Target => target;
    public FirewallReason Reason => reason;
    public SortedSet<string> Kinds { get; } = [];
    public int Count { get; set; }
    public DateTime Last { get; set; }
}

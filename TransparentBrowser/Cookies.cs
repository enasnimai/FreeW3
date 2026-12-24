using System.Text.Json;
using System.Text.Json.Nodes;

namespace TransparentBrowser;

/// <summary>Eén cookie zoals de motor hem bewaart.</summary>
public sealed record CookieItem(string Name, string Value, string Domain, string Path, DateTime? Expires, bool HttpOnly, bool Secure, string SameSite, string Partition)
{
    public string Host => Domain.TrimStart('.').ToLowerInvariant();
    public string Site => Domains.Registrable(Host);

    /// <summary>De site waarbinnen een afgeschermde cookie geldt; leeg voor een gewone.</summary>
    public string Within => Partition.Length > 0 && JsonNode.Parse(Partition) is JsonObject key && Uri.TryCreate(key["topLevelSite"]?.ToString(), UriKind.Absolute, out var uri) ? uri.Host : "";

    public static List<CookieItem> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty("cookies").EnumerateArray().Select(c =>
        {
            string Text(string name) => c.TryGetProperty(name, out var v) ? v.ToString() : "";
            bool Flag(string name) => c.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
            double seconds = c.TryGetProperty("expires", out var e) && e.TryGetDouble(out var s) ? s : -1;
            // Zonder datum: weg bij het sluiten van de browser.
            DateTime? expires = Flag("session") || seconds <= 0 ? null : DateTimeOffset.FromUnixTimeSeconds((long)Math.Min(seconds, 253402300799)).LocalDateTime;
            return new CookieItem(Text("name"), Text("value"), Text("domain"), Text("path"), expires, Flag("httpOnly"), Flag("secure"), Text("sameSite"),
                c.TryGetProperty("partitionKey", out var key) ? key.ValueKind == JsonValueKind.Object ? key.GetRawText() : key.ToString() is { Length: > 0 } site ? new JsonObject { ["topLevelSite"] = site }.ToJsonString() : "" : "");
        }).ToList();
    }

    /// <summary>De vraag aan de motor om precies deze cookie te wissen.</summary>
    public string DeleteArguments()
    {
        var arguments = new JsonObject { ["name"] = Name, ["domain"] = Domain, ["path"] = Path };
        if (Partition.Length > 0) arguments["partitionKey"] = JsonNode.Parse(Partition);
        return arguments.ToJsonString();
    }

    public string Until(DateTime now) => Expires is not { } date ? "bij het sluiten"
        : (date - now).TotalHours < 24 ? "binnen een dag" : $"{date:dd/MM/yyyy}";

    public string Traits() => string.Join(", ", new[]
    {
        Secure ? "alleen via HTTPS" : "ook zonder HTTPS", HttpOnly ? "niet leesbaar voor scripts" : "leesbaar voor scripts",
        SameSite == "None" ? "ook vanaf andere sites" : "", Within.Length > 0 ? $"alleen binnen {Within}" : ""
    }.Where(t => t.Length > 0));
}

public enum CookieKind { Unknown, Login, Security, Choice, Tracking }

/// <summary>Waarvoor een cookie dient, afgeleid uit zijn naam. Zekerheid is er niet: een site kiest die namen zelf.</summary>
public static class CookieAdvice
{
    private static readonly (string Prefix, CookieKind Kind, string Text)[] Known =
    [
        ("_ga", CookieKind.Tracking, "Google Analytics: herkent je bij elk bezoek"), ("_gid", CookieKind.Tracking, "Google Analytics: herkent je bij elk bezoek"),
        ("_gcl_", CookieKind.Tracking, "Google Ads: koppelt een klik aan een advertentie"), ("_gat", CookieKind.Tracking, "Google Analytics"),
        ("__utm", CookieKind.Tracking, "Google Analytics (oud)"), ("_fbp", CookieKind.Tracking, "Facebook: herkent je over sites heen"), ("_fbc", CookieKind.Tracking, "Facebook: klik op een advertentie"),
        ("_uet", CookieKind.Tracking, "Microsoft Advertising"), ("_clck", CookieKind.Tracking, "Microsoft Clarity: kijkt mee hoe je de site gebruikt"), ("_clsk", CookieKind.Tracking, "Microsoft Clarity: kijkt mee hoe je de site gebruikt"),
        ("MUID", CookieKind.Tracking, "Microsoft: herkent je browser"), ("IDE", CookieKind.Tracking, "Google DoubleClick: advertenties"), ("test_cookie", CookieKind.Tracking, "Google DoubleClick: test of cookies mogen"),
        ("_hj", CookieKind.Tracking, "Hotjar: kijkt mee hoe je de site gebruikt"), ("_tt_", CookieKind.Tracking, "TikTok: advertenties"), ("_ttp", CookieKind.Tracking, "TikTok: advertenties"),
        ("_pin_", CookieKind.Tracking, "Pinterest: advertenties"), ("_scid", CookieKind.Tracking, "Snapchat: advertenties"), ("cto_", CookieKind.Tracking, "Criteo: advertenties"),
        ("_pk_", CookieKind.Tracking, "Matomo: bezoekcijfers"), ("AMP_", CookieKind.Tracking, "Amplitude: bezoekcijfers"), ("mp_", CookieKind.Tracking, "Mixpanel: bezoekcijfers"), ("__gads", CookieKind.Tracking, "Google: advertenties"), ("__gpi", CookieKind.Tracking, "Google: advertenties"),
        ("cf_clearance", CookieKind.Security, "Cloudflare: je bent al als mens herkend"), ("__cf", CookieKind.Security, "Cloudflare: houdt robots tegen"), ("_cfuvid", CookieKind.Security, "Cloudflare: houdt robots tegen"),
        ("OptanonConsent", CookieKind.Choice, "Onthoudt je cookiekeuze"), ("OptanonAlert", CookieKind.Choice, "Onthoudt je cookiekeuze"), ("euconsent", CookieKind.Choice, "Onthoudt je cookiekeuze"), ("CookieConsent", CookieKind.Choice, "Onthoudt je cookiekeuze"), ("didomi", CookieKind.Choice, "Onthoudt je cookiekeuze")
    ];

    public static (CookieKind Kind, string Text) Explain(string name)
    {
        foreach (var known in Known)
            if (known.Prefix.Length <= 4 && !known.Prefix.Contains('_') ? name == known.Prefix : name.StartsWith(known.Prefix, StringComparison.Ordinal)) return (known.Kind, known.Text);
        bool Has(params string[] parts) => parts.Any(p => name.Contains(p, StringComparison.OrdinalIgnoreCase));
        return Has("csrf", "xsrf") ? (CookieKind.Security, "Waarschijnlijk beveiliging van formulieren")
            : Has("consent", "gdpr", "cookiepolicy") ? (CookieKind.Choice, "Waarschijnlijk je cookiekeuze")
            : Has("sess", "auth", "login", "token", "remember", "jwt", "logged") || name.EndsWith("sid", StringComparison.OrdinalIgnoreCase) ? (CookieKind.Login, "Waarschijnlijk je aanmelding of sessie")
            : Has("lang", "locale", "theme", "pref", "currency", "country") ? (CookieKind.Choice, "Waarschijnlijk een voorkeur, zoals taal")
            : (CookieKind.Unknown, "Onbekend");
    }

    public static string Summary(IEnumerable<CookieItem> cookies, bool tracker)
    {
        var kinds = cookies.Select(c => Explain(c.Name).Kind).ToHashSet();
        var parts = new List<string>();
        if (kinds.Contains(CookieKind.Login)) parts.Add("aanmelding of sessie");
        if (tracker) parts.Add("staat op de adblocklijst"); else if (kinds.Contains(CookieKind.Tracking)) parts.Add("volgen");
        if (kinds.Contains(CookieKind.Choice)) parts.Add("voorkeuren");
        if (kinds.Contains(CookieKind.Security)) parts.Add("beveiliging");
        return parts.Count == 0 ? kinds.Count == 0 ? "" : "Onbekend" : char.ToUpper(parts[0][0]) + string.Join(", ", parts)[1..];
    }

    /// <summary>Waar een site buiten cookies nog gegevens kan bewaren.</summary>
    public static IEnumerable<string> Origins(string site, IEnumerable<CookieItem> cookies) =>
        cookies.Where(c => c.Site == site).Select(c => c.Host).Concat(site.Contains('.') ? [site, "www." + site] : [site]).Distinct().SelectMany(h => new[] { "https://" + h, "http://" + h });
}

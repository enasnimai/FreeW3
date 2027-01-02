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

    /// <summary>De vraag aan de motor om na het wissen alleen de cookies van deze sites terug te zetten, precies zoals ze waren.</summary>
    /// <param name="json">Het antwoord van de motor met alle cookies.</param>
    /// <returns>Null: er is niets terug te zetten.</returns>
    public static string? Keep(string json, IReadOnlyCollection<string> sites)
    {
        var raw = JsonNode.Parse(json)!["cookies"]!.AsArray();
        var list = new JsonArray();
        foreach (var (cookie, index) in Parse(json).Select((c, i) => (c, i)))
        {
            // Een cookie die een beschermde site binnen een andere site bewaarde, zou je daar toch herkenbaar maken.
            if (!sites.Contains(cookie.Site) || cookie.Within.Length > 0 && !sites.Contains(Domains.Registrable(cookie.Within))) continue;
            var back = new JsonObject { ["name"] = cookie.Name, ["value"] = cookie.Value, ["path"] = cookie.Path, ["secure"] = cookie.Secure, ["httpOnly"] = cookie.HttpOnly };
            // Zonder punt geldt ze alleen voor precies die naam; met "domain" erbij zou ze ook voor onderliggende namen gelden.
            if (cookie.Domain.StartsWith('.')) back["domain"] = cookie.Domain;
            else back["url"] = $"{(cookie.Secure ? "https" : "http")}://{cookie.Domain}{cookie.Path}";
            if (cookie.SameSite.Length > 0) back["sameSite"] = cookie.SameSite;
            if (cookie.Expires is not null) back["expires"] = raw[index]!["expires"]!.DeepClone();
            if (cookie.Partition.Length > 0) back["partitionKey"] = JsonNode.Parse(cookie.Partition);
            // De motor stuurt een cookie alleen naar de poort en het soort verbinding waar ze vandaan komt.
            foreach (var bound in (string[])["sourceScheme", "sourcePort", "priority"]) if (raw[index]![bound] is { } value) back[bound] = value.DeepClone();
            list.Add(back);
        }
        return list.Count == 0 ? null : new JsonObject { ["cookies"] = list }.ToJsonString();
    }

    public string Until(DateTime now) => Expires is not { } date ? "on exit"
        : (date - now).TotalHours < 24 ? "within a day" : $"{date:dd/MM/yyyy}";

    public string Traits() => string.Join(", ", new[]
    {
        Secure ? "only over HTTPS" : "also without HTTPS", HttpOnly ? "not readable by scripts" : "readable by scripts",
        SameSite == "None" ? "also from other sites" : "", Within.Length > 0 ? $"only within {Within}" : ""
    }.Where(t => t.Length > 0));
}

public enum CookieKind { Unknown, Login, Security, Choice, Tracking }

/// <summary>Waarvoor een cookie dient, afgeleid uit zijn naam. Zekerheid is er niet: een site kiest die namen zelf.</summary>
public static class CookieAdvice
{
    private static readonly (string Prefix, CookieKind Kind, string Text)[] Known =
    [
        ("_ga", CookieKind.Tracking, "Google Analytics: recognizes you on every visit"), ("_gid", CookieKind.Tracking, "Google Analytics: recognizes you on every visit"),
        ("_gcl_", CookieKind.Tracking, "Google Ads: links a click to an ad"), ("_gat", CookieKind.Tracking, "Google Analytics"),
        ("__utm", CookieKind.Tracking, "Google Analytics (old)"), ("_fbp", CookieKind.Tracking, "Facebook: recognizes you across sites"), ("_fbc", CookieKind.Tracking, "Facebook: click on an ad"),
        ("_uet", CookieKind.Tracking, "Microsoft Advertising"), ("_clck", CookieKind.Tracking, "Microsoft Clarity: watches how you use the site"), ("_clsk", CookieKind.Tracking, "Microsoft Clarity: watches how you use the site"),
        ("MUID", CookieKind.Tracking, "Microsoft: recognizes your browser"), ("IDE", CookieKind.Tracking, "Google DoubleClick: ads"), ("test_cookie", CookieKind.Tracking, "Google DoubleClick: tests whether cookies are allowed"),
        ("_hj", CookieKind.Tracking, "Hotjar: watches how you use the site"), ("_tt_", CookieKind.Tracking, "TikTok: ads"), ("_ttp", CookieKind.Tracking, "TikTok: ads"),
        ("_pin_", CookieKind.Tracking, "Pinterest: ads"), ("_scid", CookieKind.Tracking, "Snapchat: ads"), ("cto_", CookieKind.Tracking, "Criteo: ads"),
        ("_pk_", CookieKind.Tracking, "Matomo: visitor statistics"), ("AMP_", CookieKind.Tracking, "Amplitude: visitor statistics"), ("mp_", CookieKind.Tracking, "Mixpanel: visitor statistics"), ("__gads", CookieKind.Tracking, "Google: ads"), ("__gpi", CookieKind.Tracking, "Google: ads"),
        ("cf_clearance", CookieKind.Security, "Cloudflare: you were already recognized as human"), ("__cf", CookieKind.Security, "Cloudflare: keeps bots out"), ("_cfuvid", CookieKind.Security, "Cloudflare: keeps bots out"),
        ("OptanonConsent", CookieKind.Choice, "Remembers your cookie choice"), ("OptanonAlert", CookieKind.Choice, "Remembers your cookie choice"), ("euconsent", CookieKind.Choice, "Remembers your cookie choice"), ("CookieConsent", CookieKind.Choice, "Remembers your cookie choice"), ("didomi", CookieKind.Choice, "Remembers your cookie choice")
    ];

    public static (CookieKind Kind, string Text) Explain(string name)
    {
        foreach (var known in Known)
            if (known.Prefix.Length <= 4 && !known.Prefix.Contains('_') ? name == known.Prefix : name.StartsWith(known.Prefix, StringComparison.Ordinal)) return (known.Kind, known.Text);
        bool Has(params string[] parts) => parts.Any(p => name.Contains(p, StringComparison.OrdinalIgnoreCase));
        return Has("csrf", "xsrf") ? (CookieKind.Security, "Probably form security")
            : Has("consent", "gdpr", "cookiepolicy") ? (CookieKind.Choice, "Probably your cookie choice")
            : Has("sess", "auth", "login", "token", "remember", "jwt", "logged") || name.EndsWith("sid", StringComparison.OrdinalIgnoreCase) ? (CookieKind.Login, "Probably your sign-in or session")
            : Has("lang", "locale", "theme", "pref", "currency", "country") ? (CookieKind.Choice, "Probably a preference, such as language")
            : (CookieKind.Unknown, "Unknown");
    }

    public static string Summary(IEnumerable<CookieItem> cookies, bool tracker)
    {
        var kinds = cookies.Select(c => Explain(c.Name).Kind).ToHashSet();
        var parts = new List<string>();
        if (kinds.Contains(CookieKind.Login)) parts.Add("sign-in or session");
        if (tracker) parts.Add("is on the ad block list"); else if (kinds.Contains(CookieKind.Tracking)) parts.Add("tracking");
        if (kinds.Contains(CookieKind.Choice)) parts.Add("preferences");
        if (kinds.Contains(CookieKind.Security)) parts.Add("security");
        return parts.Count == 0 ? kinds.Count == 0 ? "" : "Unknown" : char.ToUpper(parts[0][0]) + string.Join(", ", parts)[1..];
    }

    /// <summary>Waar een site buiten cookies nog gegevens kan bewaren.</summary>
    public static IEnumerable<string> Origins(string site, IEnumerable<CookieItem> cookies) =>
        cookies.Where(c => c.Site == site).Select(c => c.Host).Concat(site.Contains('.') ? [site, "www." + site] : [site]).Distinct().SelectMany(h => new[] { "https://" + h, "http://" + h });
}

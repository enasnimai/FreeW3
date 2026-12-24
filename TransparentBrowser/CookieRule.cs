using System.IO;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TransparentBrowser;

/// <summary>
/// Cookies van derden blokkeren, met uitzonderingen per site. WebView2 heeft daar geen knop voor en de opstartopties van Chromium doen niets meer;
/// de voorkeur in het profiel van de motor werkt wel. Schrijven kan alleen terwijl de motor niet draait.
/// </summary>
public static class CookieRule
{
    /// <summary>Alle ingebedde sites (*) mogen cookies gebruiken zolang deze site in de adresbalk staat.</summary>
    private static string Pattern(string site) => site.Contains('.') && !IPAddress.TryParse(site, out _) ? $"*,[*.]{site}" : $"*,{site}";

    /// <returns>De nieuwe voorkeuren, of null als er niets te wijzigen of niets leesbaars is.</returns>
    public static string? Change(string? preferences, bool block, IReadOnlyCollection<string>? allowed = null)
    {
        JsonNode? root;
        try { root = string.IsNullOrWhiteSpace(preferences) ? new JsonObject() : JsonNode.Parse(preferences); }
        catch (JsonException) { return null; }
        if (root is not JsonObject all) return null;
        var before = all.DeepClone();
        var profile = Child(all, "profile");
        profile["cookie_controls_mode"] = block ? 1 : 0;
        profile["block_third_party_cookies"] = block;

        var wanted = (allowed ?? []).Select(Pattern).ToHashSet();
        var rules = profile["content_settings"]?["exceptions"]?["cookies"] as JsonObject;
        if (rules is null && wanted.Count > 0) rules = Child(Child(Child(profile, "content_settings"), "exceptions"), "cookies");
        if (rules is not null)
        {
            // De browser zelf heeft geen scherm voor deze regels; wat zo begint, komt dus van hier.
            foreach (var old in rules.Select(r => r.Key).Where(k => k.StartsWith("*,") && k != "*,*" && !wanted.Contains(k)).ToList()) rules.Remove(old);
            foreach (var key in wanted) if (rules[key]?["setting"]?.ToString() != "1") rules[key] = new JsonObject { ["last_modified"] = "0", ["setting"] = 1 };
        }
        return JsonNode.DeepEquals(before, all) ? null : all.ToJsonString();
    }

    private static JsonObject Child(JsonObject parent, string name)
    {
        if (parent[name] is JsonObject child) return child;
        parent[name] = child = new JsonObject();
        return child;
    }

    public static void Apply(string engineFolder, bool block, IReadOnlyCollection<string> allowed, params string[] profiles)
    {
        foreach (var name in profiles)
        {
            var file = Path.Combine(engineFolder, "EBWebView", name, "Preferences");
            if (Change(File.Exists(file) ? File.ReadAllText(file) : null, block, allowed) is not { } changed) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file + ".fw3", changed);
            File.Move(file + ".fw3", file, overwrite: true);
        }
    }
}

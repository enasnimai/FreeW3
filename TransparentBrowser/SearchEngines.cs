using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

public sealed record SearchEngine(string Id, string Name, string Search, string? Suggest);

public static partial class SearchEngines
{
    public const string CustomId = "eigen";

    public static readonly SearchEngine[] Known =
    [
        new("google", "Google", "https://www.google.com/search?q=%s", "https://suggestqueries.google.com/complete/search?client=firefox&q=%s"),
        new("bing", "Bing", "https://www.bing.com/search?q=%s", "https://api.bing.com/osjson.aspx?query=%s"),
        new("duckduckgo", "DuckDuckGo", "https://duckduckgo.com/?q=%s", "https://duckduckgo.com/ac/?type=list&q=%s"),
        new("startpage", "Startpage", "https://www.startpage.com/sp/search?query=%s", "https://www.startpage.com/osuggestions?q=%s"),
        new("yahoo", "Yahoo!", "https://search.yahoo.com/search?p=%s", "https://search.yahoo.com/sugg/gossip/gossip-us-ura/?output=fxjson&command=%s"),
        new("brave", "Brave Search", "https://search.brave.com/search?q=%s", "https://search.brave.com/api/suggest?q=%s")
    ];

    [GeneratedRegex(@"^(localhost|\d{1,3}(\.\d{1,3}){3}|\[[0-9a-f:]+\]|([^\s/?#:@]+\.)+[a-z][a-z0-9-]+)(:\d+)?([/?#]\S*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex AddressPattern();

    /// <returns>Het adres dat geopend moet worden, of null als de tekst een zoekopdracht is.</returns>
    public static string? AsAddress(string text)
    {
        text = text.Trim();
        if (Regex.IsMatch(text, "^[a-z][a-z0-9+.-]*://", RegexOptions.IgnoreCase)) return text;
        if (!AddressPattern().IsMatch(text)) return null;
        // Lokale adressen hebben zelden een certificaat.
        bool local = text.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) || char.IsAsciiDigit(text[0]) && Regex.IsMatch(text, @"^(10|127|192\.168|172\.(1[6-9]|2\d|3[01]))\.");
        return (local ? "http://" : "https://") + text;
    }

    public static string Url(SearchEngine engine, string query) => engine.Search.Replace("%s", Uri.EscapeDataString(query.Trim()));

    public static string Home(SearchEngine engine) => new Uri(engine.Search.Replace("%s", "")).GetLeftPart(UriPartial.Authority) + "/";

    public static bool IsValidTemplate(string url) => url.Contains("%s")
        && Uri.TryCreate(url.Replace("%s", "x"), UriKind.Absolute, out var uri) && uri.Scheme == "https"
        && uri.Host == (Uri.TryCreate(url.Replace("%s", "y"), UriKind.Absolute, out var other) ? other.Host : "");

    public static async Task<List<string>> SuggestAsync(HttpClient http, SearchEngine engine, string query)
    {
        try { return ParseSuggestions(await http.GetStringAsync(engine.Suggest!.Replace("%s", Uri.EscapeDataString(query))), query); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException) { return []; }
    }

    /// <summary>Alle zoekmachines gebruiken hetzelfde formaat: ["vraag", ["voorstel", …]].</summary>
    public static List<string> ParseSuggestions(string json, string query)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() < 2 || root[1].ValueKind != JsonValueKind.Array) return [];
            return root[1].EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => WebUtility.HtmlDecode(x.GetString()!))
                .Prepend(query).Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToList();
        }
        catch (JsonException) { return []; }
    }
}

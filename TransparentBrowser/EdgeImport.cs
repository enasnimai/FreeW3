using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TransparentBrowser;

public sealed record EdgeData(List<Favorite> Favorites, string? DownloadFolder, string? Language, int? Zoom, bool? SavePasswords, bool? Autofill);

/// <summary>Leest (alleen lezen) wat er uit het profiel van Edge of Chrome van deze gebruiker over te nemen is. Wachtwoorden en cookies blijven bewust buiten schot.</summary>
public static class EdgeImport
{
    /// <summary>Beide zijn op Chromium gebaseerd en bewaren hun gegevens op dezelfde manier.</summary>
    public static string UserData(string browser) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        browser == "Chrome" ? Path.Combine("Google", "Chrome", "User Data") : Path.Combine("Microsoft", "Edge", "User Data"));

    /// <returns>De map van het laatst gebruikte profiel, of null als die browser hier nooit gebruikt is.</returns>
    public static string? FindProfile(string userData)
    {
        var last = (Json(Path.Combine(userData, "Local State"))?["profile"] as JsonObject)?["last_used"]?.ToString();
        return new[] { last, "Default" }.Where(n => n is { Length: > 0 } && Path.GetFileName(n) == n)
            .Select(n => Path.Combine(userData, n!)).FirstOrDefault(p => File.Exists(Path.Combine(p, "Preferences")));
    }

    public static EdgeData Read(string profile)
    {
        var preferences = Json(Path.Combine(profile, "Preferences"));
        JsonNode? Get(string path) => path.Split('.').Aggregate(preferences, (node, name) => (node as JsonObject)?[name]);
        bool? Flag(string path) => Get(path) is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;

        int? zoom = null;
        // Chromium bewaart zoom als macht van 1,2: 0 is 100%.
        if ((Get("partition.default_zoom_level") as JsonObject)?.FirstOrDefault().Value is JsonValue level && level.TryGetValue<double>(out var power))
            zoom = (int)Math.Clamp(Math.Round(Math.Pow(1.2, power) * 100), 25, 500);

        var favorites = new List<Favorite>();
        // Chrome zet bladwijzers van een aangemeld account in een tweede bestand.
        foreach (var file in (string[])["Bookmarks", "AccountBookmarks"])
            if (Json(Path.Combine(profile, file))?["roots"] is JsonObject roots)
                foreach (var root in roots) Collect(root.Value, favorites, "", isRoot: true);
        return new EdgeData(favorites, Get("download.default_directory")?.ToString(),
            (Get("intl.selected_languages") ?? Get("intl.accept_languages"))?.ToString().Split(',')[0],
            zoom, Flag("credentials_enable_service"), Flag("autofill.profile_enabled"));
    }

    public static List<(string Folder, ExtensionInfo Info)> Extensions(string profile)
    {
        var root = Path.Combine(profile, "Extensions");
        if (!Directory.Exists(root)) return [];
        var result = new List<(string, ExtensionInfo)>();
        foreach (var folder in Directory.EnumerateDirectories(root))
        {
            var newest = Directory.EnumerateDirectories(folder).OrderByDescending(Directory.GetLastWriteTimeUtc).FirstOrDefault();
            if (newest is not null && ExtensionPackage.Read(newest) is { Id.Length: > 0 } info) result.Add((newest, info));
        }
        return result;
    }

    private static void Collect(JsonNode? node, List<Favorite> into, string folder, bool isRoot = false)
    {
        if (node is not JsonObject item) return;
        // De hoofdmappen (balk, overige) zijn geen echte mappen van jou.
        if (!isRoot && item["type"]?.ToString() == "folder") folder = FavoriteBook.CleanFolder($"{folder}/{item["name"]?.ToString().Replace('/', '-')}");
        if (item["type"]?.ToString() == "url" && item["url"]?.ToString() is { } url && url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            into.Add(new Favorite(item["name"]?.ToString() is { Length: > 0 } name ? name : url, url, folder));
        foreach (var child in item["children"] as JsonArray ?? []) Collect(child, into, folder);
    }

    private static JsonNode? Json(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); // De browser mag open staan.
            return JsonNode.Parse(stream);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }
}

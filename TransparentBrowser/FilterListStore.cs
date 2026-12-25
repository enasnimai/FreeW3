using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace TransparentBrowser;

/// <summary>Haalt de filterlijsten op, bewaart ze lokaal en ververst ze als ze ouder zijn dan vier dagen.</summary>
public sealed class FilterListStore(string folder)
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(4);

    public string OwnFilters => Path.Combine(folder, "eigen-filters.txt");

    public string CachePath(string url) =>
        Path.Combine(folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..16] + ".txt");

    public FilterEngine LoadCached(IEnumerable<string> urls)
    {
        Directory.CreateDirectory(folder);
        if (!File.Exists(OwnFilters))
            File.WriteAllText(OwnFilters, "! Eigen filters, één per regel. Voorbeeld:\n! ||reclame.voorbeeld.be^\n! voorbeeld.be##.banner\n");
        var texts = urls.Select(CachePath).Append(OwnFilters).Where(File.Exists).Select(File.ReadAllText).ToList();
        return FilterEngine.Load(texts);
    }

    /// <summary>Een regel uit het rechtermuismenu; geldt ook na een herstart.</summary>
    public void Remember(string rule)
    {
        var text = File.Exists(OwnFilters) ? File.ReadAllText(OwnFilters) : "";
        File.WriteAllText(OwnFilters, $"{text.TrimEnd()}\n{rule}\n".TrimStart());
    }

    public bool Forget(string rule)
    {
        if (!File.Exists(OwnFilters)) return false;
        var lines = File.ReadAllLines(OwnFilters).ToList();
        int at = lines.LastIndexOf(rule);
        if (at < 0) return false;
        lines.RemoveAt(at);
        File.WriteAllLines(OwnFilters, lines);
        return true;
    }

    public bool NeedsUpdate(IEnumerable<string> urls) =>
        urls.Any(u => !File.Exists(CachePath(u)) || DateTime.UtcNow - File.GetLastWriteTimeUtc(CachePath(u)) > MaxAge);

    /// <returns>Foutmeldingen; de oude lijst blijft staan als een download mislukt.</returns>
    public async Task<List<string>> UpdateAsync(IEnumerable<string> urls, HttpClient http, bool force = false)
    {
        Directory.CreateDirectory(folder);
        var errors = new List<string>();
        foreach (var url in urls)
        {
            if (!force && !NeedsUpdate([url])) continue;
            try
            {
                if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("alleen https is toegestaan");
                var text = await http.GetStringAsync(url);
                if (!text.TrimStart('\uFEFF', ' ', '\r', '\n').StartsWith("[Adblock", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("geen filterlijst");
                await File.WriteAllTextAsync(CachePath(url) + ".tmp", text);
                File.Move(CachePath(url) + ".tmp", CachePath(url), overwrite: true);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or TaskCanceledException)
            {
                errors.Add($"{url}: {ex.Message}");
            }
        }
        return errors;
    }
}

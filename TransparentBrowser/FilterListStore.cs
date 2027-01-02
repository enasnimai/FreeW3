using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace TransparentBrowser;

/// <summary>Haalt de filterlijsten op, bewaart ze lokaal en ververst ze als ze ouder zijn dan vier dagen.</summary>
public sealed class FilterListStore(string folder)
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(4);

    /// <summary>De lijsten van uBlock Origin zelf. Alleen die mogen ook de krachtigste scripts gebruiken.</summary>
    public const string Ublock = "https://ublockorigin.github.io/uAssets/filters/";
    public static readonly string[] UblockLists = [Ublock + "filters.min.txt", Ublock + "privacy.min.txt", Ublock + "unbreak.min.txt", Ublock + "quick-fixes.min.txt", Ublock + "badware.min.txt"];
    private static bool Trusted(string url) => UblockLists.Contains(url);

    /// <summary>Sites zoals YouTube veranderen snel; de lijst met spoedregels daarom vaker.</summary>
    private static TimeSpan AgeOf(string url) => url.Contains("quick-fixes") ? TimeSpan.FromHours(12) : MaxAge;

    public string OwnFilters => Path.Combine(folder, "eigen-filters.txt");

    public string CachePath(string url) =>
        Path.Combine(folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..16] + ".txt");

    public FilterEngine LoadCached(IEnumerable<string> urls)
    {
        Directory.CreateDirectory(folder);
        if (Given is null && !File.Exists(OwnFilters)) WriteOwn("! Your own filters, one per line. Example:\n! ||ads.example.com^\n! example.com##.banner\n");
        var texts = urls.Where(u => File.Exists(CachePath(u))).Select(u => (File.ReadAllText(CachePath(u)), Trusted(u))).Append((ReadOwn(), false)).ToList();
        return FilterEngine.Load(texts);
    }

    /// <summary>In een VPN-venster: de eigen filters zoals het hoofdvenster ze doorgaf. Er wordt dan niets gelezen of geschreven.</summary>
    public string? Given { get; init; }

    /// <summary>Er staan namen van sites in; met een slot is dit bestand dus versleuteld.</summary>
    public string ReadOwn() => Given ?? (File.Exists(OwnFilters) ? Encoding.UTF8.GetString(Secrets.Uncover(File.ReadAllBytes(OwnFilters))).TrimStart('\uFEFF') : "");

    public void WriteOwn(string text)
    {
        if (Given is not null) return;
        Directory.CreateDirectory(folder);
        Secrets.Write(OwnFilters, Secrets.Cover(Encoding.UTF8.GetBytes(text.ReplaceLineEndings("\n"))));
    }

    /// <summary>Neemt over wat er intussen elders bij kwam of wegging, zonder aan de rest van jouw tekst te raken.</summary>
    public static string Merge(string before, string elsewhere, string mine)
    {
        static List<string> Lines(string text) => text.ReplaceLineEndings("\n").Split('\n').ToList();
        var (old, now, text) = (Lines(before), Lines(elsewhere), Lines(mine));
        foreach (var gone in old.Except(now).Where(l => l.Length > 0)) text.Remove(gone);
        var fresh = now.Except(old).Except(text).Where(l => l.Length > 0).ToList();
        if (fresh.Count == 0) return string.Join('\n', text);
        return string.Join('\n', text).TrimEnd('\n') + "\n" + string.Join('\n', fresh) + "\n";
    }

    /// <returns>Hoeveel regels gelden, en de nummers van regels die geen filter zijn.</returns>
    public static (int Count, List<int> Wrong) Check(string text)
    {
        int count = 0;
        var wrong = new List<int>();
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line[0] == '!') continue;
            var one = FilterEngine.Load([line]);
            if (one.NetworkCount + one.UnderstoodCount > 0) count++; else wrong.Add(i + 1);
        }
        return (count, wrong);
    }

    /// <summary>Een regel uit het rechtermuismenu; geldt ook na een herstart.</summary>
    public void Remember(string rule)
    {
        WriteOwn($"{ReadOwn().TrimEnd()}\n{rule}\n".TrimStart());
    }

    public bool Forget(string rule)
    {
        var lines = ReadOwn().Split('\n').ToList();
        int at = lines.LastIndexOf(rule);
        if (at < 0) return false;
        lines.RemoveAt(at);
        WriteOwn(string.Join('\n', lines));
        return true;
    }

    public bool NeedsUpdate(IEnumerable<string> urls) =>
        urls.Any(u => !File.Exists(CachePath(u)) || DateTime.UtcNow - File.GetLastWriteTimeUtc(CachePath(u)) > AgeOf(u));

    /// <returns>Foutmeldingen; de oude lijst blijft staan als een download mislukt.</returns>
    public async Task<List<string>> UpdateAsync(IEnumerable<string> urls, HttpClient http, bool force = false, CancellationToken stop = default)
    {
        Directory.CreateDirectory(folder);
        var errors = new List<string>();
        foreach (var url in urls)
        {
            if (!force && !NeedsUpdate([url])) continue;
            try
            {
                if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("only https is allowed");
                var text = await http.GetStringAsync(url, stop);
                var start = text.TrimStart('\uFEFF', ' ', '\r', '\n');
                if (!start.StartsWith("[Adblock", StringComparison.OrdinalIgnoreCase) && !(Trusted(url) && start.StartsWith('!') && text.Length > 1000))
                    throw new InvalidDataException("not a filter list");
                await File.WriteAllTextAsync(CachePath(url) + ".tmp", text);
                File.Move(CachePath(url) + ".tmp", CachePath(url), overwrite: true);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or OperationCanceledException)
            {
                errors.Add($"{url}: {ex.Message}");
            }
        }
        return errors;
    }
}

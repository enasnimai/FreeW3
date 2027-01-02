using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace TransparentBrowser;

/// <summary>Een adres met zijn naam en de mappen waar het in staat. "" is geen map.</summary>
public sealed record SyncMark(string Url, string Title, IReadOnlyList<string> Folders)
{
    public bool Same(SyncMark other) => Title == other.Title && Folders.ToHashSet().SetEquals(other.Folders);
}

/// <summary>Wat er aan elke kant moet gebeuren. Er gebeurt niets voor jij het gezien hebt.</summary>
public sealed record SyncPlan(List<SyncMark> AddHere, List<SyncMark> ChangeHere, List<SyncMark> RemoveHere, List<SyncMark> AddThere, List<SyncMark> ChangeThere, List<SyncMark> RemoveThere, List<SyncMark> After)
{
    public bool Empty => AddHere.Count + ChangeHere.Count + RemoveHere.Count + AddThere.Count + ChangeThere.Count + RemoveThere.Count == 0;
    /// <summary>Er verdwijnt of verandert iets; dan is een kopie op zijn plaats.</summary>
    public bool Touches => ChangeHere.Count + RemoveHere.Count + ChangeThere.Count + RemoveThere.Count > 0;

    public string Text
    {
        get
        {
            static string Side(string where, int add, int change, int remove) => $"{where}: {add} added, {change} changed, {remove} removed.";
            var text = $"{Side("In FreeW3", AddHere.Count, ChangeHere.Count, RemoveHere.Count)} {Side("In Nextcloud", AddThere.Count, ChangeThere.Count, RemoveThere.Count)}";
            var gone = RemoveHere.Concat(RemoveThere).Select(m => m.Title).Take(6).ToList();
            return gone.Count == 0 ? text : $"{text}\nRemoved: {string.Join(", ", gone)}{(RemoveHere.Count + RemoveThere.Count > gone.Count ? "…" : "")}";
        }
    }
}

/// <summary>Beide kanten naast elkaar leggen, met wat er de vorige keer stond. Zo weten we of iets nieuw is of net verwijderd.</summary>
public static class SyncBook
{
    /// <summary>Nextcloud schrijft https://a.be als https://a.be/; voor ons is dat hetzelfde.</summary>
    public static string Key(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.AbsoluteUri : url;

    public static List<SyncMark> Of(IEnumerable<Favorite> favorites) => favorites.GroupBy(f => Key(f.Url)).Select(g => new SyncMark(g.First().Url, g.First().Title, g.Select(f => f.Folder).Distinct().ToList())).ToList();

    public static SyncPlan Plan(IEnumerable<SyncMark> here, IEnumerable<SyncMark> there, IEnumerable<SyncMark>? before)
    {
        Dictionary<string, SyncMark> Map(IEnumerable<SyncMark> marks) => marks.GroupBy(m => Key(m.Url)).ToDictionary(g => g.Key, g => g.First());
        var (a, b, old) = (Map(here), Map(there), Map(before ?? []));
        var plan = new SyncPlan([], [], [], [], [], [], []);
        foreach (var key in a.Keys.Concat(b.Keys).Distinct())
        {
            var (mine, theirs, was) = (a.GetValueOrDefault(key), b.GetValueOrDefault(key), old.GetValueOrDefault(key));
            if (mine is null)
            {
                // Hier weg: heb je het verwijderd, dan ook ginder, behalve als het daar intussen veranderde.
                if (was is not null && theirs!.Same(was)) { plan.RemoveThere.Add(theirs); continue; }
                plan.AddHere.Add(theirs!);
                plan.After.Add(theirs!);
            }
            else if (theirs is null)
            {
                if (was is not null && mine.Same(was)) { plan.RemoveHere.Add(mine); continue; }
                plan.AddThere.Add(mine);
                plan.After.Add(mine);
            }
            else
            {
                // Naam en mappen apart: elk volgt de kant die veranderde. Beide veranderd: wat hier staat, telt.
                bool SameFolders(SyncMark x, SyncMark y) => x.Folders.ToHashSet().SetEquals(y.Folders);
                var title = was is not null && mine.Title == was.Title ? theirs.Title : mine.Title;
                var folders = was is not null && SameFolders(mine, was) ? theirs.Folders : was is null && !SameFolders(mine, theirs) ? mine.Folders.Union(theirs.Folders).Where(f => f.Length > 0 || mine.Folders.Concat(theirs.Folders).All(x => x.Length == 0)).ToList() : mine.Folders;
                var both = new SyncMark(mine.Url, title, folders);
                if (!both.Same(mine)) plan.ChangeHere.Add(both);
                if (!both.Same(theirs)) plan.ChangeThere.Add(both with { Url = theirs.Url });
                plan.After.Add(both);
            }
        }
        return plan;
    }

    /// <summary>Wat jij intussen zelf wijzigde, blijft zoals het is; de volgende keer gaat het naar de andere kant.</summary>
    public static SyncPlan Spare(SyncPlan plan, IEnumerable<SyncMark> then, IEnumerable<SyncMark> now)
    {
        var (old, current) = (then.ToDictionary(m => Key(m.Url)), now.ToDictionary(m => Key(m.Url)));
        bool Untouched(SyncMark mark) => (old.GetValueOrDefault(Key(mark.Url)), current.GetValueOrDefault(Key(mark.Url))) is var (a, b) && (a is null ? b is null : b is not null && a.Same(b));
        return plan with { AddHere = plan.AddHere.Where(Untouched).ToList(), ChangeHere = plan.ChangeHere.Where(Untouched).ToList(), RemoveHere = plan.RemoveHere.Where(Untouched).ToList() };
    }

    /// <summary>Past de eigen lijst aan; de volgorde van wat blijft, verandert niet.</summary>
    public static List<Favorite> Apply(IReadOnlyList<Favorite> favorites, SyncPlan plan, IReadOnlyDictionary<string, string> vpns)
    {
        // Nextcloud kent geen VPN's: dezelfde pagina houdt die, ook in een andere map.
        var had = favorites.Where(f => VpnBook.For(f, vpns).Length > 0).GroupBy(f => Key(f.Url)).ToDictionary(g => g.Key, g => VpnBook.For(g.First(), vpns));
        Favorite Made(SyncMark mark, string folder) => VpnBook.Placed(new(mark.Title, mark.Url), folder, vpns, had.GetValueOrDefault(Key(mark.Url)));
        var gone = plan.RemoveHere.Select(m => Key(m.Url)).ToHashSet();
        var changed = plan.ChangeHere.ToDictionary(m => Key(m.Url));
        var result = new List<Favorite>();
        var placed = new HashSet<(string, string)>();
        foreach (var favorite in favorites)
        {
            var key = Key(favorite.Url);
            if (gone.Contains(key)) continue;
            if (!changed.TryGetValue(key, out var now)) { result.Add(favorite); continue; }
            if (now.Folders.Contains(favorite.Folder)) { if (placed.Add((key, favorite.Folder))) result.Add(favorite with { Title = now.Title }); }
            else if (now.Folders.FirstOrDefault(f => !placed.Contains((key, f)) && !favorites.Any(o => o.Folder == f && Key(o.Url) == key)) is { } moved) { placed.Add((key, moved)); result.Add(VpnBook.Placed(favorite with { Title = now.Title }, moved, vpns)); }
        }
        foreach (var mark in changed.Values) foreach (var folder in mark.Folders) if (placed.Add((Key(mark.Url), folder))) result.Add(Made(mark, folder));
        foreach (var mark in plan.AddHere) foreach (var folder in mark.Folders) result.Add(Made(mark, folder));
        return result;
    }
}

/// <summary>De app Bookmarks van je eigen Nextcloud. Floccus gebruikt dezelfde, dus je andere browsers zien hetzelfde.</summary>
public sealed class NextcloudBookmarks(HttpClient http, CloudLink link)
{
    private const int Root = -1;
    private readonly Dictionary<int, string> _paths = new() { [Root] = "" };
    private readonly Dictionary<string, int> _folders = new() { [""] = Root };
    private readonly Dictionary<string, (int Id, int[] Folders)> _marks = new();

    /// <summary>Uit https://cloud.example.com/remote.php/dav/files/ik halen we het adres van de Nextcloud zelf. Null: dit is een andere server.</summary>
    public static string? BaseOf(string dav) => dav.IndexOf("/remote.php/", StringComparison.Ordinal) is > 0 and var at ? dav[..at] : null;

    private async Task<JsonDocument> SendAsync(HttpMethod method, string path, object? body, CancellationToken stop)
    {
        using var ask = new HttpRequestMessage(method, $"{BaseOf(link.Address) ?? throw new InvalidDataException("The connected server is not a Nextcloud.")}/index.php/apps/bookmarks/public/rest/v2/{path}");
        ask.Headers.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{link.Account}:{link.Secret}")));
        ask.Headers.Accept.ParseAdd("application/json");
        if (body is not null) ask.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var answer = await http.SendAsync(ask, stop);
        var text = await answer.Content.ReadAsStringAsync(stop);
        if (!answer.IsSuccessStatusCode) throw new HttpRequestException(answer.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "Nextcloud does not accept this sign-in. Connect again under Connections.",
            HttpStatusCode.Locked => "Another device is syncing with this Nextcloud now. Try again in a few minutes.",
            HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed or HttpStatusCode.PreconditionFailed => "The app Bookmarks is not there. Add it in your Nextcloud under Apps.",
            _ => $"Nextcloud responds with {(int)answer.StatusCode}."
        });
        JsonDocument json;
        try { json = JsonDocument.Parse(text); }
        catch (JsonException) { throw new InvalidDataException("The app Bookmarks does not answer as expected. Is it switched on in your Nextcloud?"); }
        if (json.RootElement.TryGetProperty("status", out var state) && state.GetString() == "success") return json;
        json.Dispose();
        throw new InvalidDataException("Nextcloud refused the change.");
    }

    public async Task<List<SyncMark>> ReadAsync(CancellationToken stop)
    {
        using (var tree = await SendAsync(HttpMethod.Get, "folder?root=-1", null, stop)) ReadFolders(tree.RootElement.GetProperty("data"), "", 0);
        var result = new List<SyncMark>();
        using var all = await SendAsync(HttpMethod.Get, "bookmark?page=-1", null, stop);
        foreach (var item in all.RootElement.GetProperty("data").EnumerateArray())
        {
            var url = item.GetProperty("url").GetString() ?? "";
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) continue; // Andere soorten laten we daar gewoon staan.
            var ids = item.GetProperty("folders").EnumerateArray().Select(Number).ToArray();
            var title = item.GetProperty("title").GetString()?.Trim() is { Length: > 0 } name ? name : url;
            _marks[SyncBook.Key(url)] = (Number(item.GetProperty("id")), ids);
            result.Add(new(url, title, ids.Select(id => _paths.GetValueOrDefault(id, "")).Distinct().DefaultIfEmpty("").ToList()));
        }
        return result;
    }

    // Oudere versies geven nummers als tekst.
    private static int Number(JsonElement value) => value.ValueKind == JsonValueKind.String ? int.Parse(value.GetString()!, System.Globalization.CultureInfo.InvariantCulture) : value.GetInt32();

    private void ReadFolders(JsonElement list, string parent, int depth)
    {
        if (depth > 30) return;
        foreach (var folder in list.EnumerateArray())
        {
            var name = (folder.GetProperty("title").GetString() ?? "").Replace(FavoriteBook.Separator, '-').Trim();
            var path = name.Length == 0 ? parent : parent.Length == 0 ? name : $"{parent}{FavoriteBook.Separator}{name}";
            int id = Number(folder.GetProperty("id"));
            _paths[id] = path;
            _folders.TryAdd(path, id);
            if (folder.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array) ReadFolders(children, path, depth + 1);
        }
    }

    private async Task<int> FolderAsync(string path, CancellationToken stop)
    {
        if (_folders.TryGetValue(path, out int known)) return known;
        int cut = path.LastIndexOf(FavoriteBook.Separator);
        int parent = await FolderAsync(cut < 0 ? "" : path[..cut], stop);
        using var made = await SendAsync(HttpMethod.Post, "folder", new { title = path[(cut + 1)..], parent_folder = parent }, stop);
        return _folders[path] = Number(made.RootElement.GetProperty("item").GetProperty("id"));
    }

    private async Task<int[]> FoldersAsync(SyncMark mark, CancellationToken stop)
    {
        var ids = new List<int>();
        // Twee mappen met dezelfde naam: laat een favoriet staan in die waar hij al in zat.
        var now = _marks.TryGetValue(SyncBook.Key(mark.Url), out var old) ? old.Folders : [];
        foreach (var folder in mark.Folders)
        {
            var kept = now.Where(id => _paths.GetValueOrDefault(id) == folder).ToList();
            if (kept.Count > 0) ids.AddRange(kept); else ids.Add(await FolderAsync(folder, stop));
        }
        return ids.Distinct().ToArray();
    }

    public async Task LockedAsync(Func<Task> work, CancellationToken stop)
    {
        // Hetzelfde slot als Floccus. Het begint vóór het lezen: anders zou een ander toestel ertussen kunnen komen.
        (await SendAsync(HttpMethod.Post, "lock", null, stop)).Dispose();
        try { await work(); }
        finally
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20)); // Ook na Stop: anders kan niemand er nog bij.
            try { (await SendAsync(HttpMethod.Delete, "lock", null, limit.Token)).Dispose(); }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or OperationCanceledException) { } // Het vervalt vanzelf.
        }
    }

    /// <summary>Doet het werk ginder, alleen binnen LockedAsync. Breekt het halverwege af, dan maakt een volgende keer het gewoon af.</summary>
    public async Task ApplyAsync(SyncPlan plan, IProgress<int> progress, CancellationToken stop)
    {
        int done = 0;
        foreach (var mark in plan.AddThere)
        {
            (await SendAsync(HttpMethod.Post, "bookmark", new { url = mark.Url, title = mark.Title, description = "", folders = await FoldersAsync(mark, stop) }, stop)).Dispose();
            progress.Report(++done);
        }
        foreach (var mark in plan.ChangeThere)
        {
            (await SendAsync(HttpMethod.Put, $"bookmark/{_marks[SyncBook.Key(mark.Url)].Id}", new { url = mark.Url, title = mark.Title, folders = await FoldersAsync(mark, stop) }, stop)).Dispose();
            progress.Report(++done);
        }
        foreach (var mark in plan.RemoveThere)
        {
            (await SendAsync(HttpMethod.Delete, $"bookmark/{_marks[SyncBook.Key(mark.Url)].Id}", null, stop)).Dispose();
            progress.Report(++done);
        }
    }
}

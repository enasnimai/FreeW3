using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace TransparentBrowser;

/// <param name="Http">Voor Nextcloud.</param>
/// <param name="Plain">Volgt zelf geen verwijzingen; null als de VPN aan staat maar niet verbonden is.</param>
/// <param name="Link">De gekoppelde server, of null.</param>
/// <param name="Keep">Zet een kopie in Files.</param>
public sealed record FavoriteTools(Func<HttpClient?> Http, Func<HttpClient?> Plain, Func<CloudLink?> Link, Action Connect, string SyncFile, Func<string, string, Task> Keep);

// Favorieten opruimen, nakijken en gelijk houden met Nextcloud. Elke stap toont eerst wat er zal gebeuren.
public partial class FavoritesPage
{
    private Dictionary<string, LinkResult>? _checked;
    private CancellationTokenSource? _busy;

    private void Ask(string text, params (string Id, string Text, Action Do)[] choices)
    {
        CareText.Text = text;
        StateText.Text = "";
        CareButtons.Children.Clear();
        foreach (var (id, label, action) in choices)
        {
            var button = new Button { Content = label, Margin = new Thickness(0, 0, 8, 0) };
            AutomationProperties.SetAutomationId(button, id);
            button.Click += (_, _) => action();
            CareButtons.Children.Add(button);
        }
        CareProgress.Visibility = _busy is null ? Visibility.Collapsed : Visibility.Visible;
        CareBar.Visibility = Visibility.Visible;
        ShowEditor();
    }

    private void EndCare(string state)
    {
        CareBar.Visibility = Visibility.Collapsed;
        StateText.Text = state;
        ShowEditor();
    }

    public void StopCare() => _busy?.Cancel();

    private static bool Known(Exception ex) => ex is HttpRequestException or IOException or InvalidDataException or JsonException or KeyNotFoundException or InvalidOperationException or OperationCanceledException or TimeoutException or CryptographicException or UnauthorizedAccessException or FormatException;

    // ---- Dubbele ----

    private void Doubles_Click(object sender, RoutedEventArgs e)
    {
        var gone = FavoriteCare.Doubles(_settings.Favorites, _settings.FolderVpns);
        if (gone.Count == 0) { EndCare("No duplicates found."); return; }
        var names = string.Join(", ", gone.Select(f => f.Title).Take(8)) + (gone.Count > 8 ? "…" : "");
        Ask($"{gone.Count} favorites open a page that you also have in another place: {names}. FreeW3 keeps one of each, preferably with https and in a folder.",
            ("DoublesYes", $"Merge {gone.Count}", () =>
            {
                Change($"{gone.Count} duplicates merged. Undo puts them back.", () => { foreach (var f in gone) _settings.Favorites.Remove(f); return []; });
                EndCare(StateText.Text);
            }), ("DoublesNo", "Leave them", () => EndCare("Nothing changed.")));
    }

    // ---- Nakijken ----

    private async void Check_Click(object sender, RoutedEventArgs e)
    {
        if (_busy is not null) return;
        using var http = _tools.Plain();
        if (http is null) { EndCare("The VPN is on but not connected. Nothing was checked."); return; }
        using var stop = _busy = new CancellationTokenSource();
        // Wat met een andere VPN opent, vragen we niet op: deze weg hoort de site dan net niet te zien.
        var apart = _settings.Favorites.Where(f => VpnBook.For(f, _settings.FolderVpns).Length > 0).Select(f => f.Url).ToHashSet();
        var urls = _settings.Favorites.Select(f => f.Url).Where(u => !apart.Contains(u)).Distinct().ToList();
        if (urls.Count == 0) { _busy = null; EndCare("All your favorites open in a VPN window. FreeW3 does not check those from here."); return; }
        CareProgress.Value = 0;
        Ask($"Checking {urls.Count} pages, without your cookies…", ("CareStop", "Stop", StopCare));
        try
        {
            _checked = await FavoriteCare.CheckAsync(http, urls, new Progress<int>(n => { if (_busy is not null) (CareProgress.Value, CareText.Text) = ((double)n / urls.Count, $"Checked {n} of {urls.Count} pages, without your cookies…"); }), stop.Token);
        }
        catch (Exception ex) when (Known(ex)) { _busy = null; EndCare(stop.IsCancellationRequested ? "Stopped." : $"Could not check: {ex.Message}"); return; }
        foreach (var url in apart) _checked[url] = new(LinkState.Unsure, "Not checked: opens in a VPN window");
        _busy = null;
        ShowList();
        ShowChecked();
    }

    private void ShowChecked()
    {
        if (_checked is null) return;
        LinkState? Of(Favorite f) => _checked.GetValueOrDefault(f.Url)?.State;
        var all = _settings.Favorites;
        var moved = all.Where(f => Of(f) == LinkState.Moved).ToList();
        var gone = all.Where(f => Of(f) == LinkState.Gone && !FavoriteCare.IsInactive(f.Folder)).ToList();
        var choices = new List<(string, string, Action)>();
        if (moved.Count > 0) choices.Add(("MovedYes", $"Update {moved.Count} moved", () =>
        {
            Change($"{moved.Count} addresses updated.", () => Replace(moved.Contains, f => f with { Url = _checked!.GetValueOrDefault(f.Url)?.Target ?? f.Url }));
            ShowChecked();
        }));
        if (gone.Count > 0) choices.Add(("GoneYes", $"Move {gone.Count} to Inactive", () =>
        {
            Change($"{gone.Count} favorites moved to the folder {FavoriteCare.Inactive}. Nothing was removed.", () => Replace(gone.Contains, f => VpnBook.Placed(f, FavoriteCare.InactiveOf(f.Folder), _settings.FolderVpns)));
            ShowChecked();
        }));
        choices.Add(("CareDone", "Done", () => { _checked = null; ShowList(); EndCare(""); }));
        Ask($"{all.Count(f => Of(f) == LinkState.Works)} work, {moved.Count} moved, {all.Count(f => Of(f) == LinkState.Gone)} gone, {all.Count(f => Of(f) == LinkState.Unsure)} uncertain. The list shows why. Some sites refuse a check but open normally.", [.. choices]);
    }

    // ---- Nextcloud ----

    private List<SyncMark>? Before(CloudLink link) => Secrets.Load<SyncState>(_tools.SyncFile, out _) is { } state && state.Server == Server(link) ? state.Marks : null;
    private static string Server(CloudLink link) => $"{link.Account}|{link.Address}";
    private sealed record SyncState(string Server, List<SyncMark> Marks);

    private async void Sync_Click(object sender, RoutedEventArgs e)
    {
        if (_tools.Link() is not { } link) { EndCare("FreeW3 needs a connection with your Nextcloud. Privacy has to be off."); _tools.Connect(); return; }
        if (NextcloudBookmarks.BaseOf(link.Address) is null) { EndCare("The connected server is not a Nextcloud, so it has no app Bookmarks."); return; }
        await SyncAsync("Looking at your Nextcloud…", async (http, stop) =>
        {
            var plan = SyncBook.Plan(SyncBook.Of(_settings.Favorites), await new NextcloudBookmarks(http, link).ReadAsync(stop), Before(link));
            if (plan.Empty) { Remember(link, plan); return () => EndCare("Your favorites are the same in both places."); }
            return () => Ask($"{plan.Text}{(plan.Touches ? "\nFirst FreeW3 puts a copy of both lists in Files." : "")}", ("SyncYes", "Sync", () => Apply(link, plan)), ("SyncNo", "Not now", () => EndCare("Nothing changed.")));
        });
    }

    private async void Apply(CloudLink link, SyncPlan seen) => await SyncAsync("Syncing…", async (http, stop) =>
    {
        var server = new NextcloudBookmarks(http, link);
        Action after = () => { };
        await server.LockedAsync(async () =>
        {
            var there = await server.ReadAsync(stop);
            var here = SyncBook.Of(_settings.Favorites);
            var plan = SyncBook.Plan(here, there, Before(link));
            if (plan.Text != seen.Text)
            {
                // Een ander toestel was je voor: opnieuw laten zien in plaats van iets anders te doen dan je goedkeurde.
                after = () => Ask($"Something changed in the meantime. Now:\n{plan.Text}", ("SyncYes", "Sync", () => Apply(link, plan)), ("SyncNo", "Not now", () => EndCare("Nothing changed.")));
                return;
            }
            if (plan.Touches)
            {
                var moment = DateTime.Now.ToString("yyyy-MM-dd HH.mm");
                await _tools.Keep($"Favorites in FreeW3 before sync {moment}.html", FavoriteBook.ToHtml(_settings.Favorites));
                await _tools.Keep($"Favorites in Nextcloud before sync {moment}.html", FavoriteBook.ToHtml(there.SelectMany(m => m.Folders.Select(f => new Favorite(m.Title, m.Url, f))).ToList()));
            }
            int all = Math.Max(1, plan.AddThere.Count + plan.ChangeThere.Count + plan.RemoveThere.Count);
            await server.ApplyAsync(plan, new Progress<int>(n => CareProgress.Value = (double)n / all), stop);
            var now = SyncBook.Apply(_settings.Favorites, SyncBook.Spare(plan, here, SyncBook.Of(_settings.Favorites)), _settings.FolderVpns);
            Change("Synced with Nextcloud.", () => { _settings.Favorites.Clear(); _settings.Favorites.AddRange(now); return []; });
            Remember(link, plan);
            after = () => EndCare($"Synced with Nextcloud. {plan.Text.Split('\n')[0]}");
        }, stop);
        return after;
    });

    private void Remember(CloudLink link, SyncPlan plan) => Secrets.Write(_tools.SyncFile, Secrets.Protect(JsonSerializer.SerializeToUtf8Bytes(new SyncState(Server(link), plan.After))));

    /// <param name="work">Geeft terug wat er op het scherm moet als alles, ook het slot op de server, losgelaten is.</param>
    private async Task SyncAsync(string text, Func<HttpClient, CancellationToken, Task<Action>> work)
    {
        if (_busy is not null) return;
        using var http = _tools.Http();
        if (http is null) { EndCare("The VPN is on but not connected. Nothing was synced."); return; }
        using var stop = _busy = new CancellationTokenSource(TimeSpan.FromMinutes(20));
        CareProgress.Value = 0;
        Ask(text, ("CareStop", "Stop", StopCare));
        Action after;
        try { after = await work(http, stop.Token); }
        catch (Exception ex) when (Known(ex)) { after = () => EndCare(ex is OperationCanceledException ? "Stopped. Sync again to finish." : $"Could not sync: {ex.Message}"); }
        finally { _busy = null; }
        after();
        ShowEditor();
    }
}

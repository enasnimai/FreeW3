using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace TransparentBrowser;

// Het tabblad Cookies, en het wissen bij het sluiten.
public partial class MainWindow
{
    private async void Cookies_Click(object sender, RoutedEventArgs e)
    {
        var site = VisiblePage is { } core && Uri.TryCreate(core.Source, UriKind.Absolute, out var uri) ? Domains.Registrable(uri.IdnHost.ToLowerInvariant()) : null;
        if (AllTabs.FirstOrDefault(t => t.Inner is CookiePage) is { } open)
        {
            var page = (CookiePage)open.Inner!;
            if (site is not null) page.Select(site);
            bool visible = page.IsVisible;
            await ShowTabAsync(open);
            if (visible) await page.LoadAsync();
            return;
        }
        var created = new CookiePage(_settings, new CookieActions(LoadCookiesAsync, RemoveCookiesAsync, RestartEngineAsync,
            tracker => _filters.ShouldBlock($"https://{tracker}/pixel.js", "https://voorbeeld.be/", RequestType.Script)));
        if (site is not null) created.Select(site);
        await OpenInnerAsync(created, "Cookies");
    }

    private Task RestartEngineAsync() => RunExclusiveAsync(async () =>
    {
        await StopBrowserAsync();
        if (!_settings.VpnEnabled || _route is not null) await StartBrowserAsync();
    });

    /// <summary>Cookies horen bij het profiel; elke open pagina kan erbij. Staat er geen open, dan volstaat een lege.</summary>
    private Task<T> WithCoreAsync<T>(Func<CoreWebView2, Task<T>> action) =>
        _environment is not null && AnyCore is { } core ? action(core) : InBrowserAsync("about:blank", action, default);

    private Task<List<CookieItem>> LoadCookiesAsync() =>
        WithCoreAsync(async core => CookieItem.Parse(await core.CallDevToolsProtocolMethodAsync("Network.getAllCookies", "{}").WaitAsync(EngineLimit)));

    /// <param name="sites">Van deze sites gaan ook de andere opgeslagen gegevens weg.</param>
    private Task RemoveCookiesAsync(IReadOnlyCollection<CookieItem> cookies, IReadOnlyCollection<string> sites) => RemoveCookiesAsync(cookies, sites, Cores.Select(c => c.Source).ToList());

    /// <param name="visited">Adressen waaruit een afwijkende poort of een subdomein blijkt.</param>
    private Task RemoveCookiesAsync(IReadOnlyCollection<CookieItem> cookies, IReadOnlyCollection<string> sites, IReadOnlyCollection<string> visited) => WithCoreAsync(async core =>
    {
        await Task.WhenAll(cookies.Select(c => core.CallDevToolsProtocolMethodAsync("Network.deleteCookies", c.DeleteArguments())));
        var open = visited.Select(u => IsWebUri(u) && Uri.TryCreate(u, UriKind.Absolute, out var uri) ? uri : null).OfType<Uri>()
            .Where(u => sites.Contains(Domains.Registrable(u.IdnHost.ToLowerInvariant()))).Select(u => u.GetLeftPart(UriPartial.Authority));
        await Task.WhenAll(sites.SelectMany(s => CookieAdvice.Origins(s, cookies)).Concat(open).Distinct().Select(origin => core.CallDevToolsProtocolMethodAsync(
            "Storage.clearDataForOrigin", JsonSerializer.Serialize(new { origin, storageTypes = "local_storage,indexeddb,service_workers,cache_storage" }))));
        return true;
    });

    // ---- De knop Reset: alles van de open site ----

    private bool _resetting;

    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (_resetting || VisiblePage is not { } core || !Uri.TryCreate(core.Source, UriKind.Absolute, out var uri)) return;
        var site = Domains.Registrable(uri.IdnHost.ToLowerInvariant());
        if (_settings.ProtectedCookieSites.Contains(site)
            && MessageBox.Show(this, $"{site} is protected in Cookies. Erase everything of this site anyway? You will be signed out there.", "Reset site", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _resetting = true;
        SiteResetButton.IsEnabled = false;
        StatusText.Text = $"Erasing everything of {site}…";
        try
        {
            // Ook wat anderen binnen deze site bewaren, zoals een ingebed kader, hoort erbij.
            var cookies = (await LoadCookiesAsync()).Where(c => c.Site == site || c.Within.Length > 0 && Domains.Registrable(c.Within) == site).ToList();
            await RemoveCookiesAsync(cookies, [site]);
            await core.CallDevToolsProtocolMethodAsync("Storage.clearDataForOrigin", JsonSerializer.Serialize(new { origin = uri.GetLeftPart(UriPartial.Authority), storageTypes = "all" }));
            // Opnieuw laden zonder cache: elk bestand komt vers binnen en vervangt het oude. Het script loopt voor dat van de pagina,
            // en wist ook wat de oude pagina bij het weggaan nog snel bewaarde.
            await core.CallDevToolsProtocolMethodAsync("Page.enable", "{}");
            void Loaded(object? s, CoreWebView2NavigationCompletedEventArgs done)
            {
                core.NavigationCompleted -= Loaded;
                StatusText.Text = done.IsSuccess ? $"{site} has been reset: cookies ({cookies.Count}), cache and stored data are gone." : $"{site} has been reset, but the page does not load: {done.WebErrorStatus}.";
            }
            core.NavigationCompleted += Loaded;
            await core.CallDevToolsProtocolMethodAsync("Page.reload", JsonSerializer.Serialize(new { ignoreCache = true, scriptToEvaluateOnLoad = "try{localStorage.clear();sessionStorage.clear()}catch{}" }));
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or JsonException or ArgumentException or System.Runtime.InteropServices.COMException or TimeoutException)
        {
            StatusText.Text = $"Could not reset: {ex.Message}";
        }
        finally
        {
            _resetting = false;
            ShowNavigation();
        }
    }

    private bool ClearsOnExit => _settings.ClearCookiesOnExit && !_settings.PrivacyEnabled && _environment is not null;

    /// <summary>Alles van alle sites, behalve de sites die je beschermde.</summary>
    /// <param name="pages">Adressen die je bezocht: een site kan ook zonder cookie iets bewaard hebben.</param>
    private async Task RemoveUnprotectedAsync(IReadOnlyCollection<string> pages)
    {
        var cookies = (await LoadCookiesAsync()).Where(c => !_settings.ProtectedCookieSites.Contains(c.Site)).ToList();
        var sites = cookies.Select(c => c.Site).Concat(pages.Select(p => Domains.Registrable(new Uri(p).IdnHost.ToLowerInvariant())))
            .Where(s => !_settings.ProtectedCookieSites.Contains(s)).Distinct().ToList();
        await RemoveCookiesAsync(cookies, sites, pages);
    }

    private async Task ClearOnExitAsync()
    {
        if (!ClearsOnExit) return;
        try
        {
            // Eerst weg van alle pagina's, anders schrijven die nog snel een nieuwe cookie. Hun adressen zijn nodig voor de rest.
            var pages = Cores.Select(c => c.Source).Concat(_history.Entries.Where(h => h.Kind == HistoryKind.Page).Select(h => h.Detail)).Where(IsWebUri).Distinct().Take(3000).ToList();
            foreach (var core in Cores) core.Navigate("about:blank");
            await Task.Delay(500);
            await RemoveUnprotectedAsync(pages);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or JsonException or System.Runtime.InteropServices.COMException) { } // De motor is al weg.
    }
}

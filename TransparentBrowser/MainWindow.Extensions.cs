using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace TransparentBrowser;

// Edge-extensies en de overgenomen Edge-instellingen.
public partial class MainWindow
{
    private static string ExtensionFolder => Path.Combine(DataFolder, "Extensions");

    public IReadOnlyList<InstalledExtension> InstalledExtensions => _settings.Extensions;
    public string ExtensionMessage { get; private set; } = "";

    // ---- Extensies ----

    private async Task LoadExtensionsAsync(CoreWebView2 core)
    {
        if (_settings.Extensions.Count == 0) return;
        try
        {
            var loaded = await core.Profile.GetBrowserExtensionsAsync();
            foreach (var extension in _settings.Extensions)
            {
                var current = loaded.FirstOrDefault(l => l.Id == extension.Id);
                if (extension.Enabled && current is null) await core.Profile.AddBrowserExtensionAsync(Path.Combine(ExtensionFolder, extension.Folder));
                else if (!extension.Enabled && current is not null) await current.RemoveAsync();
            }
        }
        catch (Exception ex) { AddTraffic($"LIST-ERROR Loading extensions: {ex.Message}"); }
    }

    public async Task InstallFromStoreAsync(string link, Window owner)
    {
        var id = ExtensionPackage.ParseId(link)
            ?? throw new FormatException("Paste the link of an extension from the Edge store (microsoftedge.microsoft.com/addons/detail/…).");
        using var http = VpnRoute.CreateHttpClient(_route);
        http.Timeout = TimeSpan.FromMinutes(3);
        var url = ExtensionPackage.DownloadUrl(id);
        AddTraffic($"BROWSER  GET     {url}");
        byte[] crx;
        using (var response = await http.GetAsync(url))
        {
            // Microsoft levert het pakket via http; .NET volgt dat niet vanzelf. Het mag, want ExtractCrx controleert de handtekening.
            if ((int)response.StatusCode is 301 or 302 or 307 && response.Headers.Location is { IsAbsoluteUri: true } location
                && location.Host.EndsWith(".microsoft.com", StringComparison.OrdinalIgnoreCase))
            {
                AddTraffic($"BROWSER  GET     {Redactor.Url(location.AbsoluteUri)}");
                crx = await http.GetByteArrayAsync(location);
            }
            else crx = await response.EnsureSuccessStatusCode().Content.ReadAsByteArrayAsync();
        }
        await InstallAsync(folder => ExtensionPackage.ExtractCrx(crx, id, folder), owner);
    }

    public Task InstallFromFolderAsync(string source, Window owner) => InstallAsync(folder => ExtensionPackage.CopyFolder(source, folder), owner);

    private async Task InstallAsync(Action<string> unpack, Window owner)
    {
        if (AnyCore is not { } core) throw new InvalidOperationException("The browser is not ready yet.");
        // Elke installatie krijgt een eigen map; WebView2 leest de bestanden daar rechtstreeks uit.
        var name = $"ext-{Guid.NewGuid():N}";
        var folder = Path.Combine(ExtensionFolder, name);
        ExtensionInfo info;
        try
        {
            await Task.Run(() => unpack(folder));
            info = ExtensionPackage.Read(folder) ?? throw new InvalidDataException("There is no usable extension in this folder.");
            var rights = info.Permissions.Count == 0 ? "none" : string.Join(", ", info.Permissions.Take(12)) + (info.Permissions.Count > 12 ? ", …" : "");
            if (MessageBox.Show(owner, $"Install {info.Name} {info.Version}?\n\nPermissions: {rights}", "Install extension",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                TryDelete(folder);
                ExtensionMessage = "Not installed.";
                return;
            }
            var added = await core.Profile.AddBrowserExtensionAsync(folder);
            foreach (var old in _settings.Extensions.Where(x => x.Id == added.Id).ToList())
            {
                _settings.Extensions.Remove(old);
                TryDelete(Path.Combine(ExtensionFolder, old.Folder));
            }
            _settings.Extensions.Add(new InstalledExtension(added.Id, info.Name, name, info.Page, true));
            _settings.Save();
        }
        catch
        {
            TryDelete(folder);
            throw;
        }
        await OfferPrivateAsync(owner);
        ExtensionMessage = ExtensionsIdle ? $"{info.Name} is installed and works as soon as you turn Privacy off."
            : $"{info.Name} is installed. Refresh an open page to use it there.";
    }

    public bool ExtensionsIdle => _settings.PrivacyEnabled && !_settings.ExtensionsInPrivate;
    public bool ExtensionsInPrivate => _settings.ExtensionsInPrivate;

    public async Task SetExtensionsInPrivateAsync(bool value)
    {
        _settings.ExtensionsInPrivate = value;
        _settings.Save();
        ExtensionMessage = value ? "Extensions now also work in private mode." : "Extensions now only work when Privacy is off.";
        if (!_settings.PrivacyEnabled || _environment is null) return;
        await RunExclusiveAsync(async () =>
        {
            await StopBrowserAsync();
            await StartBrowserAsync();
        });
    }

    /// <summary>Na een installatie in de echte privémodus: zonder deze keuze zou de extensie stilletjes niets doen.</summary>
    private async Task OfferPrivateAsync(Window owner)
    {
        if (!ExtensionsIdle) return;
        if (MessageBox.Show(owner, "Extensions do not work in the strictest private mode. Do you want to use them there anyway?\n\n"
                + "Yes: cookies and history are on your disk while browsing and are erased on exit.\n"
                + "No: nothing is written to your disk, and extensions only work when you turn Privacy off.",
                "Extensions in private mode", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            await SetExtensionsInPrivateAsync(true);
    }

    public async Task RemoveExtensionAsync(InstalledExtension extension)
    {
        await UnloadAsync(extension);
        _settings.Extensions.Remove(extension);
        _settings.Save();
        TryDelete(Path.Combine(ExtensionFolder, extension.Folder));
        ExtensionMessage = $"{extension.Name} has been removed.";
    }

    public async Task EnableExtensionAsync(InstalledExtension extension, bool enable)
    {
        if (enable && AnyCore is { } core) await core.Profile.AddBrowserExtensionAsync(Path.Combine(ExtensionFolder, extension.Folder));
        else if (!enable) await UnloadAsync(extension);
        _settings.Extensions[_settings.Extensions.IndexOf(extension)] = extension with { Enabled = enable };
        _settings.Save();
        ExtensionMessage = $"{extension.Name} is {(enable ? "on" : "off")}.";
    }

    private async Task UnloadAsync(InstalledExtension extension)
    {
        if (AnyCore is not { } core) return;
        foreach (var loaded in await core.Profile.GetBrowserExtensionsAsync())
            if (loaded.Id == extension.Id) await loaded.RemoveAsync();
    }

    /// <summary>WebView2 heeft geen extensiebalk; de pagina van de extensie opent daarom in een tabblad.</summary>
    public async void OpenExtension(InstalledExtension extension) => await OpenTabAsync($"chrome-extension://{extension.Id}/{extension.Page!.TrimStart('/')}");

    public async void OpenStore() => await OpenTabAsync("https://microsoftedge.microsoft.com/addons/");

    private static void TryDelete(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void Extensions_Click(object sender, RoutedEventArgs e) { if (!OnlyMain("Extensions")) new ExtensionsWindow(this).ShowDialog(); }

    private async void InstallThis_Click(object sender, RoutedEventArgs e)
    {
        InstallThisButton.IsEnabled = false;
        StatusText.Text = "Fetching extension…";
        try
        {
            await InstallFromStoreAsync(_browser?.CoreWebView2?.Source ?? "", this);
            StatusText.Text = ExtensionMessage;
        }
        catch (Exception ex) { StatusText.Text = $"Extension not installed: {ex.Message}"; }
        InstallThisButton.IsEnabled = true;
    }

    private void ShowInstallButton() => InstallThisButton.Visibility =
        _browser?.CoreWebView2?.Source is { } url && url.Contains("://") && ExtensionPackage.ParseId(url) is not null ? Visibility.Visible : Visibility.Collapsed;

    // ---- Edge-instellingen ----

    private void ApplyEdgeOptions(CoreWebView2 core)
    {
        var o = _settings.Edge;
        var s = core.Settings;
        s.IsScriptEnabled = o.Scripts;
        s.IsReputationCheckingRequired = o.SmartScreen;
        s.IsPasswordAutosaveEnabled = o.SavePasswords;
        s.IsGeneralAutofillEnabled = o.Autofill;
        s.AreDefaultScriptDialogsEnabled = o.Dialogs;
        s.IsBuiltInErrorPageEnabled = o.ErrorPages;
        s.AreDefaultContextMenusEnabled = o.ContextMenus;
        s.AreBrowserAcceleratorKeysEnabled = o.Shortcuts;
        s.AreDevToolsEnabled = o.DevTools;
        s.IsStatusBarEnabled = o.StatusBar;
        s.IsZoomControlEnabled = o.ZoomControl;
        s.IsPinchZoomEnabled = o.PinchZoom;
        s.IsSwipeNavigationEnabled = o.Swipe;
        _defaultUserAgent ??= s.UserAgent;
        s.UserAgent = o.UserAgent.Length > 0 ? o.UserAgent : _defaultUserAgent;
        var scheme = o.ColorScheme == 0 ? _settings.Theme switch
        {
            "freew3" => CoreWebView2PreferredColorScheme.Dark, "licht" => CoreWebView2PreferredColorScheme.Light, _ => CoreWebView2PreferredColorScheme.Auto
        } : (CoreWebView2PreferredColorScheme)o.ColorScheme;
        core.Profile.PreferredColorScheme = scheme;
        // In de privémodus negeert de motor die keuze voor de eerste pagina's; per pagina instellen werkt wel.
        if (_settings.PrivacyEnabled)
        {
            var value = scheme switch { CoreWebView2PreferredColorScheme.Dark => "dark", CoreWebView2PreferredColorScheme.Light => "light", _ => "" };
            _ = core.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", JsonSerializer.Serialize(new { features = value.Length == 0 ? [] : new[] { new { name = "prefers-color-scheme", value } } }));
        }
        if (Directory.Exists(o.DownloadFolder)) core.Profile.DefaultDownloadFolderPath = o.DownloadFolder;
    }

    private string? _defaultUserAgent;
    private string _dnsChoice = "";

    private void UseDns()
    {
        SecureDns.Use(_settings.SecureDns, _settings.SecureDnsHome.Split(',').Concat(_settings.HomeSites));
        _dnsChoice = _settings.SecureDns;
    }

    /// <summary>Meteen zeggen of het werkt, niet pas bij de eerste site die niet opent.</summary>
    private async Task TryDnsAsync()
    {
        if (SecureDns.Active is not { } dns) { StatusText.Text = "Settings saved. Windows looks up names again."; return; }
        if (_settings.VpnEnabled) { StatusText.Text = $"Settings saved. {dns.Name} is used when the VPN is off."; return; }
        try
        {
            await dns.ResolveAsync("example.com", default);
            StatusText.Text = _gate is null ? $"{dns.Name} works, but only for FreeW3 itself. Pages still use Windows, because: {_gateState}" : $"Encrypted DNS works: {dns.Name} now looks up names.";
        }
        catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or OperationCanceledException or ObjectDisposedException) { StatusText.Text = ex is IOException ? ex.Message : $"{dns.Name} does not work. Choose another service in Settings, Security."; }
    }

    private async void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (OnlyMain("Settings")) return;
        var before = _settings.Edge;
        bool cookies = _settings.BlockThirdPartyCookies;
        var window = new SettingsWindow(_settings, _browser?.CoreWebView2?.Source is { } url && IsWebUri(url) ? url : "") { Owner = this };
        window.ShowDialog();
        if (window.FavoritesChanged) FavoritesChanged();
        // Eerst toepassen wat bewaard is, ook als je daarna iets anders opent.
        if (window.Saved) await ApplySettingsAsync(before, cookies); else ShowNavigation();
        switch (window.After)
        {
            case "slot": ChangeLock(); return;
            case "slotaf": RemoveLock(); return;
            case "backup": MakeBackup(); return;
            case "herstel": RestoreBackup(); return;
            case "config": await OpenConfigAsync(); return;
            case "log": await ShowLogAsync(); return;
            case "koppel": await ShowConnectionsAsync(); return;
            case "ai": await ShowAiAsync(); return;
            case "scan": await OpenScanAsync(); return;
        }
        if (window.Components) { await OpenComponentsAsync(); return; }
        if (window.Erase) { await EraseAsync(); return; }
        if (window.Page is { } page) { await OpenTabAsync(page); return; }
    }

    private async Task ApplySettingsAsync(EdgeOptions before, bool cookies)
    {
        Theme.Apply(_settings.Theme);
        ShowBasics();
        bool dns = _dnsChoice != _settings.SecureDns;
        UseDns();
        if (_environment is null) { ShowNavigation(); return; }
        if (_settings.Edge.Language != before.Language || _settings.BlockThirdPartyCookies != cookies || _settings.Container != _engineKeepsPrints)
        {
            // De taal, het afdrukken en de regel voor cookies liggen vast bij het starten van de motor.
            await RestartEngineAsync();
            return;
        }
        foreach (var core in Cores) ApplyEdgeOptions(core);
        foreach (var tab in AllTabs) if (tab.View is { } view) view.ZoomFactor = _settings.Edge.Zoom / 100.0;
        _browser?.CoreWebView2?.Reload();
        StatusText.Text = "Settings saved.";
        if (dns) await TryDnsAsync();
    }
}

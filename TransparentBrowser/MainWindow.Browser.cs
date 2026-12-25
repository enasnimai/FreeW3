using Microsoft.Web.WebView2.Core;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

// De WebView2-motor, adblocker, VPN, privacy en motor-updates.
public partial class MainWindow
{
    private readonly BrowserSettings _settings = BrowserSettings.Load(Path.Combine(DataFolder, "settings.json"));
    private readonly FilterListStore _lists = new(Path.Combine(DataFolder, "filters"));
    private FilterEngine _filters = new();
    private CoreWebView2Environment? _environment;
    private WireGuardTunnel? _tunnel;
    private VpnRoute? _route;
    private bool _engineRestartNeeded;

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        StartFirewall();
        ShowFavoritesBar();
        ResumeMode();
        ShowEngine();
        await RunExclusiveAsync(async () =>
        {
            _filters = await Task.Run(() => _lists.LoadCached(_settings.FilterLists));
            // Staat de VPN aan, dan gaat er niets de deur uit voordat de tunnel werkt.
            if (!await TryOpenRouteAsync(_settings.VpnEnabled)) return;
            await UpdateFilterListsAsync(force: false);
            await StartBrowserAsync();
        });
        await ResumeTorrentsAsync();
        if (_strictMode) FollowPlaces();
        if (_browser is not null && _settings.AutoUpdateEngine && DateTime.UtcNow - _settings.LastEngineCheckUtc > TimeSpan.FromHours(24))
            await CheckEngineAsync();
        if (_settings.AutoUpdateApp && DateTime.UtcNow - _settings.LastAppCheckUtc > TimeSpan.FromHours(24)) await CheckAppAsync(asked: false);
    }

    // ---- Motor starten en herstarten ----

    /// <summary>Start de motor en heropent de tabbladen van voor de herstart, of de startpagina.</summary>
    private async Task StartBrowserAsync()
    {
        if (_tabs.Count == 0 && _waiting.Count > 0)
        {
            _tabs.Add(new BrowserTab(_waiting[0]) { Title = new Uri(_waiting[0]) is { IsFile: false } site ? site.Host : System.IO.Path.GetFileName(new Uri(_waiting[0]).LocalPath) });
            _waiting.RemoveAt(0);
        }
        if (_tabs.Count == 0) _tabs.Add(new BrowserTab(_settings.HomePage) { Title = StartPage.Is(_settings.HomePage) ? StartPage.TitleOf(_settings.HomePage) : new Uri(_settings.HomePage).Host });
        // Extensies draaien niet in de echte privémodus. Wie ze daar toch wil, krijgt een apart profiel dat telkens gewist wordt.
        _wipedProfile = _settings.PrivacyEnabled && _settings.ExtensionsInPrivate;
        _profileReady = false;
        _environment = await CreateEnvironmentAsync();
        LogEngine();
        _environment.NewBrowserVersionAvailable += (_, _) => Dispatcher.InvokeAsync(() =>
        {
            _engineRestartNeeded = true;
            ShowButtons();
            StatusText.Text = "Er staat een nieuwe motorversie klaar. Klik op 'Update' om over te schakelen.";
        });
        await ShowTabAsync(_tab ?? _tabs[Math.Min(_resume, _tabs.Count - 1)]);
        foreach (var window in _floats.ToList()) await LoadFloatAsync(window);
        ShowPanel();
        foreach (var page in AllTabs.Select(t => t.Inner).OfType<CookiePage>().ToList()) if (page.IsVisible) await page.LoadAsync(); // Een ander profiel heeft andere cookies.
        _engineRestartNeeded = false;
        ShowButtons();
        await OpenWaitingAsync();
        StatusText.Text = "Gereed.";
    }

    private CoreWebView2ControllerOptions CreateControllerOptions()
    {
        // Alle tabbladen delen hetzelfde profiel. Privémodus: cookies, cache en geschiedenis staan nergens meer zodra de browser sluit.
        var options = _environment!.CreateCoreWebView2ControllerOptions();
        options.IsInPrivateModeEnabled = _settings.PrivacyEnabled && !_wipedProfile;
        if (_wipedProfile) options.ProfileName = WipedProfile;
        return options;
    }

    private async Task<CoreWebView2Environment> CreateEnvironmentAsync()
    {
        // Standaard schrijft WebView2 naast de .exe; in Program Files mag dat niet.
        var folder = Path.Combine(DataFolder, "WebView2");
        var options = new CoreWebView2EnvironmentOptions
        {
            AdditionalBrowserArguments = $"{VpnRoute.BrowserArguments(_route)} {EngineFlags.Arguments(_settings)}".Trim(),
            AreBrowserExtensionsEnabled = true
        };
        try { CookieRule.Apply(folder, _settings.BlockThirdPartyCookies, _settings.ThirdPartySites, "Default", WipedProfile); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AddTraffic($"LIJSTFOUT Regel voor cookies niet ingesteld: {ex.Message}"); }
        if (_settings.Edge.Language.Length > 0) options.Language = _settings.Edge.Language;
        try
        {
            return await CoreWebView2Environment.CreateAsync(null, folder, options);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            if (MessageBox.Show(this, "De Microsoft Edge WebView2 Runtime ontbreekt. Nu downloaden bij Microsoft en installeren?",
                    "Motor ontbreekt", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) throw;
            StatusText.Text = "WebView2 Runtime installeren…";
            using var http = VpnRoute.CreateHttpClient(_route);
            http.Timeout = TimeSpan.FromMinutes(5);
            await EngineUpdater.InstallAsync(http, Path.Combine(DataFolder, "updates"));
            return await CoreWebView2Environment.CreateAsync(null, folder, options);
        }
    }

    private const string WipedProfile = "PriveMetExtensies";
    private bool _wipedProfile;
    private bool _profileReady;

    private async Task WipeAsync()
    {
        if (!_wipedProfile) return;
        _wipedProfile = false;
        if (AnyCore is not { } core) return;
        try
        {
            foreach (var page in Cores) page.Stop();
            await Task.WhenAny(core.Profile.ClearBrowsingDataAsync(), Task.Delay(TimeSpan.FromSeconds(8)));
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { } // De motor is al weg.
    }

    private bool _left;

    /// <summary>Wist eerst wat niet mag blijven en sluit dan pas echt.</summary>
    private async void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_leaving && !_left && !MayLose(AllTabs)) { e.Cancel = true; return; }
        if (_left || !_wipedProfile && !ClearsOnExit && Secrets.Vault is null) return;
        e.Cancel = true;
        if (_leaving) return;
        _leaving = true;
        foreach (var tab in AllTabs) tab.Shut();
        _consent?.Close();
        IsEnabled = false;
        StatusText.Text = "Sporen wissen…";
        await Task.WhenAny(ClearOnExitAsync(), Task.Delay(TimeSpan.FromSeconds(8)));
        await WipeAsync();
        SaveHistory();
        await SealAsync();
        _left = true;
        Close();
    }

    private async Task StopBrowserAsync()
    {
        var views = AllTabs.Select(t => t.View).OfType<Microsoft.Web.WebView2.Wpf.WebView2>().ToList();
        foreach (var tab in AllTabs) if (tab.Inner is null) tab.Shut();
        // Ook de terminal draait op de motor en zou hem anders openhouden.
        bool terminals = false;
        foreach (var page in AllTabs.Select(t => t.Inner).OfType<SshPage>()) if (page.Connected) { page.Stop("De browsermotor is herstart. Verbind opnieuw."); terminals = true; }
        _consent?.Close();
        if (views.Count > 0) await WipeAsync();
        SuspendTabs();
        var environment = _environment;
        _environment = null; // Vanaf hier kan er geen tabblad meer bij in de oude motor.
        if (views.Count == 0 && !terminals || environment is null) return;
        // Pas als het oude proces weg is, gelden nieuwe proxy-instellingen of een nieuwe motorversie.
        var exited = new TaskCompletionSource();
        environment.BrowserProcessExited += (_, _) => exited.TrySetResult();
        foreach (var view in views)
        {
            (view.Parent as System.Windows.Controls.Panel)?.Children.Remove(view);
            view.Dispose();
        }
        if (await Task.WhenAny(exited.Task, Task.Delay(TimeSpan.FromSeconds(15))) != exited.Task)
            throw new TimeoutException("De vorige browsermotor sluit niet af. Sluit de browser en start hem opnieuw.");
    }

    private async Task ConfigureAsync(BrowserTab tab, CoreWebView2 core)
    {
        ApplyEdgeOptions(core);
        ApplyTrackingLevel(core);

        // Ook verzoeken van service workers en shared workers.
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += (_, args) => Core_WebResourceRequested(tab, core, args);
        core.NavigationStarting += (_, args) =>
        {
            if (TakesOver(tab, core, args) || RefusesRedirect(tab, core, args)) return;
            _ = GuardSocketsAsync(tab, core);
            tab.MainNavigation = WithoutFragment(args.Uri);
            tab.Unsaved = tab.NeedsVlc = false;
            tab.Videos.Clear();
            (tab.Blocked, tab.Refused, tab.FirewallCode) = (0, 0, "");
            (tab.Answer, tab.Security) = (null, "");
            tab.Float?.Refresh();
            if (tab != _tab) return;
            ShowButtons();
            ShowAddress(args.Uri);
            ShowPanel();
        };
        core.WebResourceResponseReceived += (_, args) => { OnAnswer(tab, args); NoteVideo(tab, args); };
        core.ContextMenuRequested += (_, args) => { OfferBlocking(tab, core, args); OfferVideo(tab, core, args); };
        core.NavigationCompleted += (_, args) =>
        {
            if (tab.TakenOver) { tab.TakenOver = false; return; }
            if (tab.RefusedRedirect is { } refused)
            {
                tab.RefusedRedirect = null;
                Dispatcher.InvokeAsync(() => { if (!tab.IsClosed) core.Navigate(refused); });
                return;
            }
            if (args.IsSuccess && tab.FirewallCode.Length == 0) RecordPage(tab, core);
            if (!args.IsSuccess && args.WebErrorStatus is not CoreWebView2WebErrorStatus.OperationCanceled && tab.FirewallCode.Length == 0 && Uri.TryCreate(core.Source, UriKind.Absolute, out var failed) && tab.LoggedFailure != tab.MainNavigation)
            {
                tab.LoggedFailure = tab.MainNavigation; // De foutpagina probeert het zelf nog eens; één regel volstaat.
                Log.FileOnly($"Pagina niet geladen: {(failed.IsFile ? "een bestand" : failed.Host)} ({args.WebErrorStatus})");
            }
            if (args.IsSuccess) tab.LoggedFailure = "";
            if (tab == _tab) ShowBasics();
            if (tab == _tab) ShowDocBar();
            if (tab == _tab) StatusText.Text = StartPage.Is(core.Source) ? "Gereed." : tab.FirewallCode.Length > 0 ? $"De firewall weigert {core.Source}"
                : args.IsSuccess ? $"Geladen: {core.Source}" : $"Navigatiefout: {args.WebErrorStatus}";
        };
        core.ProcessFailed += (_, args) => Log.Error(Log.EngineCrashed, $"Een onderdeel van de browsermotor is gestopt: {args.ProcessFailedKind}, {args.Reason}, code {args.ExitCode}.");
        core.LaunchingExternalUriScheme += (_, args) => OnExternalLink(args);
        core.DownloadStarting += (_, args) => FollowDownload(args);
        core.HistoryChanged += (_, _) => { if (tab == _tab) ShowNavigation(); tab.Float?.Refresh(); };
        core.SourceChanged += (_, args) =>
        {
            if (!args.IsNewDocument) RecordPage(tab, core); // Sites die van adres wisselen zonder een nieuwe pagina te laden.
            tab.Float?.Refresh();
            if (tab != _tab) return;
            ShowAddress(core.Source);
            ShowNavigation();
            NextLesson();
            ShowPanel();
        };
        core.DocumentTitleChanged += (_, _) =>
        {
            tab.Title = DocPage.Of(core.Source) is { } document ? document.OfficeName ?? document.Name : core.DocumentTitle.Length > 0 ? core.DocumentTitle : core.Source;
            if (tab.Visit is { } visit && visit.Detail == WithoutLogin(core.Source)) _history.Rename(visit, tab.Title);
        };
        core.FaviconChanged += async (_, _) => await ShowIconAsync(tab, core);
        core.NewWindowRequested += (_, args) => OnNewWindow(tab, args);
        core.WindowCloseRequested += async (_, _) => { await System.Windows.Threading.Dispatcher.Yield(); await CloseTabAsync(tab); };

        core.GetDevToolsProtocolEventReceiver("Network.responseReceived").DevToolsProtocolEventReceived += (_, args) => OnResponse(tab, args);
        if (_strictMode) await FollowPlacesAsync(core);

        core.WebMessageReceived += (_, args) => OnStartMessage(tab, args);
        core.WebMessageReceived += (_, args) => OnDocumentMessage(tab, args);
        core.WebMessageReceived += (_, args) => OnFirewallMessage(tab, core, args);
        core.WebMessageReceived += (_, args) => OnHideMessage(core, args, core.PostWebMessageAsJson);
        core.FrameCreated += (_, args) =>
        {
            var frame = args.Frame;
            frame.WebMessageReceived += (_, message) => OnHideMessage(core, message, frame.PostWebMessageAsJson);
        };
        await GuardSocketsAsync(tab, core);
        using var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("hide.js")!;
        using var reader = new StreamReader(stream);
        await core.AddScriptToExecuteOnDocumentCreatedAsync(await reader.ReadToEndAsync());
    }

    // ---- Adblocker ----

    private bool AdBlockActive(CoreWebView2 core) => _settings.AdBlockEnabled && !_settings.IsSiteAllowed(core.Source);

    private bool IsAdvertisement(BrowserTab tab, CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e, string url)
    {
        if (!AdBlockActive(core)) return false;
        // De pagina die je zelf opent wordt niet door de adblocker tegengehouden.
        if (e.ResourceContext == CoreWebView2WebResourceContext.Document && WithoutFragment(url) == tab.MainNavigation) return false;
        var type = TypeOf(e);
        // In een iframe is de Referer het iframe zelf; zonder Referer telt de hoofdpagina.
        var referer = e.Request.Headers.Contains("Referer") ? e.Request.Headers.GetHeader("Referer") : "";
        return _filters.ShouldBlock(url, IsWebUri(referer) ? referer : core.Source, type);
    }

    private static RequestType TypeOf(CoreWebView2WebResourceRequestedEventArgs e) => e.ResourceContext switch
    {
        CoreWebView2WebResourceContext.Document => RequestType.Subdocument,
        CoreWebView2WebResourceContext.Script => RequestType.Script,
        CoreWebView2WebResourceContext.Image => RequestType.Image,
        CoreWebView2WebResourceContext.Stylesheet => RequestType.Stylesheet,
        CoreWebView2WebResourceContext.Font => RequestType.Font,
        CoreWebView2WebResourceContext.Media => RequestType.Media,
        CoreWebView2WebResourceContext.XmlHttpRequest or CoreWebView2WebResourceContext.Fetch
            or CoreWebView2WebResourceContext.EventSource => RequestType.Xhr,
        CoreWebView2WebResourceContext.Websocket => RequestType.WebSocket,
        CoreWebView2WebResourceContext.Ping => RequestType.Ping,
        _ => RequestType.Other
    };

    private void OnHideMessage(CoreWebView2 core, CoreWebView2WebMessageReceivedEventArgs args, Action<string> reply)
    {
        if (!AdBlockActive(core) || args.WebMessageAsJson.Length > 1_000_000) return;
        try
        {
            using var json = JsonDocument.Parse(args.WebMessageAsJson);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("tb", out var kind)
                || kind.ValueKind != JsonValueKind.String) return;
            if (kind.GetString() == "pick") { OnPicked(core, root.GetProperty("selector").GetString() ?? ""); return; }
            if (kind.GetString() != "hide") return;
            List<string> Names(string name) => root.GetProperty(name).EnumerateArray().Select(x => x.GetString() ?? "").ToList();
            var css = _filters.HidingCss(args.Source, Names("classes"), Names("ids"), root.GetProperty("first").GetBoolean());
            if (css.Length > 0) reply(JsonSerializer.Serialize(new { tbCss = css }));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            // Een site kan zelf ook berichten sturen; die zijn niet voor ons.
        }
    }

    private void CountBlocked(BrowserTab tab)
    {
        tab.Blocked++;
        if (tab != _tab) return;
        ShowButtons();
        if (_shownLesson?.Id == "trackers") ShowBasics();
    }

    private async Task UpdateFilterListsAsync(bool force)
    {
        if (!force && !_lists.NeedsUpdate(_settings.FilterLists)) return;
        StatusText.Text = "Filterlijsten bijwerken…";
        foreach (var url in _settings.FilterLists) AddTraffic($"BROWSER  GET     {url}");
        using var http = VpnRoute.CreateHttpClient(_route);
        var errors = await _lists.UpdateAsync(_settings.FilterLists, http, force);
        _filters = await Task.Run(() => _lists.LoadCached(_settings.FilterLists));
        foreach (var error in errors) AddTraffic($"LIJSTFOUT {error}");
        StatusText.Text = $"Adblocker: {_filters.NetworkCount:N0} blokkeer- en {_filters.CosmeticCount:N0} verbergregels"
                          + (errors.Count > 0 ? $"; {errors.Count} lijst(en) niet opgehaald." : ".");
    }

    private void AdBlockButton_Click(object sender, RoutedEventArgs e)
    {
        _settings.AdBlockEnabled = !_settings.AdBlockEnabled;
        SaveAndReload();
    }

    private void AdBlockMenu_Opened(object sender, RoutedEventArgs e)
    {
        AllowSiteItem.IsEnabled = IsWebUri(_browser?.CoreWebView2?.Source ?? "");
        AllowSiteItem.IsChecked = _settings.IsSiteAllowed(_browser?.CoreWebView2?.Source);
        UndoBlockItem.IsEnabled = _ownBlocks.Count > 0;
    }

    private void AllowSite_Click(object sender, RoutedEventArgs e)
    {
        if (!Uri.TryCreate(_browser?.CoreWebView2?.Source, UriKind.Absolute, out var uri)) return;
        var site = Domains.Registrable(uri.IdnHost.ToLowerInvariant());
        if (_settings.AdBlockAllowedSites.RemoveAll(s => s == site) == 0) _settings.AdBlockAllowedSites.Add(site);
        SaveAndReload();
    }

    private async void UpdateLists_Click(object sender, RoutedEventArgs e) =>
        await RunExclusiveAsync(() => UpdateFilterListsAsync(force: true));

    private void OwnFilters_Click(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { _lists.OwnFilters } });
        StatusText.Text = "Eigen filters gelden na 'Filterlijsten nu bijwerken' of een herstart.";
    }

    // ---- VPN, alleen voor deze browser ----

    /// <returns>false als de VPN aan moest maar niet lukte; er wordt dan bewust niet onbeschermd verder gesurft.</returns>
    private async Task<bool> TryOpenRouteAsync(bool enabled)
    {
        CloseRoute();
        if (!enabled) return true;
        try
        {
            StatusText.Text = "VPN verbinden…";
            if (_settings.VpnMode == VpnMode.Proxy)
                _route = VpnRoute.Parse(_settings.ProxyAddress);
            else
            {
                _tunnel = await WireGuardTunnel.StartAsync(Path.Combine(AppContext.BaseDirectory, "wireproxy.exe"),
                    _settings.WireGuardConfig, Path.Combine(DataFolder, "vpn"));
                _tunnel.Stopped += () => Dispatcher.InvokeAsync(() =>
                {
                    Log.Error(Log.VpnLost, "De VPN is weggevallen. Er wordt niets meer geladen.");
                    StatusText.Text = "De VPN is weggevallen. Pagina's laden niet meer tot je de VPN opnieuw start of uitzet.";
                });
                _route = _tunnel.Route;
            }
            Log.Info(Log.VpnOn, $"VPN verbonden ({(_settings.VpnMode == VpnMode.Proxy ? "proxy" : "WireGuard")}).");
            return true;
        }
        catch (Exception ex)
        {
            CloseRoute();
            Log.Error(Log.Problem, $"VPN kon niet starten: {ex.Message}");
            StatusText.Text = "VPN niet verbonden; er wordt niets geladen. Pas de VPN-instellingen aan of zet de VPN uit.";
            MessageBox.Show(this, ex.Message, "VPN kon niet starten", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    private void CloseRoute()
    {
        _tunnel?.Dispose();
        _tunnel = null;
        _route = null;
    }

    private void VpnButton_Click(object sender, RoutedEventArgs e)
    {
        bool proxy = _settings.VpnMode == VpnMode.Proxy;
        var target = proxy ? _settings.ProxyAddress : Path.GetFileName(_settings.WireGuardConfig);
        VpnText.Text = (_settings.VpnEnabled ? _route is null ? "De VPN staat aan, maar is niet verbonden. Er wordt niets geladen." : "De VPN staat aan, alleen voor deze browser." : "De VPN staat uit.")
            + (target.Length > 0 ? $"\n{(proxy ? "Proxy" : "WireGuard")}: {target}" : "\nEr is nog geen VPN ingesteld.");
        VpnToggleButton.Content = _settings.VpnEnabled ? "Uitzetten" : "Aanzetten";
        VpnToggleButton.SetResourceReference(StyleProperty, _settings.VpnEnabled ? "DefaultButtonStyle" : "AccentButtonStyle");
        VpnPopup.IsOpen = true;
    }

    private async void VpnToggle_Click(object sender, RoutedEventArgs e)
    {
        VpnPopup.IsOpen = false;
        bool enable = !_settings.VpnEnabled;
        bool configured = _settings.VpnMode == VpnMode.Proxy ? _settings.ProxyAddress.Length > 0 : _settings.WireGuardConfig.Length > 0;
        if (enable && !configured && new VpnWindow(_settings) { Owner = this }.ShowDialog() != true) return;
        await SwitchVpnAsync(enable);
    }

    private async void VpnSettings_Click(object sender, RoutedEventArgs e)
    {
        VpnPopup.IsOpen = false;
        if (new VpnWindow(_settings) { Owner = this }.ShowDialog() == true && _settings.VpnEnabled) await SwitchVpnAsync(true);
    }

    private Task SwitchVpnAsync(bool enable) => RunExclusiveAsync(async () =>
    {
        await StopBrowserAsync();
        _settings.VpnEnabled = enable;
        _settings.Save();
        ShowButtons();
        bool opened = await TryOpenRouteAsync(enable);
        await RouteChangedAsync();
        if (opened) await StartBrowserAsync();
    });

    // ---- Privacy ----

    private async void PrivacyButton_Click(object sender, RoutedEventArgs e) => await RunExclusiveAsync(async () =>
    {
        // Privé en gewoon gebruiken elk hun eigen opslag; daarvoor moet de motor opnieuw starten.
        await StopBrowserAsync();
        EndExpertSession(); // Een sessie is helemaal privé of helemaal niet.
        _firewallHits.Clear();
        if (_settings.PrivacyEnabled) ClosePrivateTabs();
        else _beforePrivate = _tabs.Concat(_floats.Select(f => f.Tab)).Where(t => t.Inner is null && t.StartUrl is not null && !DocPage.Is(t.StartUrl)).Select(t => t.StartUrl!).ToList();
        _settings.PrivacyEnabled = !_settings.PrivacyEnabled;
        if (_strictMode) StartExpertSession();
        _settings.Save();
        if (_settings.VpnEnabled && _route is null) return; // VPN niet verbonden: niets laden.
        await StartBrowserAsync();
    });

    private List<string> _beforePrivate = [];

    /// <summary>Privacy gaat uit: alles wat daarin openstond, sluit. Wat er daarvoor open was, komt terug. De motor moet gestopt zijn.</summary>
    private void ClosePrivateTabs()
    {
        static bool Leaves(BrowserTab tab) => tab.Inner is null or ToolPage or PlayerPage or IrcPage or SshPage; // Bestanden, Cookies, Torrents en zo tonen niets uit de sessie.
        foreach (var window in _floats.Where(f => Leaves(f.Tab)).ToList()) window.Close();
        foreach (var tab in _tabs.Where(Leaves).ToList())
        {
            _tabs.Remove(tab);
            tab.Shut();
            tab.Page?.Stop();
            StopInner(tab);
            if (tab.Inner is { } inner) BrowserHost.Children.Remove(inner);
            if (DocPage.Of(tab.StartUrl) is { } document) DocPage.Remove(document);
        }
        _panelTab = null; // Ook de chat naast de pagina begint opnieuw.
        _history.Remove(_history.Entries.Where(e => e.Private).ToList());
        _traffic.Clear();
        for (int i = 0; i < _beforePrivate.Count; i++)
            _tabs.Insert(i, new BrowserTab(_beforePrivate[i]) { Title = StartPage.Is(_beforePrivate[i]) ? StartPage.TitleOf(_beforePrivate[i]) : new Uri(_beforePrivate[i]).Host });
        (_beforePrivate, _resume) = ([], 0);
        if (_tabs.All(t => t.Inner is not null)) _tabs.Insert(0, new BrowserTab(_settings.HomePage) { Title = StartPage.Is(_settings.HomePage) ? StartPage.TitleOf(_settings.HomePage) : new Uri(_settings.HomePage).Host });
    }

    private void ApplyTrackingLevel(CoreWebView2 core) => core.Profile.PreferredTrackingPreventionLevel =
        _settings.PrivacyEnabled ? CoreWebView2TrackingPreventionLevel.Strict : CoreWebView2TrackingPreventionLevel.Balanced;

    private async void ClearData_Click(object sender, RoutedEventArgs e)
    {
        if (AnyCore is not { } core) return;
        if (MessageBox.Show(this, "Alle cookies, cache en geschiedenis van deze browser wissen, ook die van de tools en de Pro-sessies? Je wordt overal afgemeld, ook bij beschermde sites.",
                "Sporen wissen", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        await RunExclusiveAsync(async () =>
        {
            await core.Profile.ClearBrowsingDataAsync();
            _history.Remove(_history.Entries.ToList());
            foreach (var tab in AllTabs) tab.Visit = null;
            _history.Save();
            RefreshHistory();
            _traffic.Clear();
            _firewallHits.Clear();
            RefreshFirewall();
            StatusText.Text = "Cookies, cache en geschiedenis zijn gewist.";
        });
    }

    // ---- Motor bijwerken ----

    private async void EngineButton_Click(object sender, RoutedEventArgs e)
    {
        if (_offer is not null && !_engineRestartNeeded) { await InstallAppAsync(); return; }
        if (_engineRestartNeeded || _environment is null || _tab?.Inner is null && _browser is null)
            await RunExclusiveAsync(async () =>
            {
                await StopBrowserAsync();
                if (_settings.VpnEnabled && _route is null)
                {
                    if (!await TryOpenRouteAsync(true)) return;
                    await RouteChangedAsync();
                }
                await StartBrowserAsync();
            });
        else
        {
            await CheckEngineAsync();
            await CheckAppAsync(asked: true);
        }
    }

    private async Task CheckEngineAsync()
    {
        EngineButton.IsEnabled = false;
        try
        {
            using var http = VpnRoute.CreateHttpClient(_route);
            http.Timeout = TimeSpan.FromMinutes(5);
            AddTraffic("BROWSER  GET     https://edgeupdates.microsoft.com/api/products");
            var latest = await EngineUpdater.GetLatestAsync(http);
            var installed = InstalledEngine();
            _settings.LastEngineCheckUtc = DateTime.UtcNow;
            _settings.Save();
            if (installed is not null && installed < latest)
            {
                StatusText.Text = $"Motor bijwerken van {installed} naar {latest}…";
                AddTraffic("BROWSER  GET     installer van go.microsoft.com");
                await EngineUpdater.InstallAsync(http, Path.Combine(DataFolder, "updates"));
                var before = installed;
                installed = InstalledEngine();
                Log.Info(Log.EngineUpdated, $"Browsermotor bijgewerkt van {before} naar {installed}.");
            }
            _engineRestartNeeded |= installed > EngineUpdater.ParseVersion(_environment?.BrowserVersionString);
            StatusText.Text = _engineRestartNeeded ? $"Motor {installed} staat klaar. Klik op 'Update' om over te schakelen."
                : installed >= latest ? $"De motor is up-to-date ({installed})."
                : $"Motor {installed} blijft voorlopig staan; Windows installeert {latest} later automatisch.";
        }
        catch (Exception ex)
        {
            Log.Warn(Log.Problem, $"Motor bijwerken lukte niet: {ex.Message}");
            StatusText.Text = $"Motor bijwerken lukte niet: {ex.Message}";
        }
        finally
        {
            EngineButton.IsEnabled = true;
            ShowButtons();
        }
    }

    private static Version? InstalledEngine() =>
        EngineUpdater.ParseVersion(CoreWebView2Environment.GetAvailableBrowserVersionString());

    // ---- Hulpfuncties ----

    private string CurrentUrl() => _browser?.CoreWebView2?.Source is { } url && IsWebUri(url) ? url
        : IsWebUri(AddressBox.Text) ? AddressBox.Text : _settings.HomePage;

    private static string WithoutFragment(string url) => url.Split('#')[0];

    private void SaveAndReload()
    {
        _settings.Save();
        if (_tab is not null) _tab.Blocked = 0;
        ShowButtons();
        _browser?.CoreWebView2?.Reload();
    }

    /// <summary>Voert één ingreep tegelijk uit en zet de knoppen zolang uit.</summary>
    private async Task RunExclusiveAsync(Func<Task> action)
    {
        if (!MayLose(AllTabs)) return;
        Button[] buttons = [AdBlockButton, VpnButton, VpnSettingsButton, PrivacyButton, EngineButton];
        foreach (var button in buttons) button.IsEnabled = false;
        try { await action(); }
        catch (Exception ex)
        {
            StatusText.Text = $"Mislukt: {ex.Message}";
            MessageBox.Show(this, ex.Message, "Dat lukte niet", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            foreach (var button in buttons) button.IsEnabled = true;
            ShowButtons();
            foreach (var page in AllTabs.Select(t => t.Inner).OfType<ConfigPage>()) if (page.IsVisible) page.ShowList();
        }
    }

    private void ShowButtons()
    {
        SetToggle(AdBlockButton, "Adblock", _settings.AdBlockEnabled, _tab?.Blocked > 0 ? $" ({_tab.Blocked})" : "");
        SetToggle(VpnButton, "VPN", _settings.VpnEnabled, _settings.VpnEnabled && _route is null ? " (niet verbonden)" : "");
        SetToggle(PrivacyButton, "Privacy", _settings.PrivacyEnabled);
        ShowMode();
        ShowFirewall();
        SetToggle(StepButton, "Stap voor stap", _stepping);
        StepButton.Visibility = NetworkButton.Visibility = ToolsButton.Visibility = CookieButton.Visibility = FirewallArea.Visibility = _strictMode ? Visibility.Visible : Visibility.Collapsed;
        SetCaption(CookieButton, "Cookies");
        SetCaption(LockButton, "Op slot");
        SetCaption(NetworkButton, "Netwerk");
        SetCaption(ToolsButton, "Tools");
        SetCaption(SiteResetButton, "Reset");
        SetCaption(EngineButton, _engineRestartNeeded ? "Update: herstart" : _offer is not null ? $"Update: {_offer.Version}" : "Update");
        EngineButton.SetResourceReference(StyleProperty, _engineRestartNeeded || _offer is not null ? "AccentButtonStyle" : "DefaultButtonStyle");
        if (_settings.VpnEnabled && _route is null) VpnButton.SetResourceReference(BackgroundProperty, "SystemFillColorCriticalBrush");
        else VpnButton.ClearValue(BackgroundProperty);
    }

    private static void SetToggle(Button button, string name, bool on, string extra = "")
    {
        SetCaption(button, $"{name}: {(on ? "AAN" : "UIT")}{extra}");
        // Aan krijgt de accentkleur die in Windows gekozen is.
        button.SetResourceReference(StyleProperty, on ? "AccentButtonStyle" : "DefaultButtonStyle");
    }

    private static void SetCaption(Button button, string text)
    {
        if (System.Windows.Automation.AutomationProperties.GetName(button) == text) return;
        System.Windows.Automation.AutomationProperties.SetName(button, text);
        var icon = new TextBlock { Text = (string)button.Tag, FontSize = 14, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        button.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } } };
    }
}

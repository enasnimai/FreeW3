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
    private readonly BrowserSettings _settings = VpnChild.Start is { } window ? BrowserSettings.ForVpnWindow(window) : BrowserSettings.Load(Path.Combine(DataFolder, "settings.json"));
    private readonly FilterListStore _lists = new(Path.Combine(HomeFolder, "filters")) { Given = VpnChild.Start?.Filters };
    private FilterEngine _filters = new();
    private CoreWebView2Environment? _environment;
    private WireGuardTunnel? _tunnel;
    private VpnRoute? _route;
    private bool _engineRestartNeeded;
    private readonly SemaphoreSlim _exclusiveGate = new(1, 1); // Eén ingreep op de motor tegelijk.
    private readonly CancellationTokenSource _leaveStop = new(); // Breekt bij het sluiten lopende downloads af.
    private static readonly TimeSpan EngineLimit = TimeSpan.FromMinutes(2); // Antwoordt de motor niet, dan mag dat het sluiten niet blijven tegenhouden.

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        StartFirewall();
        ShowFavoritesBar();
        ResumeMode();
        ShowEngine();
        if (!InVpnWindow) _ = SweepIsolationAsync(); // Daar kan nog iets van het hoofdvenster lopen.
        bool check = false;
        if (VpnChild.Start is { } window)
        {
            await RunExclusiveAsync(async () =>
            {
                if (window.Vpn.Config.Length > 0) WireGuardFile.Save(DataFolder, window.Vpn.Config); // Enkel leesbaar met de sleutel in het geheugen van dit venster.
                _filters = await Task.Run(() => _lists.LoadCached(_settings.FilterLists));
                UseDns();
                if (await TryOpenRouteAsync(true)) await StartBrowserAsync();
            });
            if (_leaving) return;
            if (_strictMode) FollowPlaces();
            FollowNetwork();
            return;
        }
        var choice = SetupChoice.Read();
        if (_settings.IsNew)
        {
            choice.Apply(_settings);
            check = choice.Check;
            _settings.Save();
        }
        if (choice.ApplyAi(_settings)) { _settings.Save(); AiChanged(); }
        await RunExclusiveAsync(async () =>
        {
            _filters = await Task.Run(() => _lists.LoadCached(_settings.FilterLists));
            // Staat de VPN aan, dan gaat er niets de deur uit voordat de tunnel werkt.
            UseDns();
            if (!await TryOpenRouteAsync(_settings.VpnEnabled)) return;
            await UpdateFilterListsAsync(force: false);
            await StartBrowserAsync();
        });
        if (_leaving) return;
        AddChosen(choice);
        if (check)
        {
            var first = _tab;
            await OpenScanAsync();
            if (first is { IsClosed: false }) await ShowTabAsync(first); // Je begint op de startpagina; de controle staat klaar.
        }
        await ResumeTorrentsAsync();
        if (_strictMode) FollowPlaces();
        if (_browser is not null && _settings.AutoUpdateEngine && DateTime.UtcNow - _settings.LastEngineCheckUtc > TimeSpan.FromHours(24))
            await CheckEngineAsync(asked: false);
        FollowNetwork();
        await FollowAppAsync();
    }

    // ---- Motor starten en herstarten ----

    /// <summary>Start de motor en heropent de tabbladen van voor de herstart, of de startpagina.</summary>
    private async Task StartBrowserAsync()
    {
        ReadTabs();
        if (_tabs.Count == 0 && _waiting is [StartPage.Help])
        {
            // Vanuit het installatieprogramma: eerst gewoon de startpagina, met de uitleg klaar in het tabblad ernaast.
            _waiting.Clear();
            _tabs.Add(new BrowserTab(_settings.HomePage) { Title = StartPage.Is(_settings.HomePage) ? StartPage.TitleOf(_settings.HomePage) : new Uri(_settings.HomePage).Host });
            _tabs.Add(new BrowserTab(StartPage.Help) { Title = StartPage.TitleOf(StartPage.Help) });
        }
        if (_tabs.Count == 0 && _waiting.Count > 0)
        {
            ChoseSite(_waiting[0]);
            _tabs.Add(new BrowserTab(_waiting[0]) { Title = new Uri(_waiting[0]) is { IsFile: false } site ? site.Host : System.IO.Path.GetFileName(new Uri(_waiting[0]).LocalPath) });
            _waiting.RemoveAt(0);
        }
        if (_tabs.Count == 0) _tabs.Add(new BrowserTab(_settings.HomePage) { Title = StartPage.Is(_settings.HomePage) ? StartPage.TitleOf(_settings.HomePage) : new Uri(_settings.HomePage).Host });
        // Extensies draaien niet in de echte privémodus. Wie ze daar toch wil, krijgt een apart profiel dat telkens gewist wordt.
        _wipedProfile = _settings.PrivacyEnabled && _settings.ExtensionsInPrivate;
        _profileReady = false;
        _environment = await CreateEnvironmentAsync();
        LogEngine();
        if (_cleanFirst) await StartCleanAsync();
        _environment.NewBrowserVersionAvailable += (_, _) => Dispatcher.InvokeAsync(() =>
        {
            _engineRestartNeeded = true;
            ShowButtons();
            StatusText.Text = "A new engine version is ready. Click 'Update' to switch.";
        });
        ChoseSite(_settings.HomePage);
        await ShowTabAsync(_tab ?? _tabs[Math.Min(_resume, _tabs.Count - 1)]);
        foreach (var window in _floats.ToList()) await LoadFloatAsync(window);
        ShowPanel();
        foreach (var page in AllTabs.Select(t => t.Inner).OfType<CookiePage>().ToList()) if (page.IsVisible) await page.LoadAsync(); // Een ander profiel heeft andere cookies.
        _engineRestartNeeded = false;
        ShowButtons();
        await OpenWaitingAsync();
        StatusText.Text = "Ready.";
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
        _shieldSecret = Disguise.NewSecret();
        OpenGate();
        var options = new CoreWebView2EnvironmentOptions
        {
            AdditionalBrowserArguments = $"{VpnRoute.BrowserArguments(_route, _settings.HideLocalAddresses, _gate?.Port ?? 0)} {EngineFlags.Arguments(_settings)} {PrintArguments()}".Trim(),
            AreBrowserExtensionsEnabled = true,
            IsCustomCrashReportingEnabled = true // Crashrapporten gaan dan niet naar Microsoft.
        };
        try { CookieRule.Apply(folder, _settings.BlockThirdPartyCookies, _settings.ThirdPartySites, "Default", WipedProfile); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AddTraffic($"LIST-ERROR Cookie rule not set: {ex.Message}"); }
        // De motor start opnieuw bij elke wissel van de VPN, dus dit klopt altijd met hoe je nu surft.
        if (_settings.WebLanguage is { Length: > 0 } language) options.Language = language;
        try
        {
            return await CoreWebView2Environment.CreateAsync(null, folder, options).WaitAsync(EngineLimit);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            if (MessageBox.Show(this, "The Microsoft Edge WebView2 Runtime is missing. Download it from Microsoft and install it now?" + (_route is null ? "" : AroundVpn),
                    "Engine missing", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) throw;
            StatusText.Text = "Installing WebView2 Runtime…";
            using var http = VpnRoute.CreateHttpClient(_route);
            http.Timeout = TimeSpan.FromMinutes(5);
            await EngineUpdater.InstallAsync(http, Path.Combine(DataFolder, "updates"), _leaveStop.Token);
            return await CoreWebView2Environment.CreateAsync(null, folder, options).WaitAsync(EngineLimit);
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
        if (_closingVpnWindows) { e.Cancel = true; return; }
        if (!_leaving && !_left && !_locked && !_vpnWindowsClosed && (!MayLose(AllTabs) || !MayStopDownloads() || !MayLoseFiles() || !MayCloseVpnWindows())) { e.Cancel = true; return; }
        if (_vpnWindows.Count > 0 && !_leaving && !_left) { e.Cancel = true; CloseAfterVpnWindowsAsync(); return; }
        SaveTabs(last: true); // Nu nog: straks weten de pagina's hun adres niet meer.
        bool isolated = Checking;
        bool busy = _exclusiveGate.CurrentCount == 0;
        if (_left || !_wipedProfile && !ClearsOnExit && Secrets.Vault is null && !isolated && !busy && _passing.Count == 0) return;
        e.Cancel = true;
        if (_leaving) return;
        _leaving = true;
        foreach (var tab in AllTabs) tab.Shut();
        _consent?.Close();
        IsEnabled = false;
        if (_passing.Count > 0) { StatusText.Text = "Passing your files on to your main window…"; await PassedOnAsync(); }
        await FinishExclusiveAsync();
        StatusText.Text = "Erasing traces…";
        if (isolated) await CloseChecksAsync(); // Wat in de afzondering draait, mag FreeW3 niet overleven.
        await Task.WhenAny(ClearOnExitAsync(), Task.Delay(TimeSpan.FromSeconds(8)));
        await WipeAsync();
        SaveHistory();
        await SealAsync();
        _left = true;
        Close();
    }

    private async Task StopBrowserAsync()
    {
        var views = AllTabs.Select(t => t.View).OfType<Microsoft.Web.WebView2.Wpf.WebView2>().Concat(_lingering.Select(t => t.View!)).ToList();
        if (_fullTab is { Inner: null } || _floats.Any(f => f.Tab.Inner is null && f.Full.On)) LeaveAllFull();
        foreach (var active in _active.ToList()) active.EngineGone?.Invoke();
        _lingering.Clear(); // Hun weergaven zitten al in de lijst hierboven.
        foreach (var tab in AllTabs) if (tab.Inner is null) tab.Shut();
        // Ook de terminal draait op de motor en zou hem anders openhouden.
        bool terminals = false;
        foreach (var page in AllTabs.Select(t => t.Inner).OfType<SshPage>()) if (page.Connected) { page.Stop("The browser engine restarted. Connect again."); terminals = true; }
        if (_translator?.Running == true) { _translator.Stop("The browser engine restarted."); terminals = true; }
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
            throw new TimeoutException("The previous browser engine does not close. Close the browser and start it again.");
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
            if (CatchesSignIn(tab, args) || AllowsFromPage(tab, core, args) || TakesOver(tab, core, args) || RefusesRedirect(tab, core, args)) return;
            if (!args.IsRedirected) { tab.Caught = false; HandOver(tab); }
            LeaveTranslation(tab);
            if (Uri.TryCreate(args.Uri, UriKind.Absolute, out var opened) && opened.Host.Length > 0) _gate?.Asked(opened.IdnHost);
            FollowFromHome(core.Source, args.Uri);
            DropRights(tab);
            ArmScripts(tab, core, args.Uri);
            _ = GuardSocketsAsync(tab, core);
            _ = ShieldAsync(tab, core);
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
        core.ContextMenuRequested += (_, args) => { OfferBlocking(tab, core, args); OfferVideo(tab, core, args); OfferTor(core, args); OfferVpnWindows(core, args); OfferTranslation(tab, core, args); OfferSaving(tab, core, args); OfferPrinting(tab, core, args); };
        core.NavigationCompleted += (_, args) =>
        {
            if (tab.TakenOver) { tab.TakenOver = false; return; }
            if (tab.Caught && args.WebErrorStatus is CoreWebView2WebErrorStatus.ConnectionAborted) { tab.Caught = false; if (tab == _tab) { ShowBasics(); ShowDocBar(); } return; }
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
                Log.FileOnly($"Page not loaded: {(failed.IsFile ? "a file" : failed.Host)} ({args.WebErrorStatus})");
            }
            if (args.IsSuccess) tab.LoggedFailure = "";
            if (args.IsSuccess) FollowTranslation(tab, core);
            if (tab == _tab) ShowBasics();
            if (tab == _tab) ShowDocBar();
            if (tab == _tab) StatusText.Text = StartPage.Is(core.Source) ? "Ready." : tab.FirewallCode.Length > 0 ? $"The firewall denies {core.Source}"
                : args.IsSuccess ? $"Loaded: {core.Source}" : Uri.TryCreate(core.Source, UriKind.Absolute, out var tried) && _gate?.Of(tried.IdnHost) is { Problem.Length: > 0 } contact ? contact.Problem : $"Navigation error: {args.WebErrorStatus}";
        };
        core.PermissionRequested += (_, args) => OnPermission(tab, core, args);
        core.ProcessFailed += (_, args) => Log.Error(Log.EngineCrashed, $"Part of the browser engine stopped: {args.ProcessFailedKind}, {args.Reason}, code {args.ExitCode}.");
        core.LaunchingExternalUriScheme += (_, args) => OnExternalLink(args);
        core.ContainsFullScreenElementChanged += (_, _) => PageFullScreen(tab, core);
        core.DownloadStarting += (_, args) => FollowDownload(tab, args);
        core.SaveAsUIShowing += (_, args) => KeepPage(tab, core, args);
        core.HistoryChanged += (_, _) => { if (tab == _tab) ShowNavigation(); tab.Float?.Refresh(); };
        core.SourceChanged += (_, args) =>
        {
            if (!args.IsNewDocument) RecordPage(tab, core); // Sites die van adres wisselen zonder een nieuwe pagina te laden.
            StopOnline(tab, core.Source);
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
        core.WebMessageReceived += (_, args) => OnHideMessage(core, args, core.PostWebMessageAsJson);
        core.FrameCreated += (_, args) =>
        {
            var frame = args.Frame;
            frame.WebMessageReceived += (_, message) => OnHideMessage(core, message, frame.PostWebMessageAsJson);
        };
        await CatchDownloadsAsync(tab, core);
        await GuardSocketsAsync(tab, core);
        using var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("hide.js")!;
        using var reader = new StreamReader(stream);
        await core.AddScriptToExecuteOnDocumentCreatedAsync(await reader.ReadToEndAsync());
        await ShieldAsync(tab, core);
    }

    // ---- Adblocker ----

    private bool AdBlockActive(CoreWebView2 core) => _settings.AdBlockEnabled && !_settings.IsSiteAllowed(core.Source);

    private (bool Block, string? Redirect, bool Trusted) IsAdvertisement(BrowserTab tab, CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e, string url)
    {
        if (!AdBlockActive(core)) return default;
        // De pagina die je zelf opent wordt niet door de adblocker tegengehouden.
        if (e.ResourceContext == CoreWebView2WebResourceContext.Document && WithoutFragment(url) == tab.MainNavigation) return default;
        var type = TypeOf(e);
        // In een iframe is de Referer het iframe zelf; zonder Referer telt de hoofdpagina.
        var referer = e.Request.Headers.Contains("Referer") ? e.Request.Headers.GetHeader("Referer") : "";
        return _filters.Decide(url, IsWebUri(referer) ? referer : core.Source, type, e.Request.Method);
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
            if (root.GetProperty("first").GetBoolean() && _filters.Procedures(args.Source) is { Count: > 0 } rules) reply(JsonSerializer.Serialize(new { tbProc = rules }));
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
        StatusText.Text = "Updating filter lists…";
        foreach (var url in _settings.FilterLists) AddTraffic($"BROWSER  GET     {url}");
        using var http = VpnRoute.CreateHttpClient(_route);
        var errors = await _lists.UpdateAsync(_settings.FilterLists, http, force, _leaveStop.Token);
        _filters = await Task.Run(() => _lists.LoadCached(_settings.FilterLists));
        foreach (var error in errors) AddTraffic($"LIST-ERROR {error}");
        StatusText.Text = $"Ad blocker: {_filters.NetworkCount:N0} blocking and {_filters.CosmeticCount:N0} hiding rules"
                          + (errors.Count > 0 ? $"; {errors.Count} list(s) not fetched." : ".");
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
        await (OnlyMain("Filter lists") ? Task.CompletedTask : RunExclusiveAsync(() => UpdateFilterListsAsync(force: true)));

    private async Task OpenScanAsync()
    {
        if (OnlyMain("Check this PC")) return;
        if (AllTabs.FirstOrDefault(t => t.Inner is ScanPage) is { } open) { await ShowTabAsync(open); return; }
        await OpenInnerAsync(new ScanPage(DataFolder, () => _settings.VpnEnabled && _route is null ? null : VpnRoute.CreateHttpClient(_route)), "Check this PC");
    }

    private async void OwnFilters_Click(object sender, RoutedEventArgs e)
    {
        if (OnlyMain("Own filters")) return;
        if (AllTabs.FirstOrDefault(t => t.Inner is FiltersPage) is { } open) { await ShowTabAsync(open); return; }
        FiltersPage page;
        try { page = new FiltersPage(_lists, async () => _filters = await Task.Run(() => _lists.LoadCached(_settings.FilterLists))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { StatusText.Text = $"Your filters cannot be read: {ex.Message}"; return; }
        page.Edited += changed => { if (AllTabs.FirstOrDefault(t => t.Inner == page) is { } tab) tab.Unsaved = changed; };
        await OpenInnerAsync(page, "Own filters");
    }

    // ---- VPN, alleen voor deze browser ----

    /// <returns>false als de VPN aan moest maar niet lukte; er wordt dan bewust niet onbeschermd verder gesurft.</returns>
    private async Task<bool> TryOpenRouteAsync(bool enabled)
    {
        CloseRoute();
        _freeServer = false;
        if (!enabled) return true;
        try
        {
            StatusText.Text = "Connecting VPN…";
            if (_settings.VpnMode == VpnMode.Proxy)
                _route = VpnRoute.Parse(_settings.ProxyAddress);
            else
            {
                string? inside = !WireGuardFile.IsInside(_settings.WireGuardConfig) ? null : WireGuardFile.Load(DataFolder) ?? throw new InvalidDataException("The stored WireGuard file is gone. Choose it again in VPN settings.");
                try { _freeServer = Torrents.FreeProton(_settings.WireGuardName + "\n" + (inside ?? await File.ReadAllTextAsync(_settings.WireGuardConfig))); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _freeServer = false; } // Het starten zelf meldt wat er mis is.
                _tunnel = await WireGuardTunnel.StartAsync(Path.Combine(AppContext.BaseDirectory, "wireproxy.exe"),
                    _settings.WireGuardConfig, inside, inside is null ? Path.Combine(DataFolder, "vpn") : WorkFolder);
                _tunnel.Stopped += () => Dispatcher.InvokeAsync(() =>
                {
                    Log.Error(Log.VpnLost, "The VPN connection was lost. Nothing is loaded anymore.");
                    StatusText.Text = "The VPN connection was lost. Pages will not load until you restart the VPN or turn it off.";
                });
                _route = _tunnel.Route;
            }
            Log.Info(Log.VpnOn, $"VPN connected ({(_settings.VpnMode == VpnMode.Proxy ? "proxy" : "WireGuard")}).");
            LookOnceConnected();
            return true;
        }
        catch (Exception ex)
        {
            CloseRoute();
            Log.Error(Log.Problem, $"The VPN could not start: {ex.Message}");
            StatusText.Text = "VPN not connected; nothing is loaded. Change the VPN settings or turn the VPN off.";
            MessageBox.Show(this, ex.Message, "The VPN could not start", MessageBoxButton.OK, MessageBoxImage.Warning);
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
        var target = proxy ? _settings.ProxyAddress : WireGuardFile.IsInside(_settings.WireGuardConfig) ? _settings.WireGuardName : Path.GetFileName(_settings.WireGuardConfig);
        VpnText.Text = (_settings.VpnEnabled ? _route is null ? "The VPN is on but not connected. Nothing is loaded." : "The VPN is on, for this browser only." : "The VPN is off.")
            + (target.Length > 0 ? $"\n{(proxy ? "Proxy" : "WireGuard")}: {target}" : "\nNo VPN has been set up yet.");
        VpnToggleButton.Content = _settings.VpnEnabled ? "Turn off" : "Turn on";
        VpnToggleButton.SetResourceReference(StyleProperty, _settings.VpnEnabled ? "DefaultButtonStyle" : "AccentButtonStyle");
        FreeVpnButton.Visibility = target.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        VpnWindowsTitle.Visibility = VpnWindowsButton.Visibility = VpnSettingsButton.Visibility = InVpnWindow ? Visibility.Collapsed : Visibility.Visible;
        if (VpnChild.Start is { } own)
        {
            VpnText.Text = (_route is null ? "Not connected. Nothing is loaded." : "Only this window uses this VPN.") + $"\n{own.Vpn.Kind}: {own.Vpn.Name}";
            FreeVpnButton.Visibility = Visibility.Collapsed;
            VpnToggleButton.Content = "Connect again";
        }
        FillVpnWindows();
        VpnPopup.IsOpen = true;
    }

    private async void VpnToggle_Click(object sender, RoutedEventArgs e)
    {
        VpnPopup.IsOpen = false;
        if (InVpnWindow) { await SwitchVpnAsync(true); return; } // Uitzetten kan hier niet: dan zou dit venster je eigen adres tonen.
        bool enable = !_settings.VpnEnabled;
        bool configured = _settings.VpnMode == VpnMode.Proxy ? _settings.ProxyAddress.Length > 0 : _settings.WireGuardConfig.Length > 0;
        if (enable && !configured && !AskVpn()) return;
        if ((enable ? AsksClean() : false) is not { } clean) return;
        await SwitchVpnAsync(enable, clean);
    }

    private async void VpnSettings_Click(object sender, RoutedEventArgs e)
    {
        VpnPopup.IsOpen = false;
        if (AskVpn() && _settings.VpnEnabled) await SwitchVpnAsync(true);
    }

    private bool AskVpn()
    {
        var window = new VpnWindow(_settings, DataFolder) { Owner = this };
        bool saved = window.ShowDialog() == true;
        if (window.Free) ShowFreeVpn();
        return saved;
    }

    private bool _cleanFirst;
    /// <summary>Gelezen voor de motor stopt: een cookie van daarnet staat soms nog niet op schijf.</summary>
    private IReadOnlyList<string>? _keptCookies;
    private bool _keptPrivate;

    /// <summary>Een cookie van daarnet verraadt je ook met een ander adres.</summary>
    /// <returns>Null: toch niet aanzetten.</returns>
    private bool? AsksClean()
    {
        if (_settings.VpnCookies != "ask") return _settings.VpnCookies == "clean";
        return MessageBox.Show(this, "Start the VPN with clean cookies?\n\nA site where you were before can recognize you by its cookies, also with another address. With clean cookies you are a new visitor, but you have to sign in again."
            + (_settings.ProtectedCookieSites.Count > 0 ? " Sites that you protected in Cookies keep their cookies." : "") + "\n\nYou can choose a fixed answer in VPN settings.",
            "VPN and cookies", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.No) switch { MessageBoxResult.Yes => true, MessageBoxResult.No => false, _ => null };
    }

    /// <summary>Voor de eerste pagina laadt: cookies, gegevens van sites en de cache weg, en een andere vingerafdruk.</summary>
    private async Task StartCleanAsync()
    {
        StatusText.Text = "Erasing cookies…";
        await InBrowserAsync("about:blank", async core =>
        {
            // Alles weg, zonder uitzondering: een site kan ook zonder cookie iets bewaard hebben, en de engine zegt niet welke. Daarna alleen de cookies van beschermde sites terug.
            var sites = _settings.ProtectedCookieSites;
            async Task<IReadOnlyList<string>> Protected() => sites.Count == 0 ? [] : CookieItem.Keep(await core.CallDevToolsProtocolMethodAsync("Network.getAllCookies", "{}").WaitAsync(EngineLimit), sites);
            // Nooit van Privacy naar gewoon surfen of omgekeerd: dan zou een site die twee aan elkaar kunnen koppelen.
            var keep = _keptCookies is { } kept && _keptPrivate == _settings.PrivacyEnabled ? kept : await Protected();
            await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.AllSite | CoreWebView2BrowsingDataKinds.DiskCache).WaitAsync(EngineLimit);
            _cleanFirst = false; // Pas nu: lukte het wissen niet, dan begint een volgende start daar opnieuw mee.
            // De engine zegt soms al "klaar" terwijl ze nog wist. Daarom nakijken tot het twee keer na elkaar klopt.
            for (int round = 0, calm = 0; keep.Count > 0 && round < 10 && calm < 2; round++)
            {
                if ((await Protected()).Count >= keep.Count) calm++;
                else
                {
                    calm = 0;
                    foreach (var cookie in keep)
                        try { await core.CallDevToolsProtocolMethodAsync("Network.setCookie", cookie).WaitAsync(EngineLimit); }
                        catch (Exception ex) when (ex is ArgumentException or System.Runtime.InteropServices.COMException) { } // Net verlopen of ongeldig: de andere moeten er wel komen.
                }
                await Task.Delay(250);
            }
            return true;
        }, default);
        _keptCookies = null;
        _shieldSecret = Disguise.NewSecret();
    }

    private Task SwitchVpnAsync(bool enable, bool clean = false) => RunExclusiveAsync(async () =>
    {
        _cleanFirst = clean;
        (_keptCookies, _keptPrivate) = (null, _settings.PrivacyEnabled);
        if (clean && _settings.ProtectedCookieSites.Count > 0 && _environment is not null)
            _keptCookies = await WithCoreAsync(async core => CookieItem.Keep(await core.CallDevToolsProtocolMethodAsync("Network.getAllCookies", "{}").WaitAsync(EngineLimit), _settings.ProtectedCookieSites));
        StopDirect(); // Wat nog langs de oude weg loopt, stopt vóór er iets verandert.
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
        _keptCookies = null;
        if (_strictMode) StartExpertSession();
        _settings.Save();
        if (_settings.VpnEnabled && _route is null) return; // VPN niet verbonden: niets laden.
        await StartBrowserAsync();
    });

    private List<string> _beforePrivate = [];

    /// <summary>Privacy gaat uit: alles wat daarin openstond, sluit. Wat er daarvoor open was, komt terug. De motor moet gestopt zijn.</summary>
    private void ClosePrivateTabs()
    {
        static bool Leaves(BrowserTab tab) => tab.Inner is null or AiChatPage or ToolPage or PlayerPage or IrcPage or SshPage; // Bestanden, Cookies, Torrents en zo tonen niets uit de sessie.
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
        ClosePanelChat();
        HideDownloadBar(); // Daar kan nog een naam uit de privésessie staan.
        _history.Remove(_history.Entries.Where(e => e.Private).ToList());
        _closed.RemoveAll(t => t.Private);
        _privateRights.Clear();
        _privateSites.Clear();
        _traffic.Clear();
        for (int i = 0; i < _beforePrivate.Count; i++)
            _tabs.Insert(i, new BrowserTab(_beforePrivate[i]) { Title = StartPage.Is(_beforePrivate[i]) ? StartPage.TitleOf(_beforePrivate[i]) : new Uri(_beforePrivate[i]).Host });
        (_beforePrivate, _resume) = ([], 0);
        if (_tabs.All(t => t.Inner is not null)) _tabs.Insert(0, new BrowserTab(_settings.HomePage) { Title = StartPage.Is(_settings.HomePage) ? StartPage.TitleOf(_settings.HomePage) : new Uri(_settings.HomePage).Host });
    }

    private void ApplyTrackingLevel(CoreWebView2 core) => core.Profile.PreferredTrackingPreventionLevel =
        _settings.PrivacyEnabled ? CoreWebView2TrackingPreventionLevel.Strict : CoreWebView2TrackingPreventionLevel.Balanced;

    /// <summary>Alleen kopieën van bestanden: aanmeldingen, cookies en instellingen van sites blijven.</summary>
    private async Task ClearCacheAsync()
    {
        StatusText.Text = "Clearing the cache…";
        try
        {
            // Werkt ook zonder open website: dan even met een lege pagina op de achtergrond.
            await WithCoreAsync(async core => { await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.DiskCache | CoreWebView2BrowsingDataKinds.CacheStorage); return true; });
            StatusText.Text = "The cache of all sites has been cleared. You are still signed in everywhere.";
        }
        catch (Exception ex) { StatusText.Text = $"Could not clear the cache: {ex.Message}"; }
    }

    private async void ClearData_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Erase all cookies, cache and history of this browser, including those of the tools and Pro sessions? You will be signed out everywhere, including protected sites.",
                "Erase traces", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await RunExclusiveAsync(async () =>
        {
            await WithCoreAsync(async core => { await core.Profile.ClearBrowsingDataAsync().WaitAsync(EngineLimit); return true; });
            _history.Remove(_history.Entries.ToList());
            _settings.HomeSites = [];
            _ownSites.Clear();
            _privateSites.Clear();
            _settings.Save();
            ForgetClosed();
            foreach (var tab in AllTabs) tab.Visit = null;
            _history.Save();
            RefreshHistory();
            _traffic.Clear();
            _firewallHits.Clear();
            RefreshFirewall();
            StatusText.Text = "Cookies, cache and history have been erased.";
        });
    }

    // ---- Motor bijwerken ----

    private async void EngineButton_Click(object sender, RoutedEventArgs e)
    {
        if (OnlyMain("Update") && !_engineRestartNeeded && _environment is not null) return;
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
            await CheckEngineAsync(asked: true);
            await CheckAppAsync(asked: true);
        }
    }

    private const string AroundVpn = "\n\nNote: Microsoft's installer does not use the VPN of FreeW3. Microsoft then sees your real IP address.";

    /// <param name="asked">Je klikte zelf op Update. Alleen dan mag Microsofts installer buiten de VPN om.</param>
    private async Task CheckEngineAsync(bool asked)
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
            if (installed is not null && installed < latest && _settings.VpnEnabled && !(asked && MessageBox.Show(this, $"Engine {latest} is available; you have {installed}. Install it now?{AroundVpn}", "Engine update", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes))
            {
                StatusText.Text = $"Engine {latest} is available. FreeW3 does not install it while the VPN is on, because Microsoft's installer goes around the VPN.";
                return;
            }
            if (installed is not null && installed < latest)
            {
                StatusText.Text = $"Updating engine from {installed} to {latest}…";
                AddTraffic("BROWSER  GET     installer from go.microsoft.com");
                await EngineUpdater.InstallAsync(http, Path.Combine(DataFolder, "updates"));
                var before = installed;
                installed = InstalledEngine();
                Log.Info(Log.EngineUpdated, $"Browser engine updated from {before} to {installed}.");
            }
            _engineRestartNeeded |= installed > EngineUpdater.ParseVersion(_environment?.BrowserVersionString);
            StatusText.Text = _engineRestartNeeded ? $"Engine {installed} is ready. Click 'Update' to switch."
                : installed >= latest ? $"The engine is up to date ({installed})."
                : $"Engine {installed} stays for now; Windows installs {latest} automatically later.";
        }
        catch (Exception ex)
        {
            Log.Warn(Log.Problem, $"Could not update the engine: {ex.Message}");
            StatusText.Text = $"Could not update the engine: {ex.Message}";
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
        await _exclusiveGate.WaitAsync();
        // Wat al gevraagd was voor het sluiten, loopt nog af; de vraag over niet-bewaarde wijzigingen is dan al gesteld.
        try { if (_leaving || MayLose(AllTabs)) await RunAloneAsync(action); }
        finally { _exclusiveGate.Release(); }
    }

    /// <summary>Voor het opruimen: wacht tot elke gevraagde ingreep klaar is en laat er daarna geen meer toe. Anders schrijft of start die er nog doorheen.</summary>
    private async Task FinishExclusiveAsync()
    {
        _leaveStop.Cancel();
        await _exclusiveGate.WaitAsync(); // Komt niet meer vrij.
    }

    private async Task RunAloneAsync(Func<Task> action)
    {
        Button[] buttons = [AdBlockButton, VpnButton, VpnSettingsButton, PrivacyButton, EngineButton];
        foreach (var button in buttons) button.IsEnabled = false;
        try { await action(); }
        catch (OperationCanceledException) when (_leaving) { }
        catch (Exception ex)
        {
            StatusText.Text = $"Failed: {ex.Message}";
            MessageBox.Show(this, ex.Message, "That did not work", MessageBoxButton.OK, MessageBoxImage.Error);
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
        SetToggle(VpnButton, "VPN", _settings.VpnEnabled, _settings.VpnEnabled && _route is null ? " (not connected)" : "");
        SetToggle(PrivacyButton, "Privacy", _settings.PrivacyEnabled);
        ShowMode();
        ShowFirewall();
        SetToggle(StepButton, "Step by step", _stepping);
        StepButton.Visibility = _strictMode ? Visibility.Visible : Visibility.Collapsed;
        SetCaption(LockButton, "Lock");
        SetCaption(ToolsButton, "Toolbox");
        SetCaption(SiteResetButton, "Reset this site");
        SetCaption(EngineButton, _engineRestartNeeded ? "Update: restart" : _offer is not null ? $"Update: {_offer.Version}" : "Update");
        EngineButton.SetResourceReference(StyleProperty, _engineRestartNeeded || _offer is not null ? "AccentButtonStyle" : "DefaultButtonStyle");
        if (_settings.VpnEnabled && _route is null) VpnButton.SetResourceReference(BackgroundProperty, "SystemFillColorCriticalBrush");
        else VpnButton.ClearValue(BackgroundProperty);
    }

    private static void SetToggle(Button button, string name, bool on, string extra = "")
    {
        SetCaption(button, $"{name}: {(on ? "ON" : "OFF")}{extra}", on);
        // Aan is te zien aan het pictogram en de rand. Een volle kleur is voor knoppen die nu iets van je vragen.
        button.SetResourceReference(StyleProperty, "DefaultButtonStyle");
        if (on) button.SetResourceReference(BorderBrushProperty, "AccentFillColorDefaultBrush"); else button.ClearValue(BorderBrushProperty);
    }

    private static void SetCaption(Button button, string text, bool on = false)
    {
        if (System.Windows.Automation.AutomationProperties.GetName(button) == text) return;
        System.Windows.Automation.AutomationProperties.SetName(button, text);
        var icon = new TextBlock { Text = (string)button.Tag, FontSize = 14, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        if (on) icon.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
        button.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } } };
    }
}

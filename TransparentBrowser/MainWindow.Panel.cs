using Microsoft.Web.WebView2.Core;
using System.Net;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace TransparentBrowser;

// Basic en Pro, het paneel met Claude, headers, DNS en verkeer, en de uitleg boven de pagina.
public partial class MainWindow
{
    private void ShowMode()
    {
        System.Windows.Automation.AutomationProperties.SetName(StrictModeButton, $"Pro: {(_strictMode ? "AAN" : "UIT")}");
        ProKnob.HorizontalAlignment = _strictMode ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        ProTrack.SetResourceReference(Border.BackgroundProperty, _strictMode ? "AccentFillColorDefaultBrush" : "ControlStrongFillColorDisabledBrush");
        ProKnob.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, _strictMode ? "TextOnAccentFillColorPrimaryBrush" : "TextFillColorPrimaryBrush");
        BasicText.SetResourceReference(TextBlock.ForegroundProperty, _strictMode ? "TextFillColorSecondaryBrush" : "TextFillColorPrimaryBrush");
        ProText.SetResourceReference(TextBlock.ForegroundProperty, _strictMode ? "AccentTextFillColorPrimaryBrush" : "TextFillColorSecondaryBrush");
        if (_strictMode) StrictModeButton.SetResourceReference(BorderBrushProperty, "AccentFillColorDefaultBrush");
        else StrictModeButton.ClearValue(BorderBrushProperty);
    }

    // ---- Onderdelen van het paneel ----

    private (RadioButton Tab, FrameworkElement Pane)[] Panes => [(ClaudeTab, ClaudePane), (HeadersTab, HeadersPane), (DnsTab, DnsPane), (TrafficTab, TrafficPane)];

    private void PanelTab_Checked(object sender, RoutedEventArgs e)
    {
        var name = (string)((RadioButton)sender).Tag;
        if (_settings.PanelTab != name)
        {
            _settings.PanelTab = name;
            _settings.Save();
        }
        ShowPanel();
    }

    /// <summary>Toont het gekozen onderdeel voor de zichtbare pagina.</summary>
    private void ShowPanel()
    {
        if (!_strictMode) return;
        FollowTrafficSite();
        var (chosen, pane) = Panes.FirstOrDefault(p => (string)p.Tab.Tag == _settings.PanelTab, Panes[^1]);
        if (chosen.IsChecked != true) { chosen.IsChecked = true; return; } // Komt via PanelTab_Checked hier terug.
        foreach (var other in Panes) other.Pane.Visibility = other.Pane == pane ? Visibility.Visible : Visibility.Collapsed;
        if (pane == HeadersPane) ShowHeaders();
        else if (pane == DnsPane) ShowDns();
        else if (pane == ClaudePane && _panelTab is { Ready: null } waiting && _environment is not null) _ = LoadPanelChatAsync(waiting); // Na een herstart van de motor.
    }

    /// <summary>De pagina in het zichtbare tabblad, als dat een gewone website is.</summary>
    private CoreWebView2? VisiblePage => _tab?.Core is { } core && IsWebUri(core.Source) && !StartPage.Is(core.Source) ? core : null;

    private static string HostOfUrl(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : url;

    // ---- Headers ----

    private void OnAnswer(BrowserTab tab, CoreWebView2WebResourceResponseReceivedEventArgs args)
    {
        // Alleen het eerste antwoord op het adres van de pagina zelf.
        if (tab.IsClosed || tab.ForTool || tab.FirewallCode.Length > 0 || tab.Answer is not null || WithoutFragment(args.Request.Uri) != tab.MainNavigation || StartPage.Is(args.Request.Uri)) return;
        tab.Answer = new SiteAnswer(args.Request.Uri, args.Response.StatusCode, args.Response.ReasonPhrase ?? "", args.Response.Headers.ToList());
        if (tab == _tab) { ShowPanel(); ShowDocBar(); }
    }

    private void OnSecurity(BrowserTab tab, string url, JsonElement response)
    {
        if (tab.Security.Length > 0 || WithoutFragment(url) != tab.MainNavigation || !response.TryGetProperty("securityDetails", out var d)) return;
        string Text(string name) => d.TryGetProperty(name, out var v) ? v.ToString() : "";
        var until = d.TryGetProperty("validTo", out var to) && to.TryGetDouble(out double seconds) ? DateTimeOffset.FromUnixTimeSeconds((long)seconds).ToLocalTime().ToString("dd/MM/yyyy") : "";
        tab.Security = $"{(Text("protocol") == "QUIC" ? "HTTP/3 (QUIC met TLS 1.3)" : Text("protocol"))}, versleuteld met {Text("cipher")}. Certificaat van {Text("issuer")}{(until.Length > 0 ? $", geldig tot {until}" : "")}.";
        if (tab == _tab) ShowPanel();
    }

    private void ShowHeaders()
    {
        HeaderChecks.Children.Clear();
        HeaderText.Text = "";
        HeaderText.Visibility = Visibility.Collapsed;
        if (VisiblePage is null) { HeadersTitle.Text = "Open een website om te zien wat de server antwoordt."; return; }
        if (_tab!.Answer is not { } answer) { HeadersTitle.Text = "Van deze pagina is het antwoord niet gezien, bijvoorbeeld omdat ze uit het geheugen kwam. Vernieuw de pagina."; return; }
        HeadersTitle.Inlines.Clear();
        HeadersTitle.Inlines.Add(new Bold(new Run(HostOfUrl(answer.Url))));
        HeadersTitle.Inlines.Add(new Run(_tab.Security.Length > 0 ? $"\n{_tab.Security}" : ""));
        foreach (var check in HeaderAdvice.Check(answer)) HeaderChecks.Children.Add(CheckLine(check));
        HeaderChecks.Children.Add(new TextBlock
        {
            Text = "Een ontbrekende regel betekent niet dat de site onveilig is; de site laat dan een extra bescherming liggen.", TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 0)
        });
        HeaderText.Text = HeaderAdvice.Text(answer);
        HeaderText.Visibility = Visibility.Visible;
    }

    private static FrameworkElement CheckLine(HeaderCheck check)
    {
        var (glyph, color, word) = check.State switch
        {
            HeaderState.Good => ("\uE73E", "SystemFillColorSuccessBrush", "in orde"),
            HeaderState.Bad => ("\uE711", "SystemFillColorCriticalBrush", "niet in orde"),
            _ => ("\uE946", "SystemFillColorCautionBrush", "let op")
        };
        var icon = new TextBlock { Text = glyph, FontSize = 14, Margin = new Thickness(0, 3, 10, 0), VerticalAlignment = VerticalAlignment.Top };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        icon.SetResourceReference(TextBlock.ForegroundProperty, color);
        System.Windows.Automation.AutomationProperties.SetName(icon, word);
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Inlines = { new Bold(new Run(check.Name)), new Run("  " + check.Text) } };
        var line = new DockPanel { Margin = new Thickness(0, 0, 0, 7), Children = { icon, text } };
        DockPanel.SetDock(icon, System.Windows.Controls.Dock.Left);
        return line;
    }

    // ---- DNS ----

    private string _dnsHost = "";

    private async void ShowDns()
    {
        if (VisiblePage is not { } core || !Uri.TryCreate(core.Source, UriKind.Absolute, out var uri)) { (_dnsHost, DnsTitle.Text, DnsText.Text) = ("", "Open een website om de DNS-gegevens te zien.", ""); return; }
        var host = uri.IdnHost.ToLowerInvariant();
        if (_settings.VpnEnabled)
        {
            // Een eigen vraag zou buiten de tunnel om gaan en verraden wat je bezoekt.
            (_dnsHost, DnsTitle.Text, DnsText.Text) = ("", $"{host}: met de VPN aan zoekt de VPN de adressen op. FreeW3 vraagt hier niets, want dat zou buiten de VPN om gaan.", "");
            return;
        }
        if (host == _dnsHost) return;
        _dnsHost = host;
        DnsText.Text = "";
        if (uri.HostNameType != UriHostNameType.Dns || !host.Contains('.')) { DnsTitle.Text = $"{host} is een adres op je eigen pc of netwerk; daar komt geen DNS aan te pas."; return; }
        DnsTitle.Text = $"{host} opzoeken…";
        try
        {
            var server = DnsQuery.SystemServers().FirstOrDefault() ?? throw new InvalidOperationException("Windows gebruikt nu geen DNS-server.");
            var domain = Domains.Registrable(host);
            (string Title, string Name, string Type)[] questions =
            [
                ("IPv4-adressen", host, "A"), ("IPv6-adressen", host, "AAAA"), ($"Naamservers van {domain}", domain, "NS"),
                ($"Mailservers van {domain}", domain, "MX"), ("Wie certificaten mag uitgeven", domain, "CAA")
            ];
            var answers = await Task.WhenAll(questions.Select(async q =>
            {
                try { return await DnsQuery.AskAsync(server, q.Name, q.Type, TimeSpan.FromSeconds(4), default); }
                catch (Exception ex) when (ex is OperationCanceledException or System.Net.Sockets.SocketException or System.IO.IOException or FormatException) { return new DnsAnswer("geen antwoord", false, []); }
            }));
            if (_dnsHost != host) return; // Je was al verder.
            DnsTitle.Text = $"{host}, gevraagd aan {server}{(answers[0].Verified ? ". Het antwoord is ondertekend en gecontroleerd (DNSSEC)." : ".")}";
            DnsText.Text = string.Join("\n\n", questions.Zip(answers, (q, a) => $"{q.Title}\n" + (a.Records.Count == 0 ? $"  {(a.Status == "geen antwoord" ? a.Status : "geen")}"
                : string.Join('\n', a.Records.Select(r => $"  {(r.Type == "CNAME" ? "verwijst naar " : "")}{r.Data}{Place(r)}")))));
        }
        catch (Exception ex) when (_dnsHost == host) { (_dnsHost, DnsTitle.Text) = ("", $"Opzoeken lukte niet: {ex.Message}"); }

        string Place(DnsRecord record) => record.Type is "A" or "AAAA" && IPAddress.TryParse(record.Data, out var ip) && _loadedPlaces?.Describe(ip) is { Length: > 0 } place ? $"   {place}" : "";
    }

    // ---- Claude in het paneel ----

    private BrowserTab? _panelTab;

    private async void OpenClaude_Click(object sender, RoutedEventArgs e) => await OpenPanelChatAsync(fresh: false);

    /// <param name="fresh">Begin een nieuwe chat; de vorige blijft bij Claude bewaard.</param>
    private async Task<BrowserTab?> OpenPanelChatAsync(bool fresh)
    {
        if (_environment is null)
        {
            StatusText.Text = "De browsermotor draait nu niet. Controleer de VPN of klik op 'Update'.";
            return null;
        }
        if (_settings.PanelTab != "claude") ClaudeTab.IsChecked = true;
        else ShowPanel();
        _trafficWindow?.Activate();
        bool isNew = _panelTab is null;
        var tab = _panelTab ??= new BrowserTab(ClaudeChat.Url) { ForClaude = true, Title = "Claude" };
        if (!await LoadPanelChatAsync(tab)) return null;
        if (fresh && !isNew && tab.Core is { } core)
        {
            // Wachten tot de nieuwe pagina er staat, anders komt de vraag nog in de oude.
            var loaded = new TaskCompletionSource();
            void Done(object? s, CoreWebView2NavigationCompletedEventArgs a) => loaded.TrySetResult();
            core.NavigationCompleted += Done;
            core.Navigate(ClaudeChat.Url);
            await Task.WhenAny(loaded.Task, Task.Delay(TimeSpan.FromSeconds(20)));
            if (tab.IsClosed) return null;
            core.NavigationCompleted -= Done;
        }
        return tab;
    }

    private async Task<bool> LoadPanelChatAsync(BrowserTab tab)
    {
        ClaudeIntro.Visibility = Visibility.Collapsed;
        try
        {
            await (tab.Ready ??= CreateViewAsync(tab));
            return !tab.IsClosed;
        }
        catch (Exception ex)
        {
            ClaudeIntro.Visibility = Visibility.Visible;
            StatusText.Text = $"Claude openen lukte niet: {ex.Message}";
            return false;
        }
    }

    private async void AskPage_Click(object sender, RoutedEventArgs e)
    {
        var kind = (string)((FrameworkElement)sender).Tag;
        if (VisiblePage is not { } core || _tab is not { } tab) { StatusText.Text = "Open eerst een website; daarna kan Claude er iets over zeggen."; return; }
        try
        {
            string content;
            if (kind == "veiligheid")
            {
                if (tab.Answer is not { } answer) { StatusText.Text = "Vernieuw de pagina eerst; het antwoord van de server is nog niet gezien."; return; }
                content = HeaderAdvice.Summary(answer, tab.Security);
            }
            else content = JsonSerializer.Deserialize<string>(await core.ExecuteScriptAsync(ClaudeChat.ReadScript(kind))) ?? "";
            if (content.Length == 0) { StatusText.Text = "Op deze pagina staat geen leesbare tekst."; return; }
            FillClaude(ClaudeChat.BuildPageText(kind, core.Source, core.DocumentTitle, content), null);
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException or System.Runtime.InteropServices.COMException) { StatusText.Text = $"De pagina kon niet gelezen worden: {ex.Message}"; }
    }

    // ---- ICT-basics boven de pagina ----

    private int _lesson = -1;
    private string _lessonHost = "";
    private Lesson? _shownLesson;

    /// <summary>Elke andere site brengt het volgende onderwerp.</summary>
    private void NextLesson()
    {
        if (VisiblePage is { } core && HostOfUrl(core.Source) is var host && host != _lessonHost) (_lessonHost, _lesson) = (host, _lesson + 1);
        ShowBasics();
    }

    private async void ShowBasics()
    {
        if (!_settings.IctBasics || _tab?.FirewallCode.Length > 0 || VisiblePage is not { } core || !Uri.TryCreate(core.Source, UriKind.Absolute, out var uri))
        {
            BasicsBar.Visibility = Visibility.Collapsed;
            return;
        }
        if (_lesson < 0) (_lesson, _lessonHost) = (0, uri.Host);
        var tab = _tab!;
        var facts = new SiteFacts(uri.Host, uri.Scheme == "https", 0, tab.Blocked, AdBlockActive(core),
            _settings.BlockThirdPartyCookies && !_settings.ThirdPartySites.Contains(Domains.Registrable(uri.IdnHost.ToLowerInvariant())), _settings.VpnEnabled);
        var lesson = _shownLesson = IctBasics.For(facts, _lesson);
        if (lesson.Id == "cookies")
        {
            try { facts = facts with { Cookies = (await core.CookieManager.GetCookiesAsync(core.Source)).Count }; }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { return; }
            if (tab != _tab || lesson != _shownLesson) return;
        }
        bool unsafeSite = lesson == IctBasics.Unsafe;
        BasicsText.Inlines.Clear();
        BasicsText.Inlines.Add(new Bold(new Run($"ICT-BASICS: {lesson.Title}")));
        BasicsText.Inlines.Add(new Run($" — {lesson.Text(facts)}"));
        System.Windows.Automation.AutomationProperties.SetName(BasicsText, $"ICT-BASICS: {lesson.Title} — {lesson.Text(facts)}");
        BasicsIcon.Text = unsafeSite ? "\uE7BA" : lesson.Id == "https" ? "\uE72E" : "\uE946";
        BasicsIcon.SetResourceReference(TextBlock.ForegroundProperty, unsafeSite ? "SystemFillColorCautionBrush" : "AccentTextFillColorPrimaryBrush");
        BasicsNextButton.Visibility = unsafeSite ? Visibility.Collapsed : Visibility.Visible;
        BasicsBar.Visibility = Visibility.Visible;
    }

    private void BasicsNext_Click(object sender, RoutedEventArgs e)
    {
        _lesson++;
        ShowBasics();
    }

    private void BasicsClose_Click(object sender, RoutedEventArgs e)
    {
        _settings.IctBasics = false;
        _settings.Save();
        ShowBasics();
        StatusText.Text = "ICT-basics is verborgen. Terugzetten kan bij Instellingen.";
    }

    private async void BasicsMore_Click(object sender, RoutedEventArgs e) => await OpenTabAsync($"{StartPage.Basics}#{_shownLesson?.Id}");

    private async void About_Click(object sender, RoutedEventArgs e) => await OpenTabAsync(StartPage.About);
}

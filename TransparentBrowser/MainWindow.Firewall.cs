using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace TransparentBrowser;

// De firewall: de schuif naast de knoppen, weigeren van verzoeken en het tabblad met regels.
public partial class MainWindow
{
    private readonly List<FirewallHit> _firewallHits = [];
    private readonly DispatcherTimer _firewallTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };

    private void StartFirewall()
    {
        FirewallSlider.Value = (int)_settings.Firewall;
        FirewallSlider.ValueChanged += (_, e) =>
        {
            // Wie van Normaal naar Slot schuift, passeert Streng; pas als je stilhoudt gaat de stand in.
            FirewallText.Text = Firewall.Name((FirewallMode)(int)Math.Round(e.NewValue));
            _firewallTimer.Stop();
            _firewallTimer.Start();
        };
        _firewallTimer.Tick += (_, _) =>
        {
            _firewallTimer.Stop();
            var mode = (FirewallMode)(int)Math.Round(FirewallSlider.Value);
            if (mode == _settings.Firewall && _settings.FirewallCustom is null) { ShowFirewall(); return; }
            (_settings.Firewall, _settings.FirewallCustom) = (mode, null);
            FirewallChanged();
            StatusText.Text = Firewall.Describe(mode);
        };
        ShowFirewall();
    }

    private void ShowFirewall()
    {
        int count = _tab?.Refused ?? 0;
        FirewallText.Text = Firewall.Name(_settings) + (count > 0 ? $" ({count})" : "");
        System.Windows.Automation.AutomationProperties.SetName(FirewallButton, $"Firewall: {FirewallText.Text}");
        FirewallArea.ToolTip = Firewall.Describe(_settings);
        if (!_firewallTimer.IsEnabled && (int)FirewallSlider.Value != (int)_settings.Firewall) { FirewallSlider.Value = (int)_settings.Firewall; _firewallTimer.Stop(); FirewallText.Text = Firewall.Name(_settings); } // Gewijzigd in het tabblad.
    }

    /// <summary>Slaat op en laadt de zichtbare pagina's opnieuw met de nieuwe regels.</summary>
    private void FirewallChanged()
    {
        _settings.Save();
        foreach (var tab in _floats.Select(f => f.Tab).Prepend(_tab)) if (tab?.Core is { } core && IsWebUri(core.Source) && !StartPage.Is(core.Source)) core.Reload();
        ShowFirewall();
        RefreshFirewall();
    }

    private void RefreshFirewall()
    {
        foreach (var page in AllTabs.Select(t => t.Inner).OfType<FirewallPage>()) if (page.IsVisible) page.ShowList();
    }

    private async void Firewall_Click(object sender, RoutedEventArgs e)
    {
        if (AllTabs.FirstOrDefault(t => t.Inner is FirewallPage) is { } open) await ShowTabAsync(open);
        else await OpenInnerAsync(new FirewallPage(_settings, _firewallHits, FirewallChanged), "Firewall");
    }

    private FirewallReason FirewallCheck(BrowserTab tab, CoreWebView2 core, Uri uri, RequestType type, bool main)
    {
        if (tab.ForTool) return FirewallReason.None; // Een hulpmiddel dat je zelf startte.
        var reason = Firewall.Decide(_settings, core.Source, uri, type, main);
        // Claude openen is je eigen keuze, los van je lijst; je thuisnetwerk blijft ook voor claude.ai dicht.
        return (tab == _panelTab || tab.ForClaude) && reason is not (FirewallReason.HomeNetwork or FirewallReason.Rule) ? FirewallReason.None : reason;
    }

    /// <returns>true als het verzoek geweigerd is.</returns>
    private bool FirewallBlocks(BrowserTab tab, CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e, Uri uri, string method, string shownUrl, string detail)
    {
        bool main = e.ResourceContext == CoreWebView2WebResourceContext.Document && WithoutFragment(e.Request.Uri) == tab.MainNavigation;
        // Extensies kiest de gebruiker zelf; hun eigen verzoeken horen niet bij de pagina.
        if (!main && e.Request.Headers.Contains("Origin") && e.Request.Headers.GetHeader("Origin").StartsWith("chrome-extension://", StringComparison.Ordinal)) return false;
        var reason = FirewallCheck(tab, core, uri, TypeOf(e), main);
        if (reason == FirewallReason.None) return false;
        if (main && reason is FirewallReason.NotListed or FirewallReason.Insecure)
        {
            if (main) (tab.FirewallCode, tab.FirewallReason) = (RandomNumberGenerator.GetHexString(32), reason);
        }
        if (main)
            e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(Firewall.BlockPage(e.Request.Uri, reason, tab.FirewallCode))), 403, "Blocked by FreeW3 firewall", Firewall.BlockHeaders(tab.FirewallCode));
        else Block(core, e, "Blocked by FreeW3 firewall");
        AddTraffic($"FIREWALL {method,-7} {shownUrl}", $"{detail}, geweigerd: {Firewall.Explain(reason)}", _strictMode ? ReadHeaders(e.Request) : "");
        CountRefused(tab, main || !Uri.TryCreate(core.Source, UriKind.Absolute, out var page) ? "" : Firewall.TargetOf(page.IdnHost), Firewall.TargetOf(uri.IdnHost), reason, main ? "pagina" : KindName(TypeOf(e)));
        return true;
    }

    private static string KindName(RequestType type) => type switch
    {
        RequestType.Script => "script", RequestType.Subdocument => "ingebed kader", RequestType.Xhr => "gegevens", RequestType.WebSocket => "open verbinding", RequestType.Ping => "ping",
        RequestType.Image => "beeld", RequestType.Stylesheet => "opmaak", RequestType.Font => "lettertype", RequestType.Media => "video of geluid", _ => "ander"
    };

    private void CountRefused(BrowserTab tab, string site, string target, FirewallReason reason, string kind)
    {
        var hit = _firewallHits.FirstOrDefault(h => h.Site == site && h.Target == target && h.Reason == reason);
        if (hit is null)
        {
            if (_firewallHits.Count >= 1000) _firewallHits.Remove(_firewallHits.MinBy(h => h.Last)!);
            _firewallHits.Add(hit = new FirewallHit(site, target, reason));
        }
        hit.Kinds.Add(kind);
        (hit.Count, hit.Last) = (hit.Count + 1, DateTime.Now);
        tab.Refused++;
        if (tab == _tab) ShowFirewall();
    }

    /// <summary>Een doorverwijzing komt niet als nieuw verzoek langs. Zelf openen doet dat wel, en dan verschijnt de uitleg.</summary>
    private bool RefusesRedirect(BrowserTab tab, CoreWebView2 core, CoreWebView2NavigationStartingEventArgs args)
    {
        if (!args.IsRedirected || !Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri) || !IsWebUri(args.Uri) || FirewallCheck(tab, core, uri, RequestType.Document, true) == FirewallReason.None) return false;
        args.Cancel = true;
        tab.RefusedRedirect = args.Uri;
        return true;
    }

    // WebSockets komen niet langs WebResourceRequested en ook de motor kan ze niet weigeren. Dit script doet het in de pagina en haar kaders.
    private const string SocketScript = """
        (() => {
            const echt = window.WebSocket, vrij = $VRIJ$;
            if (!echt) return;
            const thuis = h => /^(localhost|127\.|10\.|192\.168\.|169\.254\.|0\.|172\.(1[6-9]|2\d|3[01])\.|100\.(6[4-9]|[7-9]\d|1[01]\d|12[0-7])\.|\[(::1?\]|::ffff:|f[cd]|fe[89ab]))/i.test(h)
                || /(^|\.)(localhost|local|lan|home|internal|fritz\.box|home\.arpa)$/i.test(h) || !h.includes('.') && !h.startsWith('[');
            let hier = location.hostname;
            try { hier = hier || new URL(document.baseURI).hostname || parent.location.hostname; } catch { }
            if (hier && thuis(hier) || vrij.some(s => s === '*' || hier === s || hier.endsWith('.' + s))) return;
            const bewaakt = new Proxy(echt, { construct(doel, args, nieuw) {
                let naar = '';
                try { naar = new URL(args[0], document.baseURI).hostname; } catch { }
                if (naar && thuis(naar)) throw new DOMException('FreeW3: de firewall weigert een verbinding met je thuisnetwerk.', 'SecurityError');
                return Reflect.construct(doel, args, nieuw === bewaakt ? doel : nieuw);
            } });
            echt.prototype.constructor = bewaakt;
            window.WebSocket = bewaakt;
        })();
        """;

    // Sites zien dan een browser zonder wachtwoordsleutels en vragen een gewoon wachtwoord.
    private const string NoPasskeys = """
        (() => {
            const kast = window.CredentialsContainer && CredentialsContainer.prototype;
            for (const wat of ['get', 'create']) if (kast && kast[wat]) {
                const echt = kast[wat];
                kast[wat] = function (vraag) { return vraag && vraag.publicKey ? Promise.reject(new DOMException('FreeW3: wachtwoordsleutels staan uit.', 'NotAllowedError')) : echt.apply(this, arguments); };
            }
            delete window.PublicKeyCredential;
        })();
        """;

    /// <summary>Weigert open verbindingen naar het thuisnetwerk, behalve als de pagina daar zelf staat of een regel het toelaat.</summary>
    private async Task GuardSocketsAsync(BrowserTab tab, CoreWebView2 core)
    {
        if (tab.ForTool) return;
        // Alleen regels zonder soort of poort; dit script kent die niet en is dan liever te streng.
        string[] free = !Firewall.PartsOf(_settings).HasFlag(FirewallParts.Home) ? [Firewall.Everywhere]
            : _settings.AllFirewallRules.Where(r => r is { Allow: true, Port: 0, Kinds: FirewallParts.None } && r.Target != Firewall.Everywhere && Firewall.IsLocal(r.Target)).Select(r => r.Site).Distinct().ToArray();
        var script = SocketScript.Replace("$VRIJ$", JsonSerializer.Serialize(free)) + (_settings.Edge.Passkeys ? "" : NoPasskeys);
        if (tab.SocketScript == script) return;
        tab.SocketScript = script;
        try
        {
            if (tab.SocketScriptId is { } old) core.RemoveScriptToExecuteOnDocumentCreated(old);
            tab.SocketScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { } // Het tabblad is al dicht.
    }

    /// <summary>De knop op de uitlegpagina. Alleen die pagina kent de code; een website kan zichzelf dus niet toelaten.</summary>
    private void OnFirewallMessage(BrowserTab tab, CoreWebView2 core, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (tab.FirewallCode.Length == 0 || args.WebMessageAsJson.Length > 200) return;
        try
        {
            using var json = JsonDocument.Parse(args.WebMessageAsJson);
            if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("firewall", out var code) || code.GetString() != tab.FirewallCode) return;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return; }
        if (!Uri.TryCreate(tab.MainNavigation, UriKind.Absolute, out var uri)) return;
        var target = Firewall.TargetOf(uri.IdnHost);
        _settings.TrustSite(target, tab.FirewallReason);
        _settings.Save();
        _firewallHits.RemoveAll(h => h.Site.Length == 0 && h.Target == target);
        RefreshFirewall();
        var url = tab.MainNavigation;
        Dispatcher.InvokeAsync(() => { if (!tab.IsClosed) core.Navigate(url); });
    }

    // ---- Regel maken vanuit het verkeer ----

    private void TrafficMenu_Opened(object sender, RoutedEventArgs e)
    {
        bool one = TrafficList.SelectedItem is TrafficEntry { Host.Length: > 0, Page.Length: > 0, Kind: not "Own" };
        foreach (var item in ((ContextMenu)sender).Items.OfType<MenuItem>()) item.IsEnabled = one;
        if (one && TrafficList.SelectedItem is TrafficEntry entry)
        {
            string target = Firewall.TargetOf(entry.Host), site = Firewall.TargetOf(entry.Page);
            (DenyHereItem.Header, DenyAllItem.Header, AllowHereItem.Header) = ($"{target} weigeren op {site}", $"{target} overal weigeren", $"{target} toestaan op {site}");
        }
    }

    private void TrafficRule_Click(object sender, RoutedEventArgs e)
    {
        if (TrafficList.SelectedItem is not TrafficEntry entry) return;
        _settings.SetFirewallRule(sender == DenyAllItem ? Firewall.Everywhere : Firewall.TargetOf(entry.Page), Firewall.TargetOf(entry.Host), sender == AllowHereItem);
        FirewallChanged();
        StatusText.Text = $"Firewallregel toegevoegd. {_settings.FirewallRules[^1]}.";
    }
}

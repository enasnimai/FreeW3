using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace TransparentBrowser;

// De firewall: de schuif, weigeren van verzoeken en het tabblad met regels.
public partial class MainWindow
{
    private readonly List<FirewallHit> _firewallHits = [];
    private readonly DispatcherTimer _firewallTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };

    /// <summary>De schuif kan op twee plaatsen staan: in de Toolbox en op de balk.</summary>
    private sealed record FirewallView(Border Area, Button Button, TextBlock Text, Slider Slider);
    private readonly List<FirewallView> _firewallViews = [];
    private bool _showingFirewall;

    private void StartFirewall()
    {
        _firewallTimer.Tick += (_, _) =>
        {
            _firewallTimer.Stop();
            var mode = _firewallWish;
            if (mode == _settings.Firewall && _settings.FirewallCustom is null) { ShowFirewall(); return; }
            (_settings.Firewall, _settings.FirewallCustom) = (mode, null);
            FirewallChanged();
            StatusText.Text = Firewall.Describe(mode);
        };
    }

    private FirewallMode _firewallWish;

    private FirewallView MakeFirewallView()
    {
        var icon = new TextBlock { Text = "\uEA18", FontSize = 14, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        var text = new TextBlock { MinWidth = 54, VerticalAlignment = VerticalAlignment.Center };
        var button = new Button
        {
            Height = 26, Padding = new Thickness(6, 0, 6, 0), BorderThickness = new Thickness(0), Background = System.Windows.Media.Brushes.Transparent,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, new TextBlock { Text = "Firewall:", Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center }, text } }
        };
        var slider = new Slider
        {
            Width = 92, Minimum = 0, Maximum = 2, TickFrequency = 1, SmallChange = 1, LargeChange = 1, IsSnapToTickEnabled = true, IsMoveToPointEnabled = true,
            VerticalAlignment = VerticalAlignment.Center, Value = (int)_settings.Firewall
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(button, "FirewallButton");
        System.Windows.Automation.AutomationProperties.SetAutomationId(slider, "FirewallSlider");
        System.Windows.Automation.AutomationProperties.SetName(slider, "Firewall level: Normal, Strict or Lockdown");
        var area = new Border
        {
            Height = 32, Padding = new Thickness(4, 0, 10, 0), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { button, slider } }
        };
        area.SetResourceReference(Border.BorderBrushProperty, "ControlStrokeColorDefaultBrush");
        area.SetResourceReference(Border.BackgroundProperty, "ControlFillColorDefaultBrush");
        slider.ValueChanged += (_, e) =>
        {
            if (_showingFirewall) return;
            // Wie van Normaal naar Slot schuift, passeert Streng; pas als je stilhoudt gaat de stand in.
            _firewallWish = (FirewallMode)(int)Math.Round(e.NewValue);
            text.Text = Firewall.Name(_firewallWish);
            _firewallTimer.Stop();
            _firewallTimer.Start();
        };
        return new FirewallView(area, button, text, slider);
    }

    private void ShowFirewall()
    {
        int count = _tab?.Refused ?? 0;
        _showingFirewall = true;
        try
        {
            foreach (var view in _firewallViews)
            {
                if (!_firewallTimer.IsEnabled) (view.Slider.Value, view.Text.Text) = ((int)_settings.Firewall, Firewall.Name(_settings) + (count > 0 ? $" ({count})" : ""));
                System.Windows.Automation.AutomationProperties.SetName(view.Button, $"Firewall: {view.Text.Text}");
                view.Area.ToolTip = Firewall.Describe(_settings);
            }
        }
        finally { _showingFirewall = false; }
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
        AddTraffic($"FIREWALL {method,-7} {shownUrl}", $"{detail}, denied: {Firewall.Explain(reason)}", _strictMode ? ReadHeaders(e.Request) : "");
        CountRefused(tab, main || !Uri.TryCreate(core.Source, UriKind.Absolute, out var page) ? "" : Firewall.TargetOf(page.IdnHost), Firewall.TargetOf(uri.IdnHost), reason, main ? "page" : KindName(TypeOf(e)));
        return true;
    }

    private static string KindName(RequestType type) => type switch
    {
        RequestType.Script => "script", RequestType.Subdocument => "embedded frame", RequestType.Xhr => "data", RequestType.WebSocket => "open connection", RequestType.Ping => "ping",
        RequestType.Image => "image", RequestType.Stylesheet => "styles", RequestType.Font => "font", RequestType.Media => "video or sound", _ => "other"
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
                if (naar && thuis(naar)) throw new DOMException('FreeW3: the firewall denies a connection to your home network.', 'SecurityError');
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
                kast[wat] = function (vraag) { return vraag && vraag.publicKey ? Promise.reject(new DOMException('FreeW3: passkeys are turned off.', 'NotAllowedError')) : echt.apply(this, arguments); };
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

    /// <summary>De knop op de uitlegpagina gaat naar een eigen adres. Alleen die pagina kent de code; een website kan zichzelf dus niet toelaten.</summary>
    private bool AllowsFromPage(BrowserTab tab, CoreWebView2 core, CoreWebView2NavigationStartingEventArgs args)
    {
        if (!args.Uri.StartsWith(StartPage.Allow, StringComparison.Ordinal)) return false;
        args.Cancel = true;
        if (tab.FirewallCode.Length > 0 && args.Uri == StartPage.Allow + tab.FirewallCode) AllowPage(tab, core);
        return true;
    }

    private void AllowPage(BrowserTab tab, CoreWebView2 core)
    {
        if (!Uri.TryCreate(tab.MainNavigation, UriKind.Absolute, out var uri)) return;
        var target = Firewall.TargetOf(uri.IdnHost);
        _settings.TrustSite(target, tab.FirewallReason);
        _settings.Save();
        _firewallHits.RemoveAll(h => h.Site.Length == 0 && h.Target == target);
        RefreshFirewall();
        var url = tab.MainNavigation;
        ChoseSite(url);
        Dispatcher.InvokeAsync(() => { if (!tab.IsClosed) core.Navigate(url); });
    }

    // ---- Regel maken vanuit het verkeer ----

    /// <summary>Het menu hangt af van de regel: een verzoek van een pagina, van de motor of van FreeW3 zelf.</summary>
    private void TrafficMenu_Opening(object sender, ContextMenuEventArgs e)
    {
        var menu = TrafficList.ContextMenu!;
        menu.Items.Clear();
        if (TrafficList.SelectedItem is not TrafficEntry entry) { e.Handled = true; return; }
        void Add(string id, string text, Action run)
        {
            var item = new MenuItem { Header = text.Replace("_", "__") }; // Een los streepje zou een sneltoets worden.
            System.Windows.Automation.AutomationProperties.SetAutomationId(item, "Traffic" + id);
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        var chosen = TrafficList.SelectedItems.Cast<TrafficEntry>().OrderBy(t => t.Time).ToList();
        if (chosen.Count > 1) { Add("Copy", $"Copy {chosen.Count} lines", () => CopyTraffic(string.Join(Environment.NewLine, chosen.Select(Whole)))); return; }
        var host = entry.Host;
        if (entry.Kind == "Engine")
        {
            bool denied = EngineServices.Denied(host, _settings.EngineRules);
            Add("Engine", $"{(denied ? "Allow" : "Block")} {host} for the engine", () =>
            {
                if (!EnginePage.Toggle(this, _settings, _gate, host)) return;
                foreach (var page in AllTabs.Select(t => t.Inner).OfType<EnginePage>()) page.Show();
                StatusText.Text = _gate is null ? $"Saved, but it has no effect now. {_gateState}" : $"{host} is now {(denied ? "allowed" : "blocked")} for the engine.";
            });
            Add("EnginePage", "Open Engine traffic", () => _ = ShowEngineTrafficAsync());
        }
        else if (host.Length > 0 && entry.Page.Length > 0 && entry.Kind != "Own")
        {
            string target = Firewall.TargetOf(host), site = Firewall.TargetOf(entry.Page);
            void Rule(string place, bool allow)
            {
                _settings.SetFirewallRule(place, target, allow);
                FirewallChanged();
                StatusText.Text = $"Firewall rule added. {_settings.FirewallRules[^1]}.";
            }
            Add("DenyHere", $"Deny {target} on {site}", () => Rule(site, false));
            Add("DenyAll", $"Deny {target} everywhere", () => Rule(Firewall.Everywhere, false));
            Add("AllowHere", $"Allow {target} on {site}", () => Rule(site, true));
        }
        if (host.Length > 0)
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            Add("Only", $"Show only {host}", () => TrafficSearch.Text = $"host:{host}");
            Add("Hide", $"Hide {host}", () => TrafficSearch.Text = $"{TrafficSearch.Text.Trim()} -host:{host}".Trim());
            if (NetTools.All.FirstOrDefault(t => t.Id == "whois") is { } whois) Add("Whois", $"Look up {host}", () => OpenTool(whois, new() { ["host"] = host.Trim('[', ']') }));
        }
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        if (host.Length > 0) Add("CopyAddress", "Copy address", () => CopyTraffic(entry.Link));
        Add("Copy", "Copy line", () => CopyTraffic(Whole(entry)));

        static string Whole(TrafficEntry t) => string.Join("   ", new[] { t.Line, t.Detail, t.Answer }.Where(x => x.Length > 0));
    }

    private void CopyTraffic(string text)
    {
        try { Clipboard.SetText(text); StatusText.Text = "Copied."; }
        catch (System.Runtime.InteropServices.COMException) { StatusText.Text = "The clipboard is in use by another program. Try again."; }
    }
}

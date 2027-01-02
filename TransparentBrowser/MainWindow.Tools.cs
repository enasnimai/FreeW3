using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using System.IO;
using System.Net;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TransparentBrowser;

// De Toolbox, de snelkoppelingen ernaast, en land en provider in het netwerkpaneel.
public partial class MainWindow
{
    private const string ToolFormat = "TransparentBrowser.Tool";
    private readonly Masker _masker = new();

    // ---- Menu en snelkoppelingen ----

    /// <summary>Alles wat in de Toolbox staat en op de balk kan.</summary>
    /// <param name="Pro">In Basic staat dit niet in het menu. Op de balk blijft het wel staan.</param>
    private sealed record BoxItem(string Id, string Group, string Name, string Icon, string Info, Action Open, bool Pro = false);

    private List<BoxItem>? _box;

    private List<BoxItem> Box => _box ??=
    [
        new("cookies", "Protect", "Cookies", "\uE8EC", "View, erase or protect cookies per site.", () => Cookies_Click(this, new()), true),
        new("firewall", "Protect", "Firewall", "\uEA18", "Rules for what sites may fetch.", () => Firewall_Click(this, new()), true),
        new("engine", "Protect", "Engine traffic", "\uE9D9", "Which servers the browser engine connects to by itself, and blocking them.", () => _ = ShowEngineTrafficAsync(), true),
        new("passwords", "Protect", "Passwords", "\uE8D7", "All passwords you saved in FreeW3.", () => _ = ShowPasswordsAsync()),
        new("adapter", "Network", "Network settings", "\uE839", "Windows network settings: IP address, DNS and MAC address.", () => Network_Click(this, new()), true),
        .. NetTools.All.Select(t => new BoxItem(t.Id, "Network", t.Name, t.Icon, t.Info, () => OpenTool(t), true)),
        new("ssh", "Apps", "SSH terminal", "\uE756", "Sign in to a server or device.", () => _ = ShowSshAsync()),
        new("torrents", "Apps", "Torrents", "\uE896", "Download torrents straight into FreeW3.", () => _ = ShowTorrentsAsync()),
        new("irc", "Apps", "IRC", "\uE8BD", "Chat on IRC.", () => _ = ShowIrcAsync()),
        new("tor", "Apps", "Tor Browser", "\uE774", "Starts the real Tor Browser.", () => _ = OpenInTorAsync(null)),
        new("translate", "Apps", "Translate page", "\uE8C1", "Translates the open page on this PC (Ctrl+Shift+Y).", ShowTranslateBar),
        new("ai", "FreeW3", "AI services", "\uE99A", "Choose which AI helps you: Claude, ChatGPT, Gemini, Copilot, Mistral, Grok, your own, or none.", () => _ = ShowAiAsync()),
        new("components", "FreeW3", "Components", "\uE74C", "ZetaOffice, VLC, Tor Browser and more: add, update or remove.", () => _ = OpenComponentsAsync()),
        new("open", "FreeW3", "Open file from PC", "\uE8E5", "Opens a file of this PC in FreeW3 (Ctrl+O).", AskOpenFile),
        new("help", "FreeW3", "Help and FAQ", "\uE897", "How everything works (F1).", () => _ = OpenTabAsync(StartPage.Help))
    ];

    /// <summary>Tor Browser staat er pas bij als je hem toegevoegd hebt.</summary>
    private bool Has(BoxItem item) => (item.Id != "tor" || Tor.Program is not null) && !(InVpnWindow && (item.Id is "passwords" or "adapter" or "ssh" or "torrents" or "tor" or "ai" or "components" || !VpnSafe(item.Id)));

    /// <summary>Ping, traceroute en zo gaan altijd rechtstreeks. De lektest vraagt ook je echte adres op, om te vergelijken. In een VPN-venster zou je dat niet verwachten, dus daar zijn ze er niet.</summary>
    private static bool VpnSafe(string id) => id != "leak" && NetTools.All.All(t => t.Id != id || t.Reach != Reach.Direct);

    /// <summary>Er is een onderdeel bij of weg.</summary>
    private void ComponentsChanged() { ShowDocBar(); ShowShortcuts(); }

    private void Tools_Click(object sender, RoutedEventArgs e)
    {
        if (ToolsPopup.IsOpen) { ToolsPopup.IsOpen = false; return; }
        ToolsPanel.Children.Clear();
        // Vier naast elkaar: zo past alles ook op een laag scherm zonder schuiven.
        int columns = SystemParameters.WorkArea.Width >= 980 ? 4 : 3;
        ToolsScroll.MaxHeight = Math.Max(200, SystemParameters.WorkArea.Height - 240);
        foreach (var group in Box.Where(i => Has(i) && (_strictMode || !i.Pro)).GroupBy(i => i.Group))
        {
            var head = new TextBlock { Text = group.Key, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, ToolsPanel.Children.Count == 0 ? 2 : 10, 0, 3) };
            head.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            System.Windows.Automation.AutomationProperties.SetHeadingLevel(head, System.Windows.Automation.AutomationHeadingLevel.Level2);
            ToolsPanel.Children.Add(head);
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = columns, Margin = new Thickness(0, 0, 10, 0) };
            foreach (var item in group) grid.Children.Add(BoxElement(item, inMenu: true));
            ToolsPanel.Children.Add(grid);
        }
        KeepFirewallViews();
        // Alleen als je net een regel van een AI kopieerde, staat er een knop bij.
        _advice = _strictMode ? LineOnClipboard() : "";
        AdviceButton.Visibility = _advice.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AdviceButton.Content = new TextBlock { Text = $"Open copied suggestion: {_advice.Trim('`', ' ')}", TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 680 };
        ToolsPopup.IsOpen = true;
    }

    /// <summary>Kopieerde je net een regel van een AI, dan staat ze al klaar.</summary>
    private string LineOnClipboard()
    {
        try
        {
            var text = Clipboard.ContainsText() ? Clipboard.GetText().Trim() : "";
            if (text.Length is 0 or > 1000 || !text.Contains('=')) return "";
            ToolAdvice.ParseLine(text, _masker);
            return text;
        }
        catch (Exception ex) when (ex is FormatException or System.Runtime.InteropServices.COMException) { return ""; }
    }

    private string _advice = "";

    private void Advice_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var (tool, inputs) = ToolAdvice.ParseLine(_advice, _masker);
            ToolsPopup.IsOpen = false;
            OpenTool(tool, inputs);
        }
        catch (FormatException ex) { StatusText.Text = ex.Message; }
    }

    /// <summary>Wat je zelf op de balk zet, blijft ook in Basic staan.</summary>
    private void ShowShortcuts()
    {
        foreach (var old in Shortcuts()) ButtonBar.Children.Remove(old);
        int at = ButtonBar.Children.IndexOf(ToolsButton) + 1;
        foreach (var item in _settings.ToolShortcuts.Select(id => Box.FirstOrDefault(t => t.Id == id && Has(t))).OfType<BoxItem>())
            ButtonBar.Children.Insert(at++, BoxElement(item, inMenu: false));
        KeepFirewallViews();
    }

    /// <summary>Vergeet schuiven die nergens meer staan.</summary>
    private void KeepFirewallViews()
    {
        _firewallViews.RemoveAll(v => !Shortcuts().Contains(v.Area) && !ToolsPanel.Children.OfType<Panel>().Any(p => p.Children.Contains(v.Area)));
        ShowFirewall();
    }

    private FrameworkElement BoxElement(BoxItem item, bool inMenu)
    {
        FirewallView? firewall = null;
        Button button;
        if (item.Id == "firewall")
        {
            _firewallViews.Add(firewall = MakeFirewallView());
            button = firewall.Button;
        }
        else
        {
            var icon = new TextBlock { Text = item.Icon, FontSize = 14, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            var name = new TextBlock { Text = inMenu ? item.Name : item.Name.Split(" (")[0], VerticalAlignment = VerticalAlignment.Center };
            button = new Button { ToolTip = item.Info, Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, name } } };
            if (inMenu) (button.HorizontalAlignment, button.HorizontalContentAlignment) = (HorizontalAlignment.Stretch, HorizontalAlignment.Left);
            System.Windows.Automation.AutomationProperties.SetName(button, item.Name);
            System.Windows.Automation.AutomationProperties.SetAutomationId(button, (inMenu ? "Tool_" : "Snel_") + item.Id);
        }
        FrameworkElement element = firewall is null ? button : firewall.Area;
        element.DataContext = item;
        element.Margin = inMenu ? new Thickness(2) : new Thickness(6, 0, 0, 6);
        if (inMenu) element.MinWidth = 222;
        button.Click += (_, _) => { ToolsPopup.IsOpen = false; item.Open(); };

        bool pinned = _settings.ToolShortcuts.Contains(item.Id);
        var pin = new MenuItem { Header = pinned ? "Remove from bar" : "Put on bar" };
        pin.Click += (_, _) => PlaceShortcut(item.Id, pinned ? null : _settings.ToolShortcuts.Count);
        element.ContextMenu = new ContextMenu { Items = { pin } };

        Point? pressed = null;
        button.PreviewMouseLeftButtonDown += (_, e) => pressed = e.GetPosition(button);
        button.PreviewMouseLeftButtonUp += (_, _) => pressed = null;
        button.PreviewMouseMove += (_, e) =>
        {
            if (pressed is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
            var moved = e.GetPosition(button) - start;
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            pressed = null;
            DragTool(button, item, inMenu);
        };
        return element;
    }

    private bool _dropped;

    private void DragTool(Button button, BoxItem tool, bool fromMenu)
    {
        bool cancelled = false;
        void Watch(object s, QueryContinueDragEventArgs e) => cancelled |= e.EscapePressed;
        button.QueryContinueDrag += Watch;
        _dropped = false;
        button.ReleaseMouseCapture();
        ToolsPopup.StaysOpen = true; // Anders sluit het menu zodra je begint te slepen.
        try { DragDrop.DoDragDrop(button, new DataObject(ToolFormat, tool.Id), DragDropEffects.Move); }
        finally
        {
            button.QueryContinueDrag -= Watch;
            ToolsPopup.StaysOpen = false;
            ToolsPopup.IsOpen = false;
            DropMark.Visibility = Visibility.Collapsed;
        }
        // Van de werkbalk af gesleept: weg ermee. Escape laat alles zoals het was.
        if (!fromMenu && !_dropped && !cancelled) PlaceShortcut(tool.Id, null);
    }

    private void ToolBar_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(ToolFormat)) return;
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
        // Een streepje toont waar de snelkoppeling komt.
        var shortcuts = Shortcuts();
        int index = DropIndex(e);
        var place = index > 0 ? shortcuts[index - 1].TranslatePoint(new Point(shortcuts[index - 1].ActualWidth + 2, 0), ButtonArea)
            : ToolsButton.TranslatePoint(new Point(ToolsButton.ActualWidth + 2, 0), ButtonArea);
        DropMark.Margin = new Thickness(place.X, place.Y, 0, 0);
        DropMark.Visibility = Visibility.Visible;
    }

    private void ToolBar_DragLeave(object sender, DragEventArgs e) => DropMark.Visibility = Visibility.Collapsed;

    private void ToolBar_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(ToolFormat) is not string id) return;
        e.Handled = true;
        _dropped = true;
        int index = DropIndex(e), current = _settings.ToolShortcuts.IndexOf(id);
        PlaceShortcut(id, current >= 0 && current < index ? index - 1 : index);
    }

    private List<FrameworkElement> Shortcuts() => ButtonBar.Children.OfType<FrameworkElement>().Where(b => b.DataContext is BoxItem).ToList();

    /// <summary>De plaats in de rij; de balk kan over meer regels lopen.</summary>
    private int DropIndex(DragEventArgs e)
    {
        var shortcuts = Shortcuts();
        for (int i = 0; i < shortcuts.Count; i++)
        {
            var p = e.GetPosition(shortcuts[i]);
            if (p.Y < -6 || p.Y <= shortcuts[i].ActualHeight + 6 && p.X < shortcuts[i].ActualWidth / 2) return i;
        }
        return shortcuts.Count;
    }

    private void PlaceShortcut(string id, int? index)
    {
        if (Box.All(t => t.Id != id)) return;
        _settings.ToolShortcuts.RemoveAll(s => s == id || Box.All(t => t.Id != s));
        if (index is { } i) _settings.ToolShortcuts.Insert(Math.Clamp(i, 0, _settings.ToolShortcuts.Count), id);
        _settings.Save();
        ShowShortcuts();
        ToolsPopup.IsOpen = false;
    }

    // ---- Een hulpmiddel openen ----

    /// <param name="inputs">Instellingen uit een regel van een AI: alleen invullen, nooit vanzelf starten.</param>
    private async void OpenTool(Tool tool, Dictionary<string, string>? inputs = null)
    {
        if (!VpnSafe(tool.Id) && OnlyMain(tool.Name)) return;
        if (AllTabs.FirstOrDefault(t => t.Page?.Tool == tool) is { } open)
        {
            if (inputs is not null) open.Page!.Fill(inputs);
            await ShowTabAsync(open);
            return;
        }
        var page = new ToolPage(tool, () => _settings.VpnEnabled && tool.Reach == Reach.Direct
            ? "The VPN is on, but only applies to browsing. This tool bypasses it and shows your real IP address to the other side." : null,
            SuggestInput, PrepareTool, AskAboutTool, RecordTool, inputs) { HelpAsked = () => _ = OpenTabAsync($"{StartPage.Help}#tool-{tool.Id}"), RowMenu = tool.Id == "lan" ? DeviceMenu : null, AsksAi = AiFor("tools") is not null };
        await OpenInnerAsync(page, tool.Name);
        page.StartIfReady(inputs is not null);
    }

    private string SuggestInput(string key, string otherwise) => key switch
    {
        "host" => (_tab?.Core ?? _tabs.TakeWhile(t => t != _tab).LastOrDefault(t => t.Core is not null)?.Core)?.Source is { } url && IsWebUri(url) && !StartPage.Is(url) && Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host.Trim('[', ']') : otherwise,
        "net" when otherwise.Length == 0 => NetTools.OwnNetwork(),
        "mac" => _settings.WakeAddress,
        "panel" => $"{_settings.ShowPlaces}",
        _ => otherwise
    };

    private ToolRun PrepareTool(Dictionary<string, string> inputs, CancellationToken stop, ToolPage page)
    {
        if (_settings.VpnEnabled && _route is null && page.Tool.Reach == Reach.Web)
            throw new IOException("The VPN is on but not connected. Nothing is sent.");
        page.StartedPrivate = _settings.PrivacyEnabled;
        if (inputs.TryGetValue("mac", out var mac) && mac.Trim() != _settings.WakeAddress) { _settings.WakeAddress = mac.Trim(); _settings.Save(); }
        if (inputs.TryGetValue("panel", out var panel) && panel != $"{_settings.ShowPlaces}")
        {
            _settings.ShowPlaces = panel == "True";
            _settings.Save();
            FollowPlaces();
        }
        return new ToolRun(inputs, _route, stop)
        {
            OnRow = page.AddRow, OnRemove = page.RemoveRow, OnStatus = page.Say, OnPoint = page.AddPoint, OnRequest = line => AddTraffic($"BROWSER  {line}"),
            Places = PlacesAsync, BrowserText = BrowserTextAsync, BrowserWebRtc = BrowserWebRtcAsync
        };
    }

    // ---- Lektest: kijken door de browser zelf ----

    /// <summary>Een onzichtbare pagina in dezelfde motor, met dezelfde VPN en privémodus als je tabbladen.</summary>
    private async Task<T> InBrowserAsync<T>(string url, Func<CoreWebView2, Task<T>> read, CancellationToken stop)
    {
        if (_environment is null) throw new IOException("The browser engine is not running now.");
        var tab = new BrowserTab(null) { ForTool = true };
        try
        {
            await (tab.Ready = CreateViewAsync(tab));
            tab.View!.Visibility = Visibility.Hidden;
            var core = tab.Core!;
            var loaded = new TaskCompletionSource<bool>();
            core.NavigationCompleted += (_, args) => loaded.TrySetResult(args.IsSuccess);
            core.Navigate(url);
            if (!await loaded.Task.WaitAsync(TimeSpan.FromSeconds(15), stop)) throw new IOException("The page did not load.");
            return await read(core);
        }
        finally
        {
            tab.IsClosed = true;
            if (tab.View is { } view)
            {
                BrowserHost.Children.Remove(view);
                view.Dispose();
            }
        }
    }

    private Task<string> BrowserTextAsync(string url, CancellationToken stop) => InBrowserAsync(url,
        async core => JsonSerializer.Deserialize<string>(await core.ExecuteScriptAsync("document.body.innerText")) ?? "", stop);

    private Task<string[]> BrowserWebRtcAsync(CancellationToken stop) => InBrowserAsync("https://api.ipify.org/", async core =>
    {
        // Welke adressen kan een site via WebRTC te weten komen?
        await core.ExecuteScriptAsync("""
            window.__ips = []; window.__klaar = false;
            (() => {
              const pc = new RTCPeerConnection({ iceServers: [{ urls: 'stun:stun.cloudflare.com:3478' }] });
              pc.createDataChannel('x');
              pc.onicecandidate = e => {
                if (!e.candidate) { window.__klaar = true; return; }
                const ip = e.candidate.candidate.split(' ')[4];
                if (ip && !ip.endsWith('.local') && !window.__ips.includes(ip)) window.__ips.push(ip);
              };
              pc.createOffer().then(o => pc.setLocalDescription(o));
            })();
            """);
        for (int i = 0; i < 16 && await core.ExecuteScriptAsync("window.__klaar") != "true"; i++) await Task.Delay(500, stop);
        return JsonSerializer.Deserialize<string[]>(await core.ExecuteScriptAsync("window.__ips")) ?? [];
    }, stop);

    // ---- Land en provider ----

    private static string PlacesFolder => Path.Combine(HomeFolder, "ip-gegevens");
    private Task<IpPlaces>? _places;
    private IpPlaces? _loadedPlaces;
    private readonly Dictionary<string, string> _placeOfHost = new();

    /// <summary>Haalt de lijst op als ze ontbreekt of ouder is dan een maand, en houdt ze daarna in het geheugen.</summary>
    private async Task<IpPlaces> PlacesAsync()
    {
        var task = _places ??= LoadPlacesAsync();
        try { return _loadedPlaces = await task; }
        catch { if (_places == task) _places = null; throw; }
    }

    private async Task<IpPlaces> LoadPlacesAsync()
    {
        if (IpPlaces.NeedsDownload(PlacesFolder) && !(_settings.VpnEnabled && _route is null))
        {
            try
            {
                using var http = VpnRoute.CreateHttpClient(_route);
                http.Timeout = TimeSpan.FromMinutes(5);
                await IpPlaces.DownloadAsync(PlacesFolder, http, line => AddTraffic($"BROWSER  {line}"), default);
            }
            catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or OperationCanceledException or IOException && IpPlaces.HasFiles(PlacesFolder))
            {
                AddTraffic($"LIST-ERROR IP data: {ex.Message}"); // Verder met de oude lijst.
            }
        }
        if (!IpPlaces.HasFiles(PlacesFolder)) throw new IOException("The list of countries and providers is not here yet and cannot be fetched now.");
        return await Task.Run(() => IpPlaces.Load(PlacesFolder));
    }

    private bool ShowsPlaces => _strictMode && _settings.ShowPlaces;

    /// <summary>Alleen in Pro Mode: vraagt de motor met welk IP-adres hij echt verbonden is.</summary>
    private async void FollowPlaces()
    {
        try
        {
            foreach (var core in Cores.ToList()) await FollowPlacesAsync(core);
            if (ShowsPlaces) await PlacesAsync();
        }
        catch (Exception ex) { AddTraffic($"LIST-ERROR IP data: {ex.Message}"); }
    }

    private async Task FollowPlacesAsync(CoreWebView2 core)
    {
        if (_strictMode) await core.CallDevToolsProtocolMethodAsync("Network.enable", """{"maxTotalBufferSize":0,"maxResourceBufferSize":0}""");
        else await core.CallDevToolsProtocolMethodAsync("Network.disable", "{}");
    }

    /// <summary>Vult een regel aan met het antwoord: toestand, soort, grootte en van welke server het kwam.</summary>
    private void OnResponse(BrowserTab tab, CoreWebView2DevToolsProtocolEventReceivedEventArgs args)
    {
        if (!_strictMode) return;
        using var json = JsonDocument.Parse(args.ParameterObjectAsJson);
        if (!json.RootElement.TryGetProperty("response", out var response) || response.GetProperty("url").GetString() is not { } url
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Host.Length == 0) return;
        if (json.RootElement.TryGetProperty("type", out var kind) && kind.GetString() == "Document") OnSecurity(tab, url, response);
        string Text(string name) => response.TryGetProperty(name, out var v) ? v.ToString() : "";
        bool cached = Text("fromDiskCache") == "True" || Text("fromServiceWorker") == "True";
        // Grootte is op dit moment nog niet volledig; de server meldt ze meestal zelf.
        var size = response.TryGetProperty("headers", out var headers) && headers.EnumerateObject().FirstOrDefault(h => h.Name.Equals("content-length", StringComparison.OrdinalIgnoreCase)) is { Value.ValueKind: JsonValueKind.String } h
            && long.TryParse(h.Value.GetString(), out long bytes) ? bytes < 1024 ? $"{bytes} B" : bytes < 1048576 ? $"{bytes / 1024.0:0.#} kB" : $"{bytes / 1048576.0:0.#} MB" : "";
        var answer = string.Join(" · ", new[] { $"{Text("status")} {Text("statusText")}".Trim(), Text("mimeType"), size, Text("protocol"), cached ? "from the cache" : "" }.Where(x => x.Length > 0));
        var shown = Redactor.Url(url);
        if (_traffic.FirstOrDefault(t => t.Answer.Length == 0 && t.Address == shown) is { } line) line.Answer = answer;

        if (!ShowsPlaces || cached || !response.TryGetProperty("remoteIPAddress", out var address)) return;
        var place = _route is not null ? "via the VPN"
            : IPAddress.TryParse((_gate?.Of(uri.IdnHost)?.Address is { Length: > 0 } real ? real : address.GetString())?.Trim('[', ']'), out var ip) ? $"{ip}  {_loadedPlaces?.Describe(ip)}".TrimEnd() : "";
        if (place.Length == 0 || _placeOfHost.GetValueOrDefault(uri.Host) == place) return;
        if (_placeOfHost.Count > 3000) _placeOfHost.Clear();
        _placeOfHost[uri.Host] = place;
        foreach (var entry in _traffic) if (entry.Host == uri.Host) entry.Place = place;
    }
}

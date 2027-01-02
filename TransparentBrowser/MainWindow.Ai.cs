using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

// De AI die jij koos: in het paneel of in een tabblad, via de website of via een koppeling.
public partial class MainWindow
{
    private static string AiFilePath => Path.Combine(DataFolder, "ai.dat");
    private AiBook? _ai;
    private AiBook Ai => _ai ??= new AiBook(AiFilePath);

    private BrowserTab? _panelTab;    // De website van een AI in het paneel.
    private AiChatPage? _panelChat;   // Of een gesprek via een koppeling.
    private BrowserTab? _toolChat;    // Vervolgvragen over hulpmiddelen gaan naar dezelfde chat.
    private AiChatPage? _toolTalk;
    private int _question;

    /// <returns>null: voor deze taak wil je geen AI.</returns>
    private AiTarget? AiFor(string task)
    {
        try { return AiChoice.Resolve(_settings, Ai, task); }
        catch (Exception ex) when (ConnectionsPage.Known(ex)) { Log.Warn(Log.Problem, $"The AI connections could not be read: {ex.GetType().Name}"); return new(null, null); }
    }

    // ---- Kiezen ----

    private AiActions AiHelp => _aiHelp ??= new(() => Ai, _settings, AiHttp, MayConnect, () => { _settings.Save(); AiChanged(); }, url => _ = OpenTabAsync(url), () => _ = ShowAiAsync());
    private AiActions? _aiHelp;

    /// <summary>Een AI in huis staat niet achter de VPN; alle andere wel.</summary>
    private HttpClient? AiHttp(AiLink link)
    {
        if (!link.AtHome && _settings.VpnEnabled && _route is null) return null;
        var http = link.AtHome ? HomeNet.Create() : VpnRoute.CreateHttpClient(_route, redirect: false);
        http.Timeout = Timeout.InfiniteTimeSpan; // De vraag heeft een eigen grens.
        return http;
    }

    private async Task ShowAiAsync()
    {
        if (OnlyMain("AI services")) return;
        if (AllTabs.FirstOrDefault(t => t.Inner is AiPage) is { } open) { await ShowTabAsync(open); return; }
        try { await OpenInnerAsync(new AiPage(AiHelp), "AI services"); }
        catch (Exception ex) when (ConnectionsPage.Known(ex)) { StatusText.Text = $"The AI connections could not be read: {ex.Message}"; }
    }

    private async void AiServices_Click(object sender, RoutedEventArgs e) => await ShowAiAsync();

    /// <summary>Je koos anders: knoppen en paneel volgen.</summary>
    private void AiChanged()
    {
        Visibility Shown(string task) => AiFor(task) is null ? Visibility.Collapsed : Visibility.Visible;
        AskPageButton.Visibility = Shown("page");
        AskSourceButton.Visibility = Shown("source");
        AskSecurityButton.Visibility = AskHeadersButton.Visibility = Shown("security");
        AskTrafficButton.Visibility = Shown("traffic");
        var pane = new[] { AskPageButton, AskSourceButton, AskSecurityButton }.Any(b => b.Visibility == Visibility.Visible) || _settings.AiDefault != AiChoice.None;
        AiTab.Visibility = pane ? Visibility.Visible : Visibility.Collapsed;
        foreach (var inner in AllTabs.Select(t => t.Inner)) { if (inner is ToolPage tool) tool.AsksAi = AiFor("tools") is not null; if (inner is EnginePage engine) engine.AsksAi = AiFor("engine") is not null; }
        DocPage.AiForFiles = () => AiFor("file") is not null;
        foreach (var core in Cores.Where(c => DocPage.Is(c.Source)).ToList()) try { _ = core.ExecuteScriptAsync($"{{const b=document.getElementById('ai');if(b)b.hidden={(DocPage.AiForFiles() ? "false" : "true")}}}"); } catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { }
        if (_panelChat is { } chat && Ai.Find(chat.LinkId) is null) ClosePanelChat();
        ShowIntro();
        ShowPanel();
    }

    private AiTarget? PanelTarget => AiFor("") ?? AiFor("page") ?? AiFor("source") ?? AiFor("security");

    private void ShowIntro()
    {
        AiIntro.Visibility = _panelTab is null && _panelChat is null ? Visibility.Visible : Visibility.Collapsed;
        if (PanelTarget is not { } target) return;
        AiIntroText.Text = target.Site is { } site ? $"This opens {new Uri(site.Web).Host}, with your own account. Nothing is sent there until you send it. A question about a page is prepared first."
            : target.Link is { } link ? $"Questions go to {link.Name} ({link.Model}). Nothing is sent until you press Send."
            : "The AI connection you chose is no longer there. Choose another one.";
        OpenAiButton.Content = target.Name.Length > 0 ? $"Open {target.Name}" : "Choose an AI";
    }

    // ---- In het paneel ----

    private async void OpenAi_Click(object sender, RoutedEventArgs e)
    {
        if (PanelTarget is not { Name.Length: > 0 } target) { await ShowAiAsync(); return; }
        if (target.Link is { } link) OpenPanelTalk(link); else await OpenPanelChatAsync(target.Site!, fresh: false);
    }

    private void ShowAiPane()
    {
        HideTraffic(false); // Anders komt het antwoord in een paneel dat je niet ziet.
        AiTab.Visibility = Visibility.Visible;
        if (_settings.PanelTab != "claude") AiTab.IsChecked = true;
        else ShowPanel();
        _trafficWindow?.Activate();
    }

    private void ClosePanelChat()
    {
        if (_panelChat is not { } chat) { ShowIntro(); return; }
        _panelChat = null;
        chat.Stop();
        AiHost.Children.Remove(chat);
        if (_panelTab?.View is { } view) view.Visibility = Visibility.Visible;
        ShowIntro();
    }

    private AiChatPage OpenPanelTalk(AiLink link)
    {
        ShowAiPane();
        if (_panelChat is { } open && open.LinkId == link.Id) return open;
        ClosePanelChat();
        if (_panelTab?.View is { } view) view.Visibility = Visibility.Collapsed;
        AiHost.Children.Add(_panelChat = new AiChatPage(AiHelp, link.Id));
        ShowIntro();
        return _panelChat;
    }

    /// <param name="fresh">Begin een nieuwe chat; de vorige blijft bij de dienst bewaard.</param>
    private async Task<BrowserTab?> OpenPanelChatAsync(AiMaker site, bool fresh)
    {
        if (_environment is null)
        {
            StatusText.Text = "The browser engine is not running now. Check the VPN or click 'Update'.";
            return null;
        }
        ClosePanelChat();
        ShowAiPane();
        bool isNew = _panelTab is null;
        var tab = _panelTab ??= new BrowserTab(site.Web) { Title = site.Name };
        fresh |= tab.Ai is not null && tab.Ai != site; // Een andere dienst dan daarnet.
        (tab.Ai, tab.Title) = (site, site.Name);
        if (!await LoadPanelChatAsync(tab)) return null;
        if (fresh && !isNew && tab.Core is { } core)
        {
            // Wachten tot de nieuwe pagina er staat, anders komt de vraag nog in de oude.
            var loaded = new TaskCompletionSource();
            void Done(object? s, CoreWebView2NavigationCompletedEventArgs a) => loaded.TrySetResult();
            core.NavigationCompleted += Done;
            core.Navigate(site.Web);
            await Task.WhenAny(loaded.Task, Task.Delay(TimeSpan.FromSeconds(20)));
            if (tab.IsClosed) return null;
            core.NavigationCompleted -= Done;
        }
        return tab;
    }

    private async Task<bool> LoadPanelChatAsync(BrowserTab tab)
    {
        AiIntro.Visibility = Visibility.Collapsed;
        try
        {
            await (tab.Ready ??= CreateViewAsync(tab));
            return !tab.IsClosed;
        }
        catch (Exception ex)
        {
            AiIntro.Visibility = Visibility.Visible;
            StatusText.Text = $"Could not open {tab.Title}: {ex.Message}";
            return false;
        }
    }

    // ---- De vragen ----

    private async void AskPage_Click(object sender, RoutedEventArgs e)
    {
        var kind = (string)((FrameworkElement)sender).Tag;
        if (VisiblePage is not { } core || _tab is not { } tab) { StatusText.Text = "Open a website first; then the AI can tell you something about it."; return; }
        try
        {
            string content;
            if (kind == "veiligheid")
            {
                if (tab.Answer is not { } answer) { StatusText.Text = "Refresh the page first; the server's response has not been seen yet."; return; }
                content = HeaderAdvice.Summary(answer, tab.Security);
            }
            else content = JsonSerializer.Deserialize<string>(await core.ExecuteScriptAsync(AiQuestion.ReadScript(kind))) ?? "";
            if (content.Length == 0) { StatusText.Text = "There is no readable text on this page."; return; }
            AskAi(kind switch { "samenvatting" => "page", "broncode" => "source", _ => "security" }, AiQuestion.BuildPageText(kind, core.Source, core.DocumentTitle, content));
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException or System.Runtime.InteropServices.COMException) { StatusText.Text = $"The page could not be read: {ex.Message}"; }
    }

    private void AskTraffic_Click(object sender, RoutedEventArgs e)
    {
        var selected = TrafficList.SelectedItems.Cast<TrafficEntry>().OrderBy(t => t.Time).ToList();
        if (selected.Count == 0)
        {
            StatusText.Text = "First select one or more lines in the network panel (hold Ctrl or Shift for more).";
            return;
        }
        AskAboutRequests(string.Join('\n', selected.Select(t => $"{t.Line}   ({string.Join(", response: ", new[] { t.Detail, t.Answer }.Where(x => x.Length > 0))})")));
    }

    /// <summary>Krijgt alleen tekst die al gemaskeerd is.</summary>
    private void AskAboutRequests(string requests) => AskAi("traffic", AiQuestion.BuildText(requests));

    private void AskAboutTool(Tool tool, IReadOnlyDictionary<string, string> inputs, IReadOnlyList<ToolRow> rows, string status, bool mask)
    {
        var target = AiFor("tools");
        bool follow = target?.Link is { } link ? _toolTalk is { Started: true, IsLoaded: true } talk && talk.LinkId == link.Id
            : _toolChat is { IsClosed: false, Core: { } core } chat && chat.Ai == target?.Site && target?.Site?.IsChat(core.Source) == true;
        AskAi("tools", ToolAdvice.BuildText(tool, inputs, rows, status, mask ? _masker : null, follow), follow);
    }

    /// <summary>Zet een vraag klaar bij de AI die je voor deze taak koos. Versturen doe je zelf.</summary>
    /// <param name="follow">Een vervolgvraag in het gesprek over hulpmiddelen dat nog openstaat.</param>
    private async void AskAi(string task, string text, bool follow = false)
    {
        var target = AiFor(task);
        if (target is null) { StatusText.Text = "You chose no AI for this. You can change that in Settings, AI."; return; }
        if (target.Name.Length == 0) { StatusText.Text = "The AI connection you chose for this is no longer there. Choose another one."; await ShowAiAsync(); return; }
        try
        {
            if (target.Link is { } link) await AskLinkAsync(link, text, task == "tools", follow);
            else await AskSiteAsync(target.Site!, text, task == "tools", follow);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { StatusText.Text = $"The question could not be prepared: {ex.Message}"; }
    }

    private async Task AskLinkAsync(AiLink link, string text, bool forTool, bool follow)
    {
        Activate();
        AiChatPage page;
        if (follow && _toolTalk is { } talk)
        {
            page = talk;
            if (page == _panelChat) ShowAiPane();
            else if (AllTabs.FirstOrDefault(t => t.Inner == page) is { } tab) await ShowTabAsync(tab);
        }
        else if (_strictMode)
        {
            page = OpenPanelTalk(link);
            if (_toolTalk == page) _toolTalk = null; // Een nieuw gesprek over iets anders.
            page.NewSubject();
        }
        else await OpenInnerAsync(page = new AiChatPage(AiHelp, link.Id), link.Name);
        if (forTool) _toolTalk = page;
        page.Prepare(text);
        StatusText.Text = $"Your question is ready for {link.Name}. Check it and press Send.";
    }

    private async Task AskSiteAsync(AiMaker site, string text, bool forTool, bool follow)
    {
        // Ook op het klembord, voor als de website verandert en invullen niet meer lukt.
        try { Clipboard.SetText(text); } catch (System.Runtime.InteropServices.COMException) { }
        Activate();
        BrowserTab? tab = forTool && _toolChat is { IsClosed: false } last && last.Ai == site ? last : null;
        if (tab is null && _strictMode)
        {
            if ((tab = await OpenPanelChatAsync(site, fresh: true)) is null) return;
            if (_toolChat == tab) _toolChat = null; // Een nieuwe chat over iets anders.
        }
        else if (tab is not null)
        {
            if (tab == _panelTab) await OpenPanelChatAsync(site, fresh: false);
            else await ShowTabAsync(tab);
            if (!site.IsHere(tab.Core?.Source)) tab.Core?.Navigate(site.Web); // Je was daar intussen naar een andere site.
        }
        else if ((tab = await OpenTabAsync(site.Web, site)) is null) return;
        if (forTool) _toolChat = tab;

        int question = tab.Question = ++_question;
        var script = AiQuestion.FillScript(site, text, forTool, $"{question}");
        var opened = DateTime.UtcNow;
        while (!tab.IsClosed && tab.Question == question && DateTime.UtcNow - opened < TimeSpan.FromMinutes(10)) // Tijd genoeg om je aan te melden.
        {
            await Task.Delay(700);
            if (tab.IsClosed || tab.Question != question || tab.Core is not { } core) continue;
            string result = "\"login\""; // Aanmelden gebeurt vaak op een ander adres.
            if (site.IsHere(core.Source))
                try { result = await core.ExecuteScriptAsync(script); }
                catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { return; }
            if (result == "\"ok\"")
            {
                StatusText.Text = $"Your question is ready at {site.Name}. Check it and press Enter to send.";
                return;
            }
            if (result == "\"bezet\"")
            {
                StatusText.Text = $"There is already text at {site.Name}. Your question is on the clipboard: paste with Ctrl+V.";
                return;
            }
            if (tab == _tab || tab == _panelTab) StatusText.Text = result == "\"login\"" ? $"Sign in to {site.Name}; your question is then filled in automatically."
                : DateTime.UtcNow - opened > TimeSpan.FromSeconds(20) ? $"Filling in does not work yet; perhaps {site.Name} wants you to sign in first. Your question is also on the clipboard: paste with Ctrl+V."
                : $"Opening {site.Name}…";
        }
    }

    /// <summary>De chat zelf vraagt in Stap voor stap geen toestemming; je opende ze net bewust. Andere sites in dat tabblad wel.</summary>
    private static bool IsAiChat(BrowserTab tab, string url) => tab.Ai is { } site && (site.IsHere(tab.Core?.Source) || site.IsHere(url));
}

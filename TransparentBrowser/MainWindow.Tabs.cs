using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace TransparentBrowser;

// Tabbladen, en de vraag aan Claude die in een tabblad opent.
public partial class MainWindow
{
    private readonly ObservableCollection<BrowserTab> _tabs = new();
    private BrowserTab? _tab;                     // Het zichtbare tabblad.
    private WebView2? _browser => _tab?.View;

    private IEnumerable<CoreWebView2> Cores => AllTabs.Concat(_lingering).Select(t => t.Core).OfType<CoreWebView2>();

    /// <summary>De motor via een pagina; bij voorkeur de zichtbare. Alle pagina's delen één profiel.</summary>
    private CoreWebView2? AnyCore => _tab?.Core ?? Cores.FirstOrDefault();

    // ---- Openen, tonen en sluiten ----

    private async Task<BrowserTab?> OpenTabAsync(string? url, bool forClaude = false)
    {
        if (_environment is null)
        {
            StatusText.Text = "The browser engine is not running now. Check the VPN or click 'Update'.";
            return null;
        }
        if (url is not null) ChoseSite(url);
        var tab = new BrowserTab(url) { ForClaude = forClaude };
        _tabs.Insert(_tab is null ? _tabs.Count : _tabs.IndexOf(_tab) + 1, tab);
        try
        {
            await ShowTabAsync(tab);
            return tab;
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Could not open tab: {ex.Message}";
            if (_tabs.Count > 1) await CloseTabAsync(tab);
            return null;
        }
    }

    private async Task OpenInnerAsync(FrameworkElement inner, string title)
    {
        var tab = new BrowserTab(null) { Inner = inner, Title = title };
        BrowserHost.Children.Add(inner);
        _tabs.Insert(_tab is null ? _tabs.Count : _tabs.IndexOf(_tab) + 1, tab);
        await ShowTabAsync(tab);
    }

    private async Task ShowTabAsync(BrowserTab tab)
    {
        if (tab.Float is { } window)
        {
            window.Activate();
            await LoadFloatAsync(window);
            return;
        }
        if (_fullTab is { } big && big != tab) LeaveFull(big);
        _tab = tab;
        TabList.SelectedItem = tab;
        TabList.ScrollIntoView(tab);
        SizeTabs();
        foreach (var other in _tabs)
        {
            if (other.View is { } view) view.Visibility = other == tab ? Visibility.Visible : Visibility.Hidden;
            if (other.Inner is { } inner) inner.Visibility = other == tab ? Visibility.Visible : Visibility.Collapsed;
        }
        ShowPage();
        RefreshHistory();
        if (tab.Inner is not null) return;
        if (_environment is null)
        {
            StatusText.Text = "The browser engine is not running now. Check the VPN or click 'Update'.";
            return;
        }
        await (tab.Ready ??= CreateViewAsync(tab));
        if (tab == _tab && !tab.IsClosed) ShowPage();
    }

    /// <summary>Zet adres, knoppen en teller op die van het zichtbare tabblad.</summary>
    private void ShowPage()
    {
        ShowAddress(_tab?.Inner is ConfigPage ? ConfigBook.Address : _tab?.Core?.Source is { } source && source != "about:blank" ? source : _tab?.StartUrl ?? "");
        ShowButtons();
        ShowNavigation();
        ShowBasics();
        ShowDocBar();
        ShowRights();
        ShowPanel();
        if (_tab is { } shown) ShowTranslateFor(shown);
    }

    private async Task CreateViewAsync(BrowserTab tab)
    {
        var view = new WebView2();
        tab.View = view;
        if (tab.ForTool) view.Visibility = Visibility.Hidden; // Anders flitst de pagina even over het hulpmiddel.
        HostOf(tab).Children.Add(view);
        var environment = _environment;
        bool preparing = false;
        try
        {
            await PrepareAsync().WaitAsync(EngineLimit); // Eén limiet voor alles wat de motor hier moet antwoorden.
            view.ZoomFactor = _settings.Edge.Zoom / 100.0;
            if (tab.StartUrl is { } url && !tab.IsClosed) view.CoreWebView2.Navigate(url);
        }
        catch
        {
            HostOf(tab).Children.Remove(view);
            view.Dispose();
            tab.View = null;
            tab.Ready = null; // Nog eens proberen kan.
            if (preparing && _environment == environment) _profileReady = false; // Misschien niet gewist: het volgende tabblad doet het opnieuw.
            throw;
        }

        async Task PrepareAsync()
        {
            await view.EnsureCoreWebView2Async(environment, CreateControllerOptions());
            await ConfigureAsync(tab, view.CoreWebView2);
            if (_profileReady || tab.View != view || _environment != environment) return; // Te laat klaar: deze weergave of motor is al weg.
            _profileReady = preparing = true;
            if (_wipedProfile) await view.CoreWebView2.Profile.ClearBrowsingDataAsync(); // Ook na een crash begin je schoon.
            await LoadExtensionsAsync(view.CoreWebView2);
            await TakeOverRightsAsync(view.CoreWebView2);
            preparing = false;
        }
    }

    private async Task CloseTabAsync(BrowserTab tab)
    {
        if (tab.Float is { } window) { window.Close(); return; }
        if (tab.IsClosed || !_tabs.Contains(tab)) return;
        if (_tabs.Count > 1 && !MayLose([tab])) return;
        if (_tabs.Count == 1) { Close(); return; }
        RememberClosed(tab);
        tab.Shut();
        if (_consentTab == tab) _consent?.Close();
        int index = _tabs.IndexOf(tab);
        bool wasActive = tab == _tab;
        _tabs.Remove(tab);
        // Eerst het andere tabblad tonen: zonder één levende pagina stopt de motor en is een privésessie weg.
        try { if (wasActive) await ShowTabAsync(_tabs[Math.Min(index, _tabs.Count - 1)]); }
        catch (Exception ex) { StatusText.Text = $"Could not show the tab: {ex.Message}"; }
        if (DocPage.Of(tab.Core?.Source) is { } document) DocPage.Remove(document);
        await DisposeTabAsync(tab);
        SizeTabs();
    }

    private async Task DisposeTabAsync(BrowserTab tab)
    {
        tab.Shut();
        if (_consentTab == tab) _consent?.Close();
        tab.Page?.Stop();
        StopInner(tab);
        if (tab.Inner is { } inner) HostOf(tab).Children.Remove(inner);
        if (Linger(tab)) return;
        if (tab.View is { } view)
        {
            // De laatste website, met alleen nog hulpmiddelen open: nu wissen, want straks is er geen pagina meer om dat mee te doen.
            if (_wipedProfile && !Cores.Any() && tab.Core is { } last)
                await Task.WhenAny(last.Profile.ClearBrowsingDataAsync(), Task.Delay(TimeSpan.FromSeconds(8)));
            HostOf(tab).Children.Remove(view);
            view.Dispose();
        }
    }

    /// <summary>Vervangt elke website door een tabblad dat hetzelfde adres later opnieuw laadt. Hulpmiddelen blijven staan.</summary>
    private void SuspendTabs()
    {
        int active = _tab is null ? 0 : Math.Max(0, _tabs.IndexOf(_tab));
        _tab = null;
        for (int i = 0; i < _tabs.Count; i++)
        {
            var old = _tabs[i];
            if (old.Inner is not null)
            {
                if (old.Page is { Tool.Reach: Reach.Web } page) page.Stop(); // Liep nog langs de oude route.
                continue;
            }
            _tabs[i] = Later(old);
        }
        _resume = active;
        if (_panelTab is not null) _panelTab = Later(_panelTab);
        foreach (var window in _floats)
            if (window.Tab.Inner is null) window.Attach(Later(window.Tab));
            else if (window.Tab.Page is { Tool.Reach: Reach.Web } page) page.Stop();
    }

    private BrowserTab Later(BrowserTab old)
    {
        old.Shut();
        var url = old.CurrentUrl ?? _settings.HomePage;
        var next = new BrowserTab(url) { ForClaude = old.ForClaude, Title = StartPage.Is(url) ? StartPage.TitleOf(url) : Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : url };
        if (_toolChat == old) _toolChat = next;
        return next;
    }

    private int _resume; // Het tabblad dat na een herstart weer vooraan komt.

    private async void Tab_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TabList.SelectedItem is not BrowserTab tab || tab == _tab) return;
        try { await ShowTabAsync(tab); }
        catch (Exception ex) { StatusText.Text = $"Could not show the tab: {ex.Message}"; }
    }

    private async void NewTab_Click(object sender, RoutedEventArgs e)
    {
        if (await OpenTabAsync(_settings.HomePage) is not null && !StartPage.Is(_settings.HomePage)) AddressBox.Focus();
    }

    private async void CloseTab_Click(object sender, RoutedEventArgs e) => await CloseTabAsync((BrowserTab)((FrameworkElement)sender).DataContext);

    private async void Tab_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;
        e.Handled = true;
        await CloseTabAsync((BrowserTab)((FrameworkElement)sender).DataContext);
    }

    private void TabBar_SizeChanged(object sender, SizeChangedEventArgs e) => SizeTabs();

    private void SizeTabs()
    {
        double room = Math.Max(100, TabBar.ActualWidth - 114 - (_floats.Count > 0 ? 130 : 0));
        TabList.MaxWidth = room;
        Resources["TabWidth"] = Math.Clamp(room / Math.Max(1, _tabs.Count) - 4, 70, 230);
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // In een terminal horen de toetsen bij de server, behalve wisselen van tabblad en het slot.
        if (_tab?.Inner is SshPage terminal && terminal.Takes(e.OriginalSource) && !(Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && (e.Key == Key.Tab || e.Key == Key.L && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)))) return;
        if (FullKey(_tab, e)) return;
        // F1 op een hulpmiddel toont meteen de uitleg daarvan.
        if (e.Key == Key.F1) { e.Handled = true; await OpenTabAsync(_tab?.Inner is ToolPage tool ? $"{StartPage.Help}#tool-{tool.Tool.Id}" : StartPage.Help); return; }
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) || _tab is null) return;
        if (e.Key is Key.O or Key.B && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            if (e.Key == Key.O) ManageFavorites();
            else ToggleFavoritesBar();
            return;
        }
        if (e.Key == Key.L && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) { e.Handled = true; LockNow(); return; }
        if (e.Key == Key.Y && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) { e.Handled = true; ShowTranslateBar(); return; }
        if (e.Key == Key.J) { e.Handled = true; await ShowFilesAsync(); return; }
        if (e.Key == Key.O) { e.Handled = true; AskOpenFile(); return; }
        int index = _tabs.IndexOf(_tab), count = _tabs.Count;
        BrowserTab? show = e.Key switch
        {
            Key.Tab => _tabs[(index + (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? count - 1 : 1)) % count],
            Key.D9 => _tabs[^1],
            >= Key.D1 and <= Key.D8 when e.Key - Key.D1 < count => _tabs[e.Key - Key.D1],
            _ => null
        };
        if (show is null && e.Key is not (Key.T or Key.W or Key.L or Key.H)) return;
        e.Handled = true;
        if (show is not null) TabList.SelectedItem = show;
        else if (e.Key == Key.T && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) await ReopenAsync();
        else if (e.Key == Key.T) NewTab_Click(sender, e);
        else if (e.Key == Key.H) History_Click(sender, e);
        else if (e.Key == Key.W) await CloseTabAsync(_tab);
        else { AddressBox.Focus(); AddressBox.SelectAll(); }
    }

    // ---- Events van een pagina ----

    private async void OnNewWindow(BrowserTab opener, CoreWebView2NewWindowRequestedEventArgs args)
    {
        // Een popup zou een eigen venster krijgen dat niet gecontroleerd wordt: hij wordt een tabblad van ons.
        args.Handled = true;
        var core = opener.Core!;
        var uri = args.Uri;
        var shown = Redactor.Url(uri);
        bool blank = uri is "" or "about:blank"; // Sites openen soms eerst een leeg venster en vullen het daarna.
        if (!blank && !IsWebUri(uri)) { AddTraffic($"BLOCK    POPUP   {shown}"); return; }
        if (AdBlockActive(core) && (!args.IsUserInitiated || !blank && _filters.ShouldBlock(uri, core.Source, RequestType.Popup | RequestType.Document)))
        {
            CountBlocked(opener);
            AddTraffic($"ADBLOCK  POPUP   {shown}");
            return;
        }
        AddTraffic($"OPEN     POPUP   {shown}");
        var deferral = args.GetDeferral();
        try
        {
            if (await OpenTabAsync(null) is not { Core: { } target } tab || tab.IsClosed) return;
            if (!blank) tab.MainNavigation = WithoutFragment(uri);
            args.NewWindow = target; // Behoudt de band met de openende pagina, nodig voor o.a. aanmeldvensters.
        }
        finally { if (!opener.IsClosed) deferral.Complete(); }
    }

    private static async Task ShowIconAsync(BrowserTab tab, CoreWebView2 core)
    {
        try
        {
            using var stream = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
            if (stream is null || tab.IsClosed) { tab.Icon = null; return; }
            var copy = new MemoryStream();
            await stream.CopyToAsync(copy);
            copy.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 32;
            image.StreamSource = copy;
            image.EndInit();
            tab.Icon = image;
        }
        catch (Exception) { tab.Icon = null; } // Geen of een kapot pictogram: alleen de titel.
    }

    // ---- Claude ----

    private void AskClaude_Click(object sender, RoutedEventArgs e)
    {
        var selected = TrafficList.SelectedItems.Cast<TrafficEntry>().OrderBy(t => t.Time).ToList();
        if (selected.Count == 0)
        {
            StatusText.Text = "First select one or more lines in the network panel (hold Ctrl or Shift for more).";
            return;
        }
        AskClaude(string.Join('\n', selected.Select(t => $"{t.Line}   ({string.Join(", response: ", new[] { t.Detail, t.Answer }.Where(x => x.Length > 0))})")));
    }

    /// <summary>Opent een nieuwe chat op claude.ai en vult de vraag in. Krijgt alleen tekst die al gemaskeerd is.</summary>
    private void AskClaude(string requests) => FillClaude(ClaudeChat.BuildText(requests), null);

    private BrowserTab? _toolChat;  // Vervolgvragen over hulpmiddelen gaan naar dezelfde chat.
    private int _question;

    private bool ToolChatIsOpen => _toolChat is { IsClosed: false, Core: { } core } && Uri.TryCreate(core.Source, UriKind.Absolute, out var uri)
        && ClaudeChat.IsClaude(core.Source) && uri.AbsolutePath.StartsWith("/chat/");

    private void AskAboutTool(Tool tool, IReadOnlyDictionary<string, string> inputs, IReadOnlyList<ToolRow> rows, string status, bool mask) =>
        FillClaude(ToolAdvice.BuildText(tool, inputs, rows, status, mask ? _masker : null, ToolChatIsOpen), _toolChat is { IsClosed: false } ? _toolChat : null, forTool: true);

    private async void FillClaude(string text, BrowserTab? tab, bool forTool = false)
    {
        // Ook op het klembord, voor als claude.ai verandert en invullen niet meer lukt.
        try { Clipboard.SetText(text); } catch (System.Runtime.InteropServices.COMException) { }
        Activate();
        if (tab is null && _strictMode)
        {
            if ((tab = await OpenPanelChatAsync(fresh: true)) is null) return;
            if (_toolChat == tab) _toolChat = null; // Een nieuwe chat over iets anders.
        }
        else if (tab is not null)
        {
            if (tab == _panelTab) await OpenPanelChatAsync(fresh: false);
            else await ShowTabAsync(tab);
            if (!ClaudeChat.IsClaude(tab.Core?.Source)) tab.Core?.Navigate(ClaudeChat.Url); // Je was daar intussen naar een andere site.
        }
        else if ((tab = await OpenTabAsync(ClaudeChat.Url, forClaude: true)) is null) return;
        if (forTool) _toolChat = tab;

        int question = tab.Question = ++_question;
        var script = ClaudeChat.FillScript(text, forTool, $"{question}");
        var opened = DateTime.UtcNow;
        while (!tab.IsClosed && tab.Question == question && DateTime.UtcNow - opened < TimeSpan.FromMinutes(10)) // Tijd genoeg om je aan te melden.
        {
            await Task.Delay(700);
            if (tab.IsClosed || tab.Question != question || tab.Core is not { } core || !ClaudeChat.IsClaude(core.Source)) continue;
            string result;
            try { result = await core.ExecuteScriptAsync(script); }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { return; }
            if (result == "\"ok\"")
            {
                StatusText.Text = "Your question is ready at Claude. Check it and press Enter to send.";
                return;
            }
            if (result == "\"bezet\"")
            {
                StatusText.Text = "There is already text at Claude. Your question is on the clipboard: paste with Ctrl+V.";
                return;
            }
            if (tab == _tab || tab == _panelTab) StatusText.Text = result == "\"login\"" ? "Sign in to Claude; your question is then filled in automatically."
                : DateTime.UtcNow - opened > TimeSpan.FromSeconds(20) ? "Filling in does not work yet. Your question is also on the clipboard: paste with Ctrl+V."
                : "Opening Claude…";
        }
    }

    /// <summary>De chat zelf vraagt in Stap voor stap geen toestemming; je opende ze net bewust. Andere sites in dat tabblad wel.</summary>
    private static bool IsClaudeChat(BrowserTab tab, string url) =>
        tab.ForClaude && (ClaudeChat.IsClaude(tab.Core?.Source) || ClaudeChat.IsClaude(url));
}

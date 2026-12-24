using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace TransparentBrowser;

// SSH, VLC, torrents en IRC.
public partial class MainWindow
{
    private VlcSuite? _vlcSuite;
    private VlcSuite Vlc => _vlcSuite ??= new VlcSuite(DataFolder);
    private Torrents? _torrents;
    private readonly DispatcherTimer _torrentTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _torrentBusy;

    private static void StopInner(BrowserTab tab)
    {
        if (tab.Inner is PlayerPage player) player.Stop();
        if (tab.Inner is IrcPage irc) irc.Stop();
        if (tab.Inner is SshPage ssh) ssh.Stop();
    }

    private void Apps_Click(object sender, RoutedEventArgs e)
    {
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = AppsButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, FontFamily = SystemFonts.MessageFontFamily, FontSize = 14 };
        void Add(string text, string keys, Action action)
        {
            var item = new System.Windows.Controls.MenuItem { Header = text, InputGestureText = keys };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Add("Bestand van de pc openen…", "Ctrl+O", AskOpenFile);
        Add("Bestanden in FreeW3", "Ctrl+J", () => _ = ShowFilesAsync());
        menu.Items.Add(new System.Windows.Controls.Separator());
        Add("SSH-terminal", "", () => _ = ShowSshAsync());
        Add("Torrents", "", () => _ = ShowTorrentsAsync());
        Add("IRC", "", () => _ = ShowIrcAsync());
        Add("Onderdelen: LibreOffice en VLC", "", () => _ = OpenComponentsAsync());
        menu.Items.Add(new System.Windows.Controls.Separator());
        Add("Help en veelgestelde vragen", "F1", () => _ = OpenTabAsync(StartPage.Help));
        menu.IsOpen = true;
    }

    // ---- VLC ----

    /// <summary>Formaten die de browser zeker niet kent, gaan meteen naar VLC.</summary>
    private static bool NeedsVlc(string name) => Path.GetExtension(name).ToLowerInvariant() is ".avi" or ".wmv" or ".flv" or ".mpg" or ".mpeg" or ".ts" or ".m2ts" or ".3gp" or ".wma" or ".mka";

    private async Task PlayAsync(OpenDocument document)
    {
        if (Vlc.Program is not { } folder)
        {
            StatusText.Text = $"Voor {document.Name} heeft FreeW3 VLC nodig. Klik op Toevoegen en open het bestand daarna opnieuw.";
            await OpenComponentsAsync();
            return;
        }
        if (document.Stored is { } stored && AllTabs.FirstOrDefault(t => t.Inner is PlayerPage p && p.File == stored) is { } open) { await ShowTabAsync(open); return; }
        try { await OpenInnerAsync(new PlayerPage(folder, document.Open(), document.Stored), document.Name); StatusText.Text = $"{document.Name}, afgespeeld door VLC."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = $"Afspelen lukte niet: {ex.Message}"; }
    }

    // ---- Torrents ----

    private Torrents TorrentEngine
    {
        get
        {
            if (_torrents is not null) return _torrents;
            _torrents = new Torrents(DataFolder, Files);
            _torrents.Problem += text => Dispatcher.InvokeAsync(() => { StatusText.Text = text; });
            _torrents.Finished += file => Dispatcher.InvokeAsync(() => ShowDownloaded(file));
            _torrentTimer.Tick += async (_, _) =>
            {
                if (_torrentBusy) return;
                _torrentBusy = true;
                try
                {
                    await _torrents.CheckFinishedAsync();
                    foreach (var page in AllTabs.Select(t => t.Inner).OfType<TorrentPage>()) if (page.IsVisible) page.Refresh();
                }
                finally { _torrentBusy = false; }
            };
            _torrentTimer.Start();
            return _torrents;
        }
    }

    /// <summary>Bij het starten verder met wat nog niet klaar was.</summary>
    private async Task ResumeTorrentsAsync()
    {
        try { if (File.Exists(Path.Combine(DataFolder, "torrents", "lijst.dat")) && TorrentEngine.Any) await RestartTorrentsAsync(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException) { StatusText.Text = $"De torrents zijn niet te lezen: {ex.Message}"; }
    }

    /// <summary>Start of stopt volgens de VPN. Ook aanroepen als de VPN verandert.</summary>
    private async Task RestartTorrentsAsync()
    {
        if (_torrents is not { } torrents) return;
        bool allowed = _settings.VpnEnabled ? _route is not null && _route.Scheme is "socks5" or "http" : !_settings.TorrentOnlyVpn;
        if (allowed && torrents.Any) await torrents.StartAsync(_route); else await torrents.StopAsync();
    }

    private string TorrentStatus() => _torrents is not { } t || !t.Any ? "Geen torrents. Klik op een magneetlink op een site, of plak er hierboven een."
        : t.Running ? _route is null ? "Zonder VPN: je echte IP-adres is zichtbaar voor anderen in dezelfde torrent." : "Door de VPN."
        : _settings.VpnEnabled ? "Gestopt: de VPN is niet verbonden." : "Gestopt: zet de VPN aan, of haal hierboven het vinkje weg.";

    private async Task ShowTorrentsAsync()
    {
        if (AllTabs.FirstOrDefault(t => t.Inner is TorrentPage) is { } open) { await ShowTabAsync(open); return; }
        try { await OpenInnerAsync(new TorrentPage(TorrentEngine, _settings, text => AddTorrentAsync(text, null), PickTorrentAsync, RestartTorrentsAsync, TorrentStatus), "Torrents"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException) { StatusText.Text = $"De torrents zijn niet te lezen: {ex.Message}"; }
    }

    private async Task PickTorrentAsync()
    {
        var dialog = new OpenFileDialog { Title = "Torrent-bestand", Filter = "Torrents|*.torrent" };
        if (dialog.ShowDialog(this) == true) await AddTorrentAsync("", await File.ReadAllBytesAsync(dialog.FileName));
    }

    private async Task AddTorrentAsync(string magnet, byte[]? file)
    {
        await ShowTorrentsAsync();
        var page = AllTabs.Select(t => t.Inner).OfType<TorrentPage>().FirstOrDefault();
        var problem = await TorrentEngine.AddAsync(magnet, file);
        if (problem is null && !TorrentEngine.Running) await RestartTorrentsAsync();
        page?.Refresh();
        if (problem is not null) page?.Say(problem);
    }

    /// <summary>Een magneetlink op een site. Andere programma's start een site nooit zonder dat Windows het vraagt.</summary>
    private void OnExternalLink(CoreWebView2LaunchingExternalUriSchemeEventArgs args)
    {
        if (!args.Uri.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase)) return;
        args.Cancel = true;
        var link = args.Uri;
        bool clicked = args.IsUserInitiated;
        Dispatcher.InvokeAsync(async () =>
        {
            if (clicked && MessageBox.Show(this, $"Deze torrent toevoegen?\n\n{(link.Length > 200 ? link[..200] + "…" : link)}", "Magneetlink", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) await AddTorrentAsync(link, null);
        });
    }

    // ---- IRC ----

    private async Task ShowIrcAsync()
    {
        if (AllTabs.FirstOrDefault(t => t.Inner is IrcPage) is { } open) { await ShowTabAsync(open); return; }
        await OpenInnerAsync(new IrcPage(_settings, () => (!_settings.VpnEnabled || _route is not null, _route)), "IRC");
    }

    /// <summary>De weg naar buiten is veranderd: wat nog langs de oude ging, stopt.</summary>
    private async Task RouteChangedAsync()
    {
        foreach (var page in AllTabs.Select(t => t.Inner).OfType<IrcPage>()) if (page.Connected) page.Stop("de VPN is veranderd. Verbind opnieuw.");
        foreach (var page in AllTabs.Select(t => t.Inner).OfType<SshPage>()) if (page.ViaVpn) page.Stop("De VPN is veranderd. Verbind opnieuw.");
        await RestartTorrentsAsync();
    }

    // ---- SSH ----

    // Elke verbinding heeft haar eigen tabblad.
    private SshBook? _sshBook;
    private async Task ShowSshAsync()
    {
        if (AllTabs.FirstOrDefault(t => t.Inner is SshPage { Connected: false }) is { } open) { await ShowTabAsync(open); return; }
        SshPage? page = null;
        page = new SshPage(_sshBook ??= SshBook.Load(Path.Combine(DataFolder, "ssh.dat")), () => (!_settings.VpnEnabled || _route is not null, _route), () => _environment, title => { if (AllTabs.FirstOrDefault(t => t.Inner == page) is { } tab) tab.Title = title; });
        await OpenInnerAsync(page, "SSH-terminal");
    }
}

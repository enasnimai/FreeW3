using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;

namespace TransparentBrowser;

// SSH, VLC, torrents en IRC.
public partial class MainWindow
{
    private VlcSuite? _vlcSuite;
    private VlcSuite Vlc => _vlcSuite ??= new VlcSuite(HomeFolder);

    private void StopInner(BrowserTab tab)
    {
        if (tab.Inner is PlayerPage player) player.Stop();
        if (tab.Inner is ScanPage scan) scan.Stop();
        if (tab.Inner is ConnectionsPage cloud) cloud.Stop();
        if (tab.Inner is AiPage ai) ai.Stop();
        if (tab.Inner is AiChatPage chat) chat.Stop();
        if (tab.Inner is IrcPage irc) irc.Stop();
        if (tab.Inner is SshPage ssh) ssh.Stop();
        if (tab.Inner is CheckPage check) _closingChecks.Add(check.CloseAsync());
    }

    // ---- VLC ----

    /// <summary>Formaten die de browser zeker niet kent, gaan meteen naar VLC.</summary>
    private bool GoesToVlc(string name) => Vlc.Program is not null || NeedsVlc(name);

    private static bool NeedsVlc(string name) => Path.GetExtension(name).ToLowerInvariant() is ".avi" or ".wmv" or ".flv" or ".mpg" or ".mpeg" or ".ts" or ".m2ts" or ".3gp" or ".wma" or ".mka";

    private async Task PlayAsync(OpenDocument document)
    {
        if (Vlc.Program is not { } folder)
        {
            await NeedAsync(Vlc, document.Name, () => PlayAsync(document), document.Stored);
            return;
        }
        if (document.Stored is { } stored && AllTabs.FirstOrDefault(t => t.Inner is PlayerPage p && p.File == stored) is { } open) { await ShowTabAsync(open); return; }
        try
        {
            await OpenPlayerAsync(folder, document.Open(), document.Name, document.Stored, document.Open);
            StatusText.Text = $"{document.Name}, played by VLC.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = $"Could not play: {ex.Message}"; }
    }

    private async Task OpenPlayerAsync(string folder, Stream media, string name, StoredFile? stored, Func<Stream>? again)
    {
        var actions = new PlayerActions(again, async (data, file) => await Files.AddAsync(data, file, $"from {name}"), PickLines, text => StatusText.Text = text, stored is null ? null : () => ExportAsync([stored]));
        var player = new PlayerPage(folder, media, name, stored, actions);
        player.FullScreenAsked += () => { if (AllTabs.FirstOrDefault(t => t.Inner == player) is { } tab) ToggleFull(tab); };
        await OpenInnerAsync(player, name);
    }

    /// <summary>Eerst wat al in Files zit; anders van de pc.</summary>
    private (string Name, byte[] Data)? PickLines()
    {
        const long Most = 5 << 20;
        var own = Files.Files.Where(f => Subtitles.Endings.Contains(Path.GetExtension(f.Name).ToLowerInvariant()) && f.Size <= Most).OrderByDescending(f => f.Added).ToList();
        if (own.Count > 0)
        {
            var answer = PickWindow.Ask(this, "Subtitle file", "Subtitles in Files", own.Select(f => f.Name).ToList(), "On this PC…");
            if (answer is null) return null;
            if (answer >= 0)
            {
                using var from = Files.Open(own[answer.Value]);
                var data = new MemoryStream();
                from.CopyTo(data);
                return (own[answer.Value].Name, data.ToArray());
            }
        }
        var dialog = new OpenFileDialog { Title = "Subtitle file", Filter = "Subtitles|*.srt;*.vtt;*.ass;*.ssa" };
        if (dialog.ShowDialog(this) != true) return null;
        if (new FileInfo(dialog.FileName).Length > Most) throw new InvalidDataException("this is too large for subtitles");
        return (Path.GetFileName(dialog.FileName), File.ReadAllBytes(dialog.FileName));
    }

    /// <summary>Er ontbreekt een onderdeel: een tabblad met één knop om het toe te voegen, en daarna opent het bestand vanzelf.</summary>
    private async Task NeedAsync(Component component, string name, Func<Task> open, StoredFile? stored = null)
    {
        ComponentsPage? page = null;
        async Task Close() { if (AllTabs.FirstOrDefault(t => t.Inner == page) is { } tab) await CloseTabAsync(tab); }
        page = new ComponentsPage([component], ComponentHttp, ComponentsChanged, new(name, async () => { await open(); await Close(); }, stored is null ? null : () => ExportAsync([stored])));
        await OpenInnerAsync(page, name);
        StatusText.Text = $"FreeW3 needs {component.Name} for {name}.";
    }

    private HttpClient? ComponentHttp() => _settings.VpnEnabled && _route is null ? null : VpnRoute.CreateHttpClient(_route);

    /// <summary>FreeW3 kan er niets mee. Naar buiten brengen mag, maar alleen als je het zelf wil.</summary>
    private async Task AskExportAsync(StoredFile file, string reason)
    {
        StatusText.Text = reason;
        if (FileKinds.CanRun(file.Name)) { await ExportAsync([file]); return; } // Die vraagt het zelf, met een strengere waarschuwing.
        if (MessageBox.Show(this, $"{reason}\n\nYou can export it to your PC and open it with another program, at your own risk. Outside FreeW3 it is not encrypted or protected.\n\nExport it now?", "Cannot open", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes) await ExportAsync([file]);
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
            if (clicked && MessageBox.Show(this, $"Add this torrent?\n\n{(link.Length > 200 ? link[..200] + "…" : link)}", "Magnet link", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) await AddTorrentAsync(link, null);
        });
    }

    // ---- IRC ----

    private async Task ShowIrcAsync()
    {
        if (AllTabs.FirstOrDefault(t => t.Inner is IrcPage) is { } open) { await ShowTabAsync(open); return; }
        await OpenInnerAsync(new IrcPage(_settings, () => (!_settings.VpnEnabled || _route is not null, _route)), "IRC");
    }

    /// <summary>De weg naar buiten is veranderd: wat nog langs de oude ging, stopt.</summary>
    private void StopDirect()
    {
        _updateStop.Cancel();
        _prepareStop.Cancel();
        _signInStop?.Cancel();
        _addingLanguage?.Cancel();
        foreach (var tab in AllTabs) if (tab.Translation is { Online: not null } job) { job.Stop.Cancel(); job.Text = "Stopped, because the connection changed. Press Translate to go on."; }
        foreach (var page in AllTabs.Select(t => t.Inner)) { (page as ConnectionsPage)?.Stop(); (page as ScanPage)?.StopDownload(); (page as FavoritesPage)?.StopCare(); (page as AiPage)?.Stop(); (page as AiChatPage)?.Stop(); }
        _panelChat?.Stop();
    }

    private async Task RouteChangedAsync()
    {
        StopDirect();
        foreach (var page in AllTabs.Select(t => t.Inner).OfType<IrcPage>()) if (page.Connected) page.Stop("the VPN has changed. Connect again.");
        foreach (var page in AllTabs.Select(t => t.Inner).OfType<SshPage>()) if (page.ViaVpn) page.Stop("The VPN has changed. Connect again.");
        await RestartTorrentsAsync();
    }

    // ---- SSH ----

    // Elke verbinding heeft haar eigen tabblad.
    private SshBook? _sshBook;
    private async Task ShowSshAsync(string host = "")
    {
        if (OnlyMain("SSH")) return;
        if (AllTabs.FirstOrDefault(t => t.Inner is SshPage { Connected: false }) is { } open) { await ShowTabAsync(open); if (host.Length > 0) ((SshPage)open.Inner!).Prepare(host); return; }
        SshPage? page = null;
        page = new SshPage(_sshBook ??= SshBook.Load(Path.Combine(DataFolder, "ssh.dat")), () => (!_settings.VpnEnabled || _route is not null, _route), () => _environment, title => { if (AllTabs.FirstOrDefault(t => t.Inner == page) is { } tab) tab.Title = title; });
        await OpenInnerAsync(page, "SSH terminal");
        if (host.Length > 0) page.Prepare(host);
    }
}

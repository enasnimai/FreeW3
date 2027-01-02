using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace TransparentBrowser;

public enum WhenDone { Nothing, Sleep, ShutDown }

// Torrents: de motor aan de browser koppelen.
public partial class MainWindow
{
    private Torrents? _torrents;
    private readonly DispatcherTimer _torrentTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _torrentBusy, _feedsBusy, _awake;
    private DateTime _feedsRead;
    private WhenDone _whenDone; // Geldt maar één keer en wordt niet bewaard.

    [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint state);
    [DllImport("powrprof.dll", SetLastError = true)] private static extern bool SetSuspendState(bool hibernate, bool force, bool disableWake);

    private Torrents TorrentEngine
    {
        get
        {
            if (_torrents is not null) return _torrents;
            _torrents = new Torrents(DataFolder, Files, _settings.Torrent);
            _torrents.Problem += text => Dispatcher.InvokeAsync(() => { StatusText.Text = text; });
            _torrents.Finished += file => Dispatcher.InvokeAsync(() => ShowDownloaded(file));
            _torrents.Choosing += torrent => Dispatcher.InvokeAsync(async () => { await ShowTorrentsAsync(); TorrentPageOpen?.ChooseFiles(torrent.Id); });
            _torrents.AllDone += () => Dispatcher.InvokeAsync(TorrentsDone);
            _torrentTimer.Tick += async (_, _) =>
            {
                if (_torrentBusy) return;
                _torrentBusy = true;
                try
                {
                    await _torrents.CheckFinishedAsync();
                    StayAwake(_settings.Torrent.StayAwake && _torrents.Busy);
                    foreach (var page in AllTabs.Select(t => t.Inner).OfType<TorrentPage>()) if (page.IsVisible) await page.RefreshAsync();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = ex.Message; }
                finally { _torrentBusy = false; }
                if (_torrents.Running && _settings.Torrent.Feeds.Any(f => f.Auto) && DateTime.UtcNow - _feedsRead > TimeSpan.FromMinutes(Math.Max(5, _settings.Torrent.FeedMinutes))) await ReadFeedsAsync();
            };
            _torrentTimer.Start();
            return _torrents;
        }
    }

    private TorrentPage? TorrentPageOpen => AllTabs.Select(t => t.Inner).OfType<TorrentPage>().FirstOrDefault();

    private void StayAwake(bool on)
    {
        if (_awake == on) return;
        _awake = on;
        SetThreadExecutionState(on ? 0x80000001 : 0x80000000); // Alleen de pc, niet het scherm.
    }

    private void TorrentsDone()
    {
        StatusText.Text = "All torrents are complete.";
        var action = _whenDone;
        _whenDone = WhenDone.Nothing;
        TorrentPageOpen?.ShowWhenDone();
        if (action == WhenDone.Nothing) return;
        // Een minuut bedenktijd. Kan alles bewaard worden, dan sluit FreeW3 zelf netjes af voor Windows uitgaat.
        var left = 60;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        var window = new Window { Title = "Torrents complete", Owner = this, Icon = Icon, Width = 440, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var text = new System.Windows.Controls.TextBlock { TextWrapping = TextWrapping.Wrap };
        var stop = new System.Windows.Controls.Button { Content = "Do not do this", IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        void Show() => text.Text = $"Everything is complete. The PC will {(action == WhenDone.Sleep ? "sleep" : "shut down")} in {left} seconds.";
        Show();
        window.Content = new System.Windows.Controls.StackPanel { Margin = new Thickness(20), Children = { text, stop } };
        stop.Click += (_, _) => window.Close();
        window.Closed += (_, _) => timer.Stop();
        timer.Tick += (_, _) =>
        {
            if (--left > 0) { Show(); return; }
            window.Close();
            if (action == WhenDone.Sleep) { SetSuspendState(false, false, false); return; }
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/s /t 30") { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
            Close();
        };
        timer.Start();
        window.Show();
    }

    /// <summary>Bij het starten verder met wat nog niet klaar was.</summary>
    private async Task ResumeTorrentsAsync()
    {
        try { if ((File.Exists(Path.Combine(DataFolder, "torrents", "lijst.dat")) && TorrentEngine.Any) || _settings.Torrent.Feeds.Any(f => f.Auto)) { _ = TorrentEngine; await RestartTorrentsAsync(); } }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException) { StatusText.Text = $"The torrents cannot be read: {ex.Message}"; }
    }

    private bool _freeServer; // Een gratis server van Proton laat geen torrents door.
    private bool TorrentsAllowed => _settings.VpnEnabled ? _route is not null && _route.Scheme is "socks5" or "http" : !_settings.TorrentOnlyVpn;

    /// <summary>Start of stopt volgens de VPN. Ook aanroepen als de VPN verandert.</summary>
    private async Task RestartTorrentsAsync()
    {
        if (_torrents is not { } torrents) return;
        torrents.FreeVpn = _freeServer;
        if (TorrentsAllowed && (torrents.Any || TorrentPageOpen is not null || _settings.Torrent.Feeds.Any(f => f.Auto))) await torrents.StartAsync(_route); else await torrents.StopAsync();
    }

    private string TorrentStatus()
    {
        if (_torrents is not { } t) return "";
        if (!t.Running) return _settings.VpnEnabled ? "Stopped: the VPN is not connected." : _settings.TorrentOnlyVpn ? "Stopped: turn on the VPN, or clear the check mark above." : "Stopped.";
        var (down, up) = t.Speed;
        var parts = new List<string> { t.ViaVpn ? t.FreeVpn ? "Through a free server of Proton VPN, which blocks torrents" : "Through the VPN" : "Without VPN: your real IP address is visible to others in the same torrent", $"down {FileKinds.SizeText(down)}/s", $"up {FileKinds.SizeText(up)}/s" };
        if (_settings.Torrent.Limits(DateTime.Now).Stop) parts.Add("paused by the schedule"); else if (_settings.Torrent.Slow) parts.Add("slow mode"); else if (_settings.Torrent.InPlan(DateTime.Now)) parts.Add("slow by the schedule");
        if (t.Blocked > 0) parts.Add($"{t.Blocked} blocked ranges");
        return (t.Any ? "" : "No torrents. Click a magnet link on a site, or paste one above. ") + string.Join("  ·  ", parts);
    }

    private async Task ShowTorrentsAsync()
    {
        if (OnlyMain("Torrents")) return;
        if (AllTabs.FirstOrDefault(t => t.Inner is TorrentPage) is { } open) { await ShowTabAsync(open); return; }
        try
        {
            var actions = new TorrentActions(AddTorrentAsync, PickTorrentAsync, RestartTorrentsAsync, TorrentStatus, TorrentHttp, ReadFeedsAsync, () => _whenDone, w => _whenDone = w, PlayTorrentAsync);
            await OpenInnerAsync(new TorrentPage(TorrentEngine, _settings, actions), "Torrents");
            if (!TorrentEngine.Running) await RestartTorrentsAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException) { StatusText.Text = $"The torrents cannot be read: {ex.Message}"; }
    }

    private async Task PlayTorrentAsync(string id, TorrentFileRow file)
    {
        var name = Path.GetFileName(file.Name.Replace('\\', '/'));
        if (Vlc.Program is not { } folder) { await NeedAsync(Vlc, name, () => PlayTorrentAsync(id, file)); return; }
        try
        {
            await OpenPlayerAsync(folder, await TorrentEngine.PlayAsync(id, file.Index), name, null, null);
            StatusText.Text = $"{name}: plays while it downloads. It waits when a piece has not arrived yet.";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or MonoTorrent.TorrentException or ArgumentException) { StatusText.Text = $"Could not play: {ex.Message}"; }
    }

    /// <summary>Voor RSS en blokkeerlijsten: langs dezelfde weg als de torrents, of niet.</summary>
    private HttpClient TorrentHttp()
    {
        if (!TorrentsAllowed) throw new IOException("The VPN is off. Nothing is fetched.");
        var http = VpnRoute.CreateHttpClient(_route);
        http.MaxResponseContentBufferSize = 200_000_000;
        return http;
    }

    private async Task PickTorrentAsync()
    {
        var dialog = new OpenFileDialog { Title = "Torrent file", Filter = "Torrents|*.torrent" };
        if (dialog.ShowDialog(this) == true) await AddTorrentAsync("", await File.ReadAllBytesAsync(dialog.FileName));
    }

    private async Task AddTorrentAsync(string magnet, byte[]? file)
    {
        if (OnlyMain("Torrents")) return;
        await ShowTorrentsAsync();
        var page = TorrentPageOpen;
        Action<SavedTorrent>? setup = null;
        if (_settings.Torrent.Choose)
        {
            if (file is null) setup = t => t.Choose = true; // De inhoud is nog niet bekend; de vraag komt later.
            else if (MonoTorrent.Torrent.TryLoad(file, out var torrent))
            {
                var ask = TorrentWindows.Choose(this, torrent, _settings.Torrent, _torrents!.Saved.Select(t => t.Label));
                if (ask is null) return;
                setup = ask;
            }
        }
        var problem = await TorrentEngine.AddAsync(magnet, file, setup);
        if (problem is null && !TorrentEngine.Running) await RestartTorrentsAsync();
        if (page is null) return;
        await page.RefreshAsync();
        if (problem is not null) page.Say(problem);
    }

    /// <summary>Haalt de RSS-kanalen op en voegt toe wat past.</summary>
    private async Task ReadFeedsAsync()
    {
        if (_feedsBusy) return;
        (_feedsBusy, _feedsRead) = (true, DateTime.UtcNow);
        try
        {
            using var http = TorrentHttp();
            foreach (var feed in _settings.Torrent.Feeds.ToList())
            {
                try
                {
                    var items = FeedItem.Parse(new MemoryStream(await http.GetByteArrayAsync(feed.Url)));
                    foreach (var item in items.Where(i => feed.Auto && i.Fits(feed.Want, feed.Avoid) && !feed.Seen.Contains(i.Link)))
                    {
                        if (await AddFeedItemAsync(http, item, feed.Label) is { } problem) Log.Warn(Log.Problem, $"RSS: {problem}");
                        feed.Seen.Add(item.Link);
                    }
                    if (feed.Seen.Count > 1000) feed.Seen.RemoveRange(0, feed.Seen.Count - 1000);
                    TorrentWindows.FeedItems[feed] = items;
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException or System.Xml.XmlException or InvalidOperationException or UriFormatException) { TorrentPageOpen?.Say($"RSS {feed.Url}: {ex.Message}"); }
            }
            _settings.Save();
            if (TorrentEngine.Any && !TorrentEngine.Running) await RestartTorrentsAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { TorrentPageOpen?.Say(ex.Message); }
        finally { _feedsBusy = false; }
    }

    private async Task<string?> AddFeedItemAsync(HttpClient http, FeedItem item, string label)
    {
        if (item.Link.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase)) return await TorrentEngine.AddAsync(item.Link, null, t => t.Label = label);
        var data = await http.GetByteArrayAsync(item.Link);
        return data.Length > 20_000_000 ? "This torrent file is too large." : await TorrentEngine.AddAsync("", data, t => t.Label = label);
    }
}

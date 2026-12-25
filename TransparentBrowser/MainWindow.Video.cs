using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Net.Http;
using System.Windows;

namespace TransparentBrowser;

// "Video opslaan" in het rechtermuismenu. De video gaat rechtstreeks versleuteld naar Bestanden.
public partial class MainWindow
{
    private static void NoteVideo(BrowserTab tab, CoreWebView2WebResourceResponseReceivedEventArgs args)
    {
        if (tab.IsClosed || tab.ForTool || args.Request.Method != "GET") return;
        var headers = args.Response.Headers;
        string Head(string name) => headers.Contains(name) ? headers.GetHeader(name) : "";
        if (FoundVideo.From(args.Request.Uri, args.Response.StatusCode, Head("Content-Type"), Head("Content-Length"), Head("Content-Range")) is not { } video) return;
        tab.Videos.RemoveAll(v => v.Url == video.Url);
        tab.Videos.Add(video);
        if (tab.Videos.Count > 40) tab.Videos.RemoveAt(0);
    }

    private void OfferVideo(BrowserTab tab, CoreWebView2 core, CoreWebView2ContextMenuRequestedEventArgs args)
    {
        if (!IsWebUri(core.Source) || StartPage.Is(core.Source)) return;
        var target = args.ContextMenuTarget;
        bool onVideo = target.Kind is CoreWebView2ContextMenuTargetKind.Video;
        // Veel sites leggen iets over hun speler; daarom telt ook wat de pagina ophaalde.
        var found = tab.Videos.AsEnumerable().Reverse().ToList();
        if (onVideo && target.HasSourceUri && IsWebUri(target.SourceUri) && found.All(v => v.Url != target.SourceUri)) found.Insert(0, new(target.SourceUri, VideoKind.File, 0));
        else if (onVideo && target.HasSourceUri && found.FindIndex(v => v.Url == target.SourceUri) is > 0 and var at) { var chosen = found[at]; found.RemoveAt(at); found.Insert(0, chosen); }
        if (found.Count == 0 && !onVideo) return;
        var environment = core.Environment;
        var menu = environment.CreateContextMenuItem("Video opslaan", null, CoreWebView2ContextMenuItemKind.Submenu);
        foreach (var video in found.Take(8))
        {
            var name = Path.GetFileName(new Uri(video.Url).AbsolutePath);
            var text = $"{(video.Kind == VideoKind.Playlist ? "Stream" : "Bestand")}: {(name.Length > 45 ? name[..45] + "…" : name)}{(video.Size > 0 ? $" ({FileKinds.SizeText(video.Size)})" : "")}";
            var item = environment.CreateContextMenuItem(text.Replace("&", "&&"), null, CoreWebView2ContextMenuItemKind.Command);
            var title = tab.Title;
            item.CustomItemSelected += (_, _) => Dispatcher.InvokeAsync(() => SaveVideoAsync(core, video, title));
            menu.Children.Add(item);
        }
        if (found.Count == 0)
        {
            var none = environment.CreateContextMenuItem("Niet mogelijk: beveiligd of niet herkend", null, CoreWebView2ContextMenuItemKind.Command);
            none.IsEnabled = false;
            menu.Children.Add(none);
        }
        args.MenuItems.Insert(0, menu);
    }

    /// <summary>Haalt op zoals de pagina het deed: zelfde weg, zelfde cookies.</summary>
    private async Task<HttpClient> VideoHttpAsync(CoreWebView2 core, string url)
    {
        if (_settings.VpnEnabled && _route is null) throw new IOException("De VPN staat aan maar is niet verbonden. Er wordt niets opgehaald.");
        var page = new Uri(core.Source);
        var http = VpnRoute.CreateHttpClient(_route);
        http.Timeout = TimeSpan.FromHours(12);
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", core.Settings.UserAgent);
        http.DefaultRequestHeaders.TryAddWithoutValidation("Referer", page.GetLeftPart(UriPartial.Authority) + "/");
        http.DefaultRequestHeaders.TryAddWithoutValidation("Origin", page.GetLeftPart(UriPartial.Authority));
        _cookiesFor = (new Uri(url).Host, string.Join("; ", (await core.CookieManager.GetCookiesAsync(url)).Select(c => $"{c.Name}={c.Value}")));
        return http;
    }

    private (string Host, string Text) _cookiesFor;

    private async Task SaveVideoAsync(CoreWebView2 core, FoundVideo video, string title)
    {
        using var stop = new CancellationTokenSource();
        ActiveDownload? active = null;
        try
        {
            var page = core.Source;
            // Een site mag FreeW3 niet laten rondkijken in je thuisnetwerk.
            bool Allowed(Uri uri) => !Firewall.IsLocal(uri.IdnHost) || uri.Host == new Uri(page).Host;
            var from = new Uri(page).Host;
            using var http = await VideoHttpAsync(core, video.Url);
            var (cookieHost, cookies) = _cookiesFor;
            HttpRequestMessage Ask(Uri uri) { if (!Allowed(uri)) throw new IOException($"Geweigerd: de video staat op {uri.Host}."); var r = new HttpRequestMessage(HttpMethod.Get, uri); if (cookies.Length > 0 && uri.Host == cookieHost) r.Headers.TryAddWithoutValidation("Cookie", cookies); return r; }
            async Task<(string Text, Uri Home)> ReadAsync(string url)
            {
                AddTraffic($"BROWSER  GET     {url}");
                using var answer = await http.SendAsync(Ask(new Uri(url)), stop.Token);
                answer.EnsureSuccessStatusCode();
                var text = await answer.Content.ReadAsStringAsync(stop.Token);
                return StreamList.IsList(text) ? (text, answer.RequestMessage?.RequestUri ?? new Uri(url)) : throw new InvalidDataException("Dit is geen stream die FreeW3 kent.");
            }
            async Task KeepAsync(Stream data, string name)
            {
                var stored = await Files.AddAsync(data, name, from, stop.Token);
                ShowDownloaded(stored);
            }
            void Begin(string name) { active = new ActiveDownload(name, stop.Cancel); _active.Add(active); ShowFileCount(); StatusText.Text = $"Video opslaan: {name}"; }

            if (video.Kind == VideoKind.File)
            {
                using var answer = await http.SendAsync(Ask(new Uri(video.Url)), HttpCompletionOption.ResponseHeadersRead, stop.Token);
                answer.EnsureSuccessStatusCode();
                AddTraffic($"BROWSER  GET     {video.Url}");
                var kind = answer.Content.Headers.ContentType?.MediaType ?? "";
                if (kind.StartsWith("text/") || kind.Contains("json")) throw new InvalidDataException("De site gaf geen video terug.");
                var end = Path.GetExtension(new Uri(video.Url).AbsolutePath).ToLowerInvariant();
                Begin(StreamList.NameFor(title, FileKinds.Of("x" + end) == FileKind.Media ? end : kind == "video/webm" ? ".webm" : ".mp4"));
                long total = answer.Content.Headers.ContentLength ?? 0;
                await using var data = new CountingStream(await answer.Content.ReadAsStreamAsync(stop.Token), have => Dispatcher.InvokeAsync(() => active!.Text = total > 0 ? $"{100 * have / total}% van {FileKinds.SizeText(total)}" : FileKinds.SizeText(have)));
                await KeepAsync(data, active!.Name);
                return;
            }

            var (text, home) = await ReadAsync(video.Url);
            var variants = StreamList.Variants(text, home);
            var sound = "";
            if (variants.Count > 0)
            {
                var chosen = variants.Count == 1 ? variants[0] : AskQuality(variants);
                if (chosen is null) return;
                sound = chosen.Audio;
                (text, home) = await ReadAsync(chosen.Url);
            }
            async Task StreamAsync(string list, Uri at, string extra)
            {
                var (parts, mp4) = StreamList.Parts(list, at);
                if (active is not null) { _active.Remove(active); active = null; }
                Begin(StreamList.NameFor(title + extra, mp4 ? extra.Length > 0 ? ".m4a" : ".mp4" : extra.Length > 0 ? ".aac" : ".ts"));
                await using var data = new PartsStream(http, parts, Allowed, (done, size) => Dispatcher.InvokeAsync(() => { if (active is not null) active.Text = $"stuk {done} van {parts.Count}, {FileKinds.SizeText(size)}"; }), stop.Token);
                await KeepAsync(data, active!.Name);
            }
            await StreamAsync(text, home, "");
            if (sound.Length == 0) return;
            var (audio, audioHome) = await ReadAsync(sound);
            await StreamAsync(audio, audioHome, " (geluid)");
            StatusText.Text = "Deze site bewaart beeld en geluid apart. Je vindt ze als twee bestanden bij Bestanden.";
        }
        catch (OperationCanceledException) { StatusText.Text = "Video opslaan gestopt."; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or FormatException or KeyNotFoundException or UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException or System.Security.Cryptography.CryptographicException)
        {
            StatusText.Text = $"Video opslaan lukte niet: {ex.Message}";
        }
        finally
        {
            if (active is not null) _active.Remove(active);
            ShowFileCount();
        }
    }

    private StreamVariant? AskQuality(List<StreamVariant> variants)
    {
        StreamVariant? chosen = null;
        var list = new System.Windows.Controls.StackPanel { Margin = new Thickness(18) };
        var window = new Window { Title = "Welke kwaliteit?", Owner = this, Icon = Icon, Width = 320, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = list };
        foreach (var variant in variants)
        {
            var button = new System.Windows.Controls.Button { Content = $"{variant}", HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 6), IsDefault = variant == variants[0] };
            button.Click += (_, _) => { chosen = variant; window.Close(); };
            list.Children.Add(button);
        }
        list.Children.Add(new System.Windows.Controls.Button { Content = "Annuleren", IsCancel = true, HorizontalAlignment = HorizontalAlignment.Stretch });
        window.ShowDialog();
        return chosen;
    }

    private sealed class CountingStream(Stream inner, Action<long> progress) : Stream
    {
        private long _have, _told;
        private int Told(int read) { _have += read; if (_have - _told > 500_000) { _told = _have; progress(_have); } return read; }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) => Told(await inner.ReadAsync(buffer, token));
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token) => ReadAsync(buffer.AsMemory(offset, count), token).AsTask();
        public override int Read(byte[] buffer, int offset, int count) => Told(inner.Read(buffer, offset, count));
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException(); public override long Position { get => _have; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
    }
}

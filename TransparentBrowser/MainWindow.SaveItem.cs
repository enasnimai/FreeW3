using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace TransparentBrowser;

// "Save image as", "Save link as" en hetzelfde voor geluid en video: rechtstreeks versleuteld naar Files, zonder venster van Windows.
public partial class MainWindow
{
    private void OfferSaving(BrowserTab tab, CoreWebView2 core, CoreWebView2ContextMenuRequestedEventArgs args)
    {
        if (!_settings.Container) return;
        var target = args.ContextMenuTarget;
        for (int i = 0; i < args.MenuItems.Count; i++)
        {
            var item = args.MenuItems[i];
            if (!item.Name.StartsWith("save", StringComparison.OrdinalIgnoreCase)) continue;
            bool link = item.Name.Contains("link", StringComparison.OrdinalIgnoreCase);
            // De engine noemt "Save image as" ook "saveAs". Gaat het over de pagina zelf, dan vraagt KeepPage hoe.
            if (!link && target.Kind is not (CoreWebView2ContextMenuTargetKind.Image or CoreWebView2ContextMenuTargetKind.Audio or CoreWebView2ContextMenuTargetKind.Video)) continue;
            var url = link ? target.HasLinkUri ? target.LinkUri : "" : SourceOf(target);
            var spot = args.Location;
            bool image = !link && target.Kind == CoreWebView2ContextMenuTargetKind.Image;
            var own = core.Environment.CreateContextMenuItem(item.Label, null, CoreWebView2ContextMenuItemKind.Command);
            own.CustomItemSelected += (_, _) => Dispatcher.InvokeAsync(async () => await SaveItemAsync(tab, core, url.Length > 0 || link ? url : await SourceAtAsync(core, spot), image));
            args.MenuItems.RemoveAt(i);
            args.MenuItems.Insert(i, own);
        }
    }

    /// <summary>De engine zegt bij een foto soms dat er geen adres is (HasSourceUri), terwijl het er wel staat.</summary>
    private static string SourceOf(CoreWebView2ContextMenuTarget target)
    {
        try { return target.SourceUri ?? ""; }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or ArgumentException) { return ""; }
    }

    /// <summary>Geeft de engine het echt niet, dan vragen we de pagina wat er op die plek staat.</summary>
    private static async Task<string> SourceAtAsync(CoreWebView2 core, System.Drawing.Point spot)
    {
        try { return JsonSerializer.Deserialize<string>(await core.ExecuteScriptAsync($"(()=>{{const e=document.elementFromPoint({spot.X}/devicePixelRatio,{spot.Y}/devicePixelRatio);return e&&/^(IMG|VIDEO|AUDIO|INPUT)$/.test(e.tagName)&&(e.currentSrc||e.src)||''}})()")) ?? ""; }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or ArgumentException or JsonException) { return ""; }
    }

    private async Task SaveItemAsync(BrowserTab tab, CoreWebView2 core, string url, bool image)
    {
        if (tab.IsClosed) return;
        try
        {
            var page = Uri.TryCreate(core.Source, UriKind.Absolute, out var at) ? at : new Uri("https://freew3.invalid/");
            if ((InPage(url) ? await EvaluateAsync(core, url) : image ? await LoadedAsync(core, url) : null) is { } loaded)
            {
                var (type, data) = loaded;
                // Zonder eigen adres: een gewone naam met het juiste einde.
                var place = IsWebUri(url) ? url : $"https://{(page.Host.Length > 0 ? page.Host : "freew3.invalid")}/{(type.StartsWith("image/") ? "image" : "file")}{EndOf(type)}";
                await StoreAsync(tab, Named(place, type, new(StringComparer.OrdinalIgnoreCase) { ["content-length"] = data.Length.ToString() }), holds: false, (_, active, _) => { active.Enter(TransferPhase.Busy); return Task.FromResult<Stream>(new MemoryStream(data)); });
                return;
            }
            if (!IsWebUri(url)) { StatusText.Text = "FreeW3 cannot save this kind of address."; return; }
            if (_settings.VpnEnabled && _route is null) { StatusText.Text = "Not downloaded: the VPN is on but not connected."; return; }
            using var http = ItemHttp(page);
            using var first = new CancellationTokenSource();
            HttpResponseMessage answer;
            // Meteen in de lijst: wissel je intussen van VPN, dan stopt ook dit.
            var waiting = new ActiveDownload(new DownloadAnswer(url, "GET", 200, new Dictionary<string, string>()).Name, first.Cancel) { Source = url, Inside = true, EngineGone = first.Cancel };
            BeginActive(waiting);
            StatusText.Text = $"Downloading: {waiting.Name}";
            try
            {
                first.CancelAfter(TimeSpan.FromSeconds(60));
                answer = await FetchAsync(http, core, new Uri(url), page, first.Token);
                first.CancelAfter(Timeout.Infinite);
                if (first.IsCancellationRequested) { answer.Dispose(); throw new OperationCanceledException(); }
            }
            finally { EndActive(waiting); }
            using (answer)
            {
                var headers = answer.Headers.Concat(answer.Content.Headers).GroupBy(h => h.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => string.Join(", ", g.First().Value), StringComparer.OrdinalIgnoreCase);
                await StoreAsync(tab, Named(answer.RequestMessage!.RequestUri!.AbsoluteUri, answer.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? "", headers), holds: false, async (gate, active, stop) => { active.Enter(TransferPhase.Busy); return new PausableStream(await answer.Content.ReadAsStreamAsync(stop), gate); });
            }
        }
        catch (OperationCanceledException) { StatusText.Text = "Download stopped, or the server did not answer."; }
        catch (Exception ex) when (ex is IOException or HttpRequestException or InvalidDataException or InvalidOperationException or COMException or ArgumentException or JsonException or FormatException or KeyNotFoundException) { StatusText.Text = $"Could not download: {ex.Message}"; }
    }

    /// <summary>Zegt de server geen einde (.png, .html), dan komt dat uit het soort bestand. Anders weet FreeW3 later niet hoe het open moet.</summary>
    private static DownloadAnswer Named(string url, string type, Dictionary<string, string> headers)
    {
        var plain = new DownloadAnswer(url, "GET", 200, headers);
        if (Path.GetExtension(plain.Name).Length == 0 && EndOf(type) is { Length: > 0 } end) headers["content-disposition"] = $"attachment; filename*=utf-8''{Uri.EscapeDataString(plain.Name + end)}";
        return plain;
    }

    /// <summary>Langs de poortwachter, net als de pagina zelf: die kijkt waar een naam echt uitkomt, en kent de VPN. Loopt die niet, dan kijken we hier zelf.</summary>
    private HttpClient ItemHttp(Uri page)
    {
        var road = _gate is { } gate ? new VpnRoute("socks5", "127.0.0.1", gate.Port) : _route;
        if (road is not null) { var http = VpnRoute.CreateHttpClient(road, redirect: false); http.Timeout = Timeout.InfiniteTimeSpan; return http; }
        // Een gewone naam die plots thuis uitkomt, is verdacht, ook al is het de site van de pagina zelf. Enkel wat jij zelf thuis opende, mag.
        var home = page.IdnHost;
        bool mine = Firewall.IsLocal(home) || _settings.HomeSites.Contains(home, StringComparer.OrdinalIgnoreCase);
        return new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseProxy = false,
            ConnectCallback = async (context, stop) =>
            {
                var found = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, stop);
                if (!(mine && context.DnsEndPoint.Host.Equals(home, StringComparison.OrdinalIgnoreCase)) && found.Any(a => Firewall.IsLocal(a.ToString()))) throw new IOException($"Denied: {context.DnsEndPoint.Host} is on your home network.");
                var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp) { NoDelay = true };
                try { await socket.ConnectAsync(found, context.DnsEndPoint.Port, stop); return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true); }
                catch { socket.Dispose(); throw; }
            }
        }) { Timeout = Timeout.InfiniteTimeSpan };
    }

    private static bool InPage(string url) => url.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || url.StartsWith("blob:", StringComparison.OrdinalIgnoreCase);

    private static string EndOf(string type) => type switch { "image/png" => ".png", "image/jpeg" => ".jpg", "image/gif" => ".gif", "image/webp" => ".webp", "image/avif" => ".avif", "image/svg+xml" => ".svg", "image/bmp" => ".bmp", "audio/mpeg" => ".mp3", "video/mp4" => ".mp4", "video/webm" => ".webm", "application/pdf" => ".pdf", "text/plain" => ".txt", "text/html" => ".html", _ => "" };

    /// <summary>Zelfde weg en zelfde aanmelding als de pagina. Cookies gaan per adres mee, ook na een omleiding, en nooit naar een andere site.</summary>
    private async Task<HttpResponseMessage> FetchAsync(HttpClient http, CoreWebView2 core, Uri url, Uri page, CancellationToken stop)
    {
        for (int hop = 0; hop < 10; hop++)
        {
            // Een site mag FreeW3 niet laten rondkijken in je thuisnetwerk.
            if (Firewall.IsLocal(url.IdnHost) && url.Host != page.Host) throw new IOException($"Denied: {url.Host} is on your home network.");
            var ask = new HttpRequestMessage(HttpMethod.Get, url);
            ask.Headers.TryAddWithoutValidation("User-Agent", core.Settings.UserAgent);
            if (IsWebUri(page.AbsoluteUri) && !(page.Scheme == "https" && url.Scheme == "http")) ask.Headers.TryAddWithoutValidation("Referer", page.GetLeftPart(UriPartial.Authority) + "/");
            var cookies = string.Join("; ", (await core.CookieManager.GetCookiesAsync(url.AbsoluteUri)).Select(c => $"{c.Name}={c.Value}"));
            if (cookies.Length > 0) ask.Headers.TryAddWithoutValidation("Cookie", cookies);
            AddTraffic($"BROWSER  GET     {url.AbsoluteUri}");
            _gate?.Asked(url.IdnHost); // Jij vroeg dit, de engine niet.
            var answer = await http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, stop);
            if (answer.StatusCode is HttpStatusCode.OK) return answer;
            var next = (int)answer.StatusCode is 301 or 302 or 303 or 307 or 308 && answer.Headers.Location is { } to ? new Uri(url, to) : null;
            var code = (int)answer.StatusCode;
            answer.Dispose();
            if (next is null || !IsWebUri(next.AbsoluteUri) || url.Scheme == "https" && next.Scheme != "https") throw new IOException(next is null ? $"the server answered {code}." : "the server sent FreeW3 to an address that is not safe.");
            url = next;
        }
        throw new IOException("the server keeps sending FreeW3 to another address.");
    }

    /// <summary>De foto zoals ze al in de pagina staat, dus zonder ze nog eens op te halen. Null als de engine ze niet meer heeft.</summary>
    private static async Task<(string Type, byte[] Data)?> LoadedAsync(CoreWebView2 core, string url)
    {
        try
        {
            using var _ = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Page.enable", "{}"));
            using var tree = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Page.getResourceTree", "{}"));
            if (Look(tree.RootElement.GetProperty("frameTree")) is not { } found) return null;
            using var answer = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Page.getResourceContent", JsonSerializer.Serialize(new { frameId = found.Frame, url })));
            var content = answer.RootElement.GetProperty("content").GetString()!;
            var data = answer.RootElement.GetProperty("base64Encoded").GetBoolean() ? Convert.FromBase64String(content) : System.Text.Encoding.UTF8.GetBytes(content);
            return data.Length == 0 ? null : (found.Type, data);
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or ArgumentException or JsonException or FormatException or KeyNotFoundException) { return null; }

        (string Frame, string Type)? Look(JsonElement part)
        {
            var frame = part.GetProperty("frame");
            var id = frame.GetProperty("id").GetString()!;
            if (frame.GetProperty("url").GetString() == url && frame.TryGetProperty("mimeType", out var own) && own.GetString()!.StartsWith("image/")) return (id, own.GetString()!);
            foreach (var resource in part.GetProperty("resources").EnumerateArray())
                if (resource.GetProperty("url").GetString() == url && resource.GetProperty("mimeType").GetString() is { } type && type.StartsWith("image/")) return (id, type);
            if (part.TryGetProperty("childFrames", out var inner))
                foreach (var child in inner.EnumerateArray()) if (Look(child) is { } hit) return hit;
            return null;
        }
    }

    /// <summary>Wat enkel in de pagina zelf bestaat (data: en blob:), leest de pagina voor.</summary>
    private static async Task<(string Type, byte[] Data)> EvaluateAsync(CoreWebView2 core, string url)
    {
        if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            int comma = url.IndexOf(',');
            if (comma < 0) throw new InvalidDataException("the image is not complete.");
            var about = url[5..comma];
            var type = about.Split(';')[0].Trim().ToLowerInvariant();
            return (type.Length == 0 ? "text/plain" : type, about.EndsWith(";base64", StringComparison.OrdinalIgnoreCase) ? Convert.FromBase64String(Uri.UnescapeDataString(url[(comma + 1)..])) : System.Text.Encoding.UTF8.GetBytes(Uri.UnescapeDataString(url[(comma + 1)..])));
        }
        var script = $"fetch({JsonSerializer.Serialize(url)}).then(r=>r.blob()).then(b=>new Promise((ok,no)=>{{const f=new FileReader();f.onload=()=>ok(f.result);f.onerror=no;f.readAsDataURL(b)}}))";
        using var answer = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new { expression = script, awaitPromise = true, returnByValue = true })));
        if (!answer.RootElement.GetProperty("result").TryGetProperty("value", out var value) || value.GetString() is not { } text || !text.StartsWith("data:")) throw new InvalidDataException("the page does not hand it over.");
        return await EvaluateAsync(core, text);
    }
}

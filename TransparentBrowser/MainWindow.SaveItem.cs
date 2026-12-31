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
            if (!item.Name.StartsWith("save", StringComparison.OrdinalIgnoreCase) || item.Name.Equals("saveAs", StringComparison.OrdinalIgnoreCase)) continue;
            bool link = item.Name.Contains("link", StringComparison.OrdinalIgnoreCase);
            var url = link ? target.HasLinkUri ? target.LinkUri : "" : target.HasSourceUri ? target.SourceUri : "";
            if (url.Length == 0) continue;
            bool image = !link && target.Kind == CoreWebView2ContextMenuTargetKind.Image;
            var own = core.Environment.CreateContextMenuItem(item.Label, null, CoreWebView2ContextMenuItemKind.Command);
            own.CustomItemSelected += (_, _) => Dispatcher.InvokeAsync(() => SaveItemAsync(tab, core, url, image));
            args.MenuItems.RemoveAt(i);
            args.MenuItems.Insert(i, own);
        }
    }

    private async Task SaveItemAsync(BrowserTab tab, CoreWebView2 core, string url, bool image)
    {
        if (tab.IsClosed) return;
        try
        {
            var page = Uri.TryCreate(core.Source, UriKind.Absolute, out var at) ? at : new Uri("https://freew3.invalid/");
            if (InPage(url) || image && await LoadedAsync(core, url) is not null)
            {
                var (type, data) = InPage(url) ? await EvaluateAsync(core, url) : (await LoadedAsync(core, url))!.Value;
                // Zonder eigen adres: een gewone naam met het juiste einde.
                var place = IsWebUri(url) ? url : $"https://{(page.Host.Length > 0 ? page.Host : "freew3.invalid")}/{(type.StartsWith("image/") ? "image" : "file")}{EndOf(type)}";
                await StoreAsync(tab, new DownloadAnswer(place, "GET", 200, new Dictionary<string, string> { ["content-type"] = type, ["content-length"] = data.Length.ToString() }), holds: false, (_, active, _) => { active.Enter(TransferPhase.Busy); return Task.FromResult<Stream>(new MemoryStream(data)); });
                return;
            }
            if (!IsWebUri(url)) { StatusText.Text = "FreeW3 cannot save this kind of address."; return; }
            if (_settings.VpnEnabled && _route is null) { StatusText.Text = "Not downloaded: the VPN is on but not connected."; return; }
            using var http = VpnRoute.CreateHttpClient(_route, redirect: false);
            http.Timeout = Timeout.InfiniteTimeSpan;
            using var first = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            StatusText.Text = "Downloading…";
            using var answer = await FetchAsync(http, core, new Uri(url), page, first.Token);
            var headers = answer.Headers.Concat(answer.Content.Headers).GroupBy(h => h.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => string.Join(", ", g.First().Value), StringComparer.OrdinalIgnoreCase);
            var found = new DownloadAnswer(answer.RequestMessage!.RequestUri!.AbsoluteUri, "GET", 200, headers);
            if (Path.GetExtension(found.Name).Length == 0 && EndOf(answer.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? "") is { Length: > 0 } end) headers["content-disposition"] = $"attachment; filename*=utf-8''{Uri.EscapeDataString(found.Name + end)}";
            await StoreAsync(tab, new DownloadAnswer(answer.RequestMessage!.RequestUri!.AbsoluteUri, "GET", 200, headers), holds: false, async (gate, active, stop) => { active.Enter(TransferPhase.Busy); return new PausableStream(await answer.Content.ReadAsStreamAsync(stop), gate); });
        }
        catch (OperationCanceledException) { StatusText.Text = "Could not download: the server did not answer."; }
        catch (Exception ex) when (ex is IOException or HttpRequestException or InvalidDataException or InvalidOperationException or COMException or ArgumentException or JsonException or FormatException or KeyNotFoundException) { StatusText.Text = $"Could not download: {ex.Message}"; }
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

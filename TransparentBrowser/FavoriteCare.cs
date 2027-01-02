using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

public enum LinkState { Works, Moved, Gone, Unsure }

/// <param name="Target">Het nieuwe adres bij Moved.</param>
public sealed record LinkResult(LinkState State, string Text, string? Target = null);

/// <summary>Dubbele favorieten vinden en nakijken of de pagina's nog bestaan.</summary>
public static partial class FavoriteCare
{
    public const string Inactive = "Inactive";

    /// <summary>Twee adressen met dezelfde sleutel openen dezelfde pagina: http of https, www, een schuine streep en volgcodes tellen niet.</summary>
    public static string Key(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return url;
        var host = uri.IdnHost.ToLowerInvariant();
        if (host.StartsWith("www.")) host = host[4..];
        var query = string.Join('&', uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Where(p => !Tracker().IsMatch(p)));
        var part = uri.Fragment.StartsWith("#/") || uri.Fragment.StartsWith("#!") ? uri.Fragment : ""; // Bij sommige sites is dat de pagina zelf.
        return $"{host}{(uri.IsDefaultPort ? "" : $":{uri.Port}")}{uri.AbsolutePath.TrimEnd('/')}{(query.Length > 0 ? "?" + query : "")}{part}";
    }

    /// <summary>Welke weg mogen; met een andere VPN is het een andere favoriet. Per pagina blijft de beste staan, bij voorkeur https en in een map.</summary>
    public static List<Favorite> Doubles(IEnumerable<Favorite> favorites, IReadOnlyDictionary<string, string> vpns) => favorites.Select((f, at) => (f, at)).GroupBy(x => (Key(x.f.Url), VpnBook.For(x.f, vpns))).Where(g => g.Count() > 1)
        .SelectMany(g => g.OrderBy(x => x.f.Folder == Inactive || x.f.Folder.StartsWith(Inactive + "/")).ThenByDescending(x => x.f.Folder.Length > 0).ThenByDescending(x => x.f.Url.StartsWith("https:")).ThenBy(x => x.at).Skip(1)).Select(x => x.f).ToList();

    public static string InactiveOf(string folder) => IsInactive(folder) ? folder : folder.Length == 0 ? Inactive : $"{Inactive}/{folder}";
    public static bool IsInactive(string folder) => folder == Inactive || folder.StartsWith(Inactive + "/");

    /// <summary>Vraagt elke pagina op zonder je cookies. Alleen het begin van het antwoord telt; de inhoud laden we niet.</summary>
    public static async Task<Dictionary<string, LinkResult>> CheckAsync(HttpClient http, IReadOnlyCollection<string> urls, IProgress<int> progress, CancellationToken stop)
    {
        var results = new Dictionary<string, LinkResult>();
        int done = 0;
        // Per site na elkaar, zodat we niemand bestoken; verschillende sites tegelijk.
        await Parallel.ForEachAsync(urls.Distinct().GroupBy(u => new Uri(u).Host), new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = stop }, async (site, cancel) =>
        {
            foreach (var url in site)
            {
                var result = await LookAsync(http, url, cancel);
                lock (results) { results[url] = result; progress.Report(++done); }
            }
        });
        // Is alles onbereikbaar, dan ligt het aan deze pc en niet aan de sites.
        if (results.Count > 0 && results.Values.All(r => r.State is LinkState.Gone or LinkState.Unsure && r.Text.StartsWith("No"))) foreach (var url in results.Keys.ToList()) results[url] = new(LinkState.Unsure, "No connection");
        return results;
    }

    private static async Task<LinkResult> LookAsync(HttpClient http, string start, CancellationToken stop)
    {
        if (Risky().IsMatch(start)) return new(LinkState.Unsure, "Not checked: opening it could change something");
        var url = new Uri(start);
        bool lasting = true;
        try
        {
            for (int step = 0; step < 8; step++)
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(TimeSpan.FromSeconds(20));
                using var ask = new HttpRequestMessage(HttpMethod.Get, url);
                ask.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36 Edg/143.0.0.0");
                ask.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,*/*;q=0.8");
                ask.Headers.TryAddWithoutValidation("Accept-Language", "en;q=0.8,*;q=0.5");
                using var answer = await http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, limit.Token);
                int code = (int)answer.StatusCode;
                if (code is 301 or 302 or 303 or 307 or 308 && answer.Headers.Location is { } next)
                {
                    if (code is not (301 or 308)) lasting = false;
                    url = new Uri(url, next);
                    if (url.Scheme is not ("http" or "https")) return new(LinkState.Unsure, "Leads to something that is not a web page");
                    // Een site mag ons niet laten aankloppen bij toestellen thuis. Wat je zelf bewaarde, mag wel.
                    if (Firewall.IsLocal(url.Host) && !Firewall.IsLocal(new Uri(start).Host)) return new(LinkState.Unsure, "Leads to a device on your home network; not followed");
                    continue;
                }
                return Judge(new Uri(start), url, code, lasting);
            }
            return new(LinkState.Unsure, "Keeps redirecting");
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { return new(LinkState.Unsure, "No answer in time"); }
        catch (HttpRequestException ex) when (ex.InnerException is SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData } || ex.HttpRequestError == HttpRequestError.NameResolutionError) { return new(LinkState.Gone, "No such site any more"); }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.SecureConnectionError) { return new(LinkState.Unsure, "The certificate is not in order"); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UriFormatException or InvalidOperationException) { return new(LinkState.Unsure, "No connection with this site now"); }
    }

    public static LinkResult Judge(Uri start, Uri end, int code, bool lasting)
    {
        if (code is 404 or 410) return new(LinkState.Gone, $"Gone: the site says {code}");
        if (code == 401) return new(LinkState.Works, "Works, asks you to sign in");
        if (code is < 200 or >= 300) return new(LinkState.Unsure, code is 403 or 429 or 503 ? $"The site refuses a check ({code}). Open it to see" : $"The site responds with {code}");
        if (Key(start.AbsoluteUri) == Key(end.AbsoluteUri)) return start.Scheme == "http" && end.Scheme == "https" && lasting ? new(LinkState.Moved, "Works, now with https", end.AbsoluteUri) : new(LinkState.Works, "Works");
        if (start.AbsolutePath.Trim('/').Length > 0 && end.AbsolutePath.Trim('/').Length == 0) return new(LinkState.Unsure, "Now leads to a front page; the page itself may be gone");
        return lasting && end.Scheme == "https" && !Personal().IsMatch(end.PathAndQuery) ? new(LinkState.Moved, $"Moved to {end.Host}{end.AbsolutePath}", end.AbsoluteUri) : new(LinkState.Works, "Works");
    }

    [GeneratedRegex("^(utm_[a-z]+|fbclid|gclid|msclkid|mc_[ce]id|igshid)=", RegexOptions.IgnoreCase)]
    private static partial Regex Tracker();
    [GeneratedRegex(@"log-?out|sign-?out|unsubscribe|uitschrijven|afmelden|[?&/](delete|remove|confirm|cancel)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Risky();
    /// <summary>Aanmeldpagina's en eenmalige codes horen niet in een favoriet.</summary>
    [GeneratedRegex(@"login|sign-?in|consent|session|token|[?&](code|state|sid)=", RegexOptions.IgnoreCase)]
    private static partial Regex Personal();
}

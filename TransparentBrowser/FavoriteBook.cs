using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

/// <summary>Mappen en volgorde van favorieten, en het bestand waarmee browsers ze uitwisselen.</summary>
public static partial class FavoriteBook
{
    public const char Separator = '/';

    /// <summary>"Werk / Linux/" → "Werk/Linux"</summary>
    public static string CleanFolder(string folder) => string.Join(Separator, folder.Split(Separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    /// <returns>Het volledige webadres, of null als het er geen is. Andere soorten, zoals javascript:, zijn niet welkom.</returns>
    public static string? CleanUrl(string url)
    {
        url = url.Trim();
        if (!url.Contains("://")) url = "https://" + url;
        return !url.Contains(' ') && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Host.Length > 0 ? uri.OriginalString : null;
    }

    public static List<string> Folders(IEnumerable<Favorite> favorites) => favorites.Select(f => f.Folder).Where(f => f.Length > 0)
        .SelectMany(f => { var parts = f.Split(Separator); return Enumerable.Range(1, parts.Length).Select(n => string.Join(Separator, parts[..n])); }).Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>De mappen vlak onder deze map, in de volgorde waarin ze voor het eerst voorkomen.</summary>
    public static List<string> SubFolders(IEnumerable<Favorite> favorites, string folder)
    {
        var start = folder.Length == 0 ? "" : folder + Separator;
        return favorites.Where(f => f.Folder.Length > start.Length && f.Folder.StartsWith(start, StringComparison.Ordinal)).Select(f => start + f.Folder[start.Length..].Split(Separator)[0]).Distinct().ToList();
    }

    public static string FolderName(string folder) => folder[(folder.LastIndexOf(Separator) + 1)..];

    /// <summary>Schuift elke gekozen favoriet één plaats op binnen zijn eigen map.</summary>
    public static void Move(List<Favorite> all, IReadOnlyCollection<Favorite> chosen, int step)
    {
        foreach (var favorite in step < 0 ? all.Where(chosen.Contains).ToList() : all.Where(chosen.Contains).Reverse().ToList())
        {
            int at = all.IndexOf(favorite), to = at + step;
            while (to >= 0 && to < all.Count && all[to].Folder != favorite.Folder) to += step;
            if (to < 0 || to >= all.Count || chosen.Contains(all[to])) continue;
            all.RemoveAt(at);
            all.Insert(to, favorite);
        }
    }

    // ---- Het bladwijzerbestand dat Edge, Chrome en Firefox lezen en schrijven ----

    public static string ToHtml(IReadOnlyCollection<Favorite> favorites)
    {
        var html = new StringBuilder("<!DOCTYPE NETSCAPE-Bookmark-file-1>\n<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">\n<TITLE>Bookmarks</TITLE>\n<H1>Bookmarks</H1>\n");
        void Write(string folder, string indent)
        {
            html.Append(indent).Append("<DL><p>\n");
            foreach (var sub in SubFolders(favorites, folder))
            {
                html.Append($"{indent}    <DT><H3>{WebUtility.HtmlEncode(FolderName(sub))}</H3>\n");
                Write(sub, indent + "    ");
            }
            foreach (var f in favorites.Where(f => f.Folder == folder)) html.Append($"{indent}    <DT><A HREF=\"{WebUtility.HtmlEncode(f.Url)}\">{WebUtility.HtmlEncode(f.Title)}</A>\n");
            html.Append(indent).Append("</DL><p>\n");
        }
        Write("", "");
        return html.ToString();
    }

    public static List<Favorite> FromHtml(string html)
    {
        var result = new List<Favorite>();
        var path = new Stack<string>();
        string? next = null;
        foreach (Match m in Pieces().Matches(html))
        {
            if (m.Groups["folder"].Success) next = Text(m.Groups["folder"].Value).Replace(Separator, '-');
            else if (m.Groups["open"].Success) { path.Push(next ?? ""); next = null; }
            else if (m.Groups["close"].Success) path.TryPop(out _);
            else if (CleanUrl(WebUtility.HtmlDecode(m.Groups["url"].Value)) is { } url && m.Groups["url"].Value.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                result.Add(new Favorite(Text(m.Groups["title"].Value) is { Length: > 0 } title ? title : url, url, CleanFolder(string.Join(Separator, path.Reverse()))));
        }
        return result;
    }

    private static string Text(string html) => WebUtility.HtmlDecode(Tag().Replace(html, "")).Trim();

    [GeneratedRegex("""<H3[^>]*>(?<folder>.*?)</H3>|(?<open><DL\b)|(?<close></DL>)|<A\b[^>]*?\bHREF\s*=\s*"(?<url>[^"]*)"[^>]*>(?<title>.*?)</A>""", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Pieces();
    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tag();
}

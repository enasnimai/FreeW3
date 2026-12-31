using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

/// <summary>Hoe een pagina bewaard wordt.</summary>
public enum PageFormat { Pdf, Html, Picture, Text, Original }

/// <summary>
/// Maakt van een bewaarde pagina (mhtml, zoals de engine die geeft) een gewoon html-bestand met alles erin: stijlen en foto's inbegrepen.
/// Dat opent in elke browser. Er zit geen script in, en het haalt nooit iets op van het internet.
/// </summary>
public static partial class PageArchive
{
    private const int Deepest = 4; // Kaders in kaders.
    private const string Rules = "default-src 'none'; img-src data:; media-src data:; font-src data:; style-src 'unsafe-inline'";

    private sealed record Part(string Type, string Place, byte[] Data)
    {
        public string Text => Encoding.UTF8.GetString(Data);
        public string Inline => $"data:{Type};base64,{Convert.ToBase64String(Data)}";
    }

    public static string Extension(PageFormat format) => format switch { PageFormat.Html => ".html", PageFormat.Picture => ".png", PageFormat.Text => ".txt", PageFormat.Pdf => ".pdf", _ => "" };

    public static string ToHtml(string mhtml)
    {
        var (parts, first) = Read(mhtml);
        return Page(first, parts, 0);
    }

    // ---- Lezen ----

    private static (Dictionary<string, Part> Parts, Part First) Read(string mhtml)
    {
        mhtml = mhtml.Replace("\r\n", "\n");
        var (head, _) = Split(mhtml);
        if (Boundary().Match(head.GetValueOrDefault("content-type", "")) is not { Success: true } found) throw new System.IO.InvalidDataException("The engine gave a page that FreeW3 cannot read.");
        var parts = new Dictionary<string, Part>(StringComparer.Ordinal);
        Part? first = null;
        foreach (var piece in mhtml.Split("\n--" + found.Groups[1].Value).Skip(1))
        {
            if (piece.StartsWith("--", StringComparison.Ordinal)) break;
            var (about, body) = Split(piece.TrimStart('\n'));
            var data = about.GetValueOrDefault("content-transfer-encoding", "").ToLowerInvariant() switch
            {
                "base64" => Convert.FromBase64String(body.Trim()),
                "quoted-printable" => Unquote(body),
                _ => Encoding.UTF8.GetBytes(body)
            };
            var type = about.GetValueOrDefault("content-type", "").Split(';')[0].Trim().ToLowerInvariant();
            var part = new Part(MediaType().IsMatch(type) ? type : "application/octet-stream", about.GetValueOrDefault("content-location", ""), data);
            first ??= part;
            if (part.Place.Length > 0) parts.TryAdd(part.Place, part);
            if (about.TryGetValue("content-id", out var id)) parts.TryAdd("cid:" + id.Trim('<', '>'), part);
        }
        return first is null ? throw new System.IO.InvalidDataException("The page is empty.") : (parts, first);
    }

    private static (Dictionary<string, string> Head, string Body) Split(string text)
    {
        int end = text.IndexOf("\n\n", StringComparison.Ordinal);
        var head = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in (end < 0 ? text : text[..end]).Replace("\n\t", " ").Replace("\n ", " ").Split('\n'))
            if (line.IndexOf(':') is > 0 and var at) head.TryAdd(line[..at].Trim(), line[(at + 1)..].Trim());
        return (head, end < 0 ? "" : text[(end + 2)..]);
    }

    private static byte[] Unquote(string text)
    {
        var data = new List<byte>(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '=') { if (text[i] < 128) data.Add((byte)text[i]); else data.AddRange(Encoding.UTF8.GetBytes(text[i].ToString())); continue; }
            if (i + 1 < text.Length && text[i + 1] == '\n') { i++; continue; }
            if (i + 2 < text.Length && Uri.IsHexDigit(text[i + 1]) && Uri.IsHexDigit(text[i + 2])) { data.Add(Convert.ToByte(text.Substring(i + 1, 2), 16)); i += 2; }
            else data.Add((byte)'=');
        }
        return [.. data];
    }

    // ---- Samenvoegen ----

    private static string Page(Part page, Dictionary<string, Part> parts, int depth)
    {
        var html = StyleBlock().Replace(page.Text, m => m.Groups[1].Value + Css(m.Groups[2].Value, page.Place, parts, 0) + "</style>");
        html = Tag().Replace(html, m => Element(m, page.Place, parts, depth));
        var own = $"<meta charset=\"utf-8\"><meta http-equiv=\"Content-Security-Policy\" content=\"{Rules}\">";
        var head = Head().Match(html);
        if (head.Success) return html.Insert(head.Index + head.Length, own);
        var type = Doctype().Match(html);
        return html.Insert(type.Success ? type.Length : 0, own);
    }

    private static string Element(Match m, string place, Dictionary<string, Part> parts, int depth)
    {
        var name = m.Groups[1].Value.ToLowerInvariant();
        if (name is "base" or "meta" or "script" && !m.Value.Contains("name=\"viewport\"", StringComparison.OrdinalIgnoreCase)) return "";
        if (!m.Groups[2].Success || m.Groups[2].Length == 0) return m.Value;
        var values = Attribute().Matches(m.Groups[2].Value).Select(a => (Name: a.Groups[1].Value, Value: a.Groups[2].Success ? WebUtility.HtmlDecode(a.Groups[2].Value) : null)).ToList();
        string Get(string key) => values.FirstOrDefault(v => v.Name.Equals(key, StringComparison.OrdinalIgnoreCase)).Value ?? "";
        if (name == "link")
        {
            if (!Get("rel").Split(' ').Contains("stylesheet", StringComparer.OrdinalIgnoreCase) || Find(Get("href"), place, parts) is not { } sheet) return "";
            var media = Get("media");
            return $"<style{(media.Length > 0 ? $" media=\"{Quote(media)}\"" : "")}>{Css(sheet.Text, sheet.Place, parts, 0).Replace("</style", "<\\/style", StringComparison.OrdinalIgnoreCase)}</style>";
        }
        var tag = new StringBuilder("<").Append(m.Groups[1].Value);
        foreach (var (key, value) in values)
        {
            var low = key.ToLowerInvariant();
            if (low.StartsWith("on", StringComparison.Ordinal) || low is "integrity" or "nonce" or "ping" or "srcdoc" or "sizes") continue;
            var now = value;
            if (value is not null)
            {
                if (low == "style") now = Css(value, place, parts, 0);
                else if (low is "srcset")
                {
                    var hit = value.Split(',').Select(c => Find(c.Trim().Split(' ')[0], place, parts)).FirstOrDefault(p => p is not null);
                    if (hit is null) continue;
                    now = hit.Inline;
                }
                else if (low is "src" or "poster" or "background" || low is "href" or "xlink:href" && name is "image" or "use")
                {
                    if (value.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || value.StartsWith('#')) { }
                    else if (Find(value, place, parts) is not { } part) continue; // Niet bewaard, en ophalen mag niet.
                    else if (name is "iframe" or "frame")
                    {
                        if (depth >= Deepest || part.Type is not ("text/html" or "application/xhtml+xml")) continue;
                        tag.Append(" srcdoc=\"").Append(Quote(Page(part, parts, depth + 1))).Append('"');
                        continue;
                    }
                    else now = part.Inline;
                }
            }
            tag.Append(' ').Append(key);
            if (now is not null) tag.Append("=\"").Append(Quote(now)).Append('"');
        }
        return tag.Append(m.Value.EndsWith("/>", StringComparison.Ordinal) ? "/>" : ">").ToString();
    }

    private static string Css(string css, string place, Dictionary<string, Part> parts, int depth)
    {
        css = Import().Replace(css, m =>
        {
            var link = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            if (depth >= Deepest || Find(link, place, parts) is not { } sheet) return "";
            var inner = Css(sheet.Text, sheet.Place, parts, depth + 1);
            var media = m.Groups[3].Value.Trim();
            return media.Length > 0 ? $"@media {media} {{ {inner} }}" : inner;
        });
        return Link().Replace(css, m =>
        {
            var link = m.Groups[2].Value.Trim();
            return link.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || link.StartsWith('#') ? m.Value : Find(link, place, parts) is { } part ? $"url(\"{part.Inline}\")" : "url(\"data:,\")";
        });
    }

    private static Part? Find(string link, string place, Dictionary<string, Part> parts)
    {
        if (link.Length == 0) return null;
        if (parts.TryGetValue(link, out var part)) return part;
        if (!Uri.TryCreate(place, UriKind.Absolute, out var from) || !Uri.TryCreate(from, link, out var full)) return null;
        return parts.GetValueOrDefault(full.AbsoluteUri) ?? parts.GetValueOrDefault(full.AbsoluteUri.Split('#')[0]);
    }

    private static string Quote(string text) => text.Replace("&", "&amp;").Replace("\"", "&quot;").Replace("<", "&lt;").Replace(">", "&gt;");

    [GeneratedRegex("""boundary="?([^";\s]+)""", RegexOptions.IgnoreCase)] private static partial Regex Boundary();
    [GeneratedRegex(@"^[\w.+-]+/[\w.+-]+$")] private static partial Regex MediaType();
    [GeneratedRegex(@"<head\b[^>]*>", RegexOptions.IgnoreCase)] private static partial Regex Head();
    [GeneratedRegex(@"^\s*<!doctype[^>]*>", RegexOptions.IgnoreCase)] private static partial Regex Doctype();
    [GeneratedRegex("""(<style\b(?:[^>"]|"[^"]*")*>)(.*?)</style\s*>""", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex StyleBlock();
    [GeneratedRegex("""([^\s="'<>/]+)(?:="([^"]*)")?""")] private static partial Regex Attribute();
    [GeneratedRegex("""@import\s+(?:url\(\s*["']?([^"')]+)["']?\s*\)|["']([^"']+)["'])([^;]*);""", RegexOptions.IgnoreCase)] private static partial Regex Import();
    [GeneratedRegex("""url\(\s*(["']?)(.*?)\1\s*\)""", RegexOptions.IgnoreCase)] private static partial Regex Link();
    // Zonder terugzoeken: een rare pagina mag dit niet laten vastlopen.
    private static Regex Tag() => TagOnce;
    private static readonly Regex TagOnce = new("""<([a-zA-Z][\w:-]*)((?:\s+[^\s="'<>/]+(?:="[^"]*")?)*)\s*/?>""", RegexOptions.NonBacktracking);
}

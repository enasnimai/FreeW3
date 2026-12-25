using System.IO;

namespace TransparentBrowser;

/// <summary>De ingebouwde startpagina. De bestanden komen uit het programma zelf; er gaat niets over het netwerk.</summary>
public static class StartPage
{
    private const string Host = "start.transparentbrowser.internal";
    public const string Url = $"https://{Host}/";
    public const string About = Url + "over";
    public const string Help = Url + "help";
    public const string Basics = Url + "basis";

    private static readonly Dictionary<string, (string File, string Type)> Files = new()
    {
        ["/"] = ("index.html", "text/html; charset=utf-8"), ["/start.css"] = ("start.css", "text/css; charset=utf-8"),
        ["/start.js"] = ("start.js", "text/javascript; charset=utf-8"), ["/achtergrond.jpg"] = ("achtergrond.jpg", "image/jpeg"),
        ["/logo.png"] = ("logo.png", "image/png"), ["/over"] = ("over.html", "text/html; charset=utf-8"), ["/basis"] = ("basis.html", "text/html; charset=utf-8"), ["/help"] = ("help.html", "text/html; charset=utf-8"), ["/help.js"] = ("help.js", "text/javascript; charset=utf-8"), ["/help.css"] = ("help.css", "text/css; charset=utf-8"), ["/pagina.css"] = ("pagina.css", "text/css; charset=utf-8")
    };

    public static string TitleOf(string url) => url.StartsWith(About) ? "Over FreeW3" : url.StartsWith(Help) ? "Help" : url.StartsWith(Basics) ? "ICT-basics" : "Startpagina";

    /// <summary>De eigen achtergrond, een kopie in de gegevensmap van de browser.</summary>
    public static string OwnImage { get; set; } = "";

    /// <summary>Een pagina van FreeW3 zelf: de startpagina of de pdf-lezer. Geen website, dus geen geschiedenis, filters of uitleg.</summary>
    public static bool Is(string? url) => IsStart(url) || DocPage.Is(url);

    /// <summary>Alleen de startpagina en haar uitleg; die mogen knoppen van de browser bedienen.</summary>
    public static bool IsStart(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host == Host;

    /// <summary>Wat er in de adresbalk komt.</summary>
    public static string Shown(string url) => DocPage.Of(url) is { } document ? document.Office ?? ((document.OfficeStored ?? document.Stored) is { } stored ? $"FreeW3 > Bestanden > {stored.Name}" : document.Target ?? document.Name) : Is(url) ? "" : url;

    public static (Stream? Content, string Headers) Get(string url)
    {
        const string Policy = "Content-Security-Policy: default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
        if (new Uri(url).AbsolutePath == "/eigen.jpg")
            return File.Exists(OwnImage) ? (new MemoryStream(File.ReadAllBytes(OwnImage)), $"Content-Type: image/jpeg\r\nCache-Control: no-store\r\n{Policy}") : (null, "");
        if (!Files.TryGetValue(new Uri(url).AbsolutePath, out var file)) return (null, "");
        var headers = $"Content-Type: {file.Type}\r\n{Policy}";
        var stream = typeof(StartPage).Assembly.GetManifestResourceStream("start/" + file.File);
        if (stream is null || file.File is not ("over.html" or "help.html")) return (stream, headers);
        using var reader = new StreamReader(stream);
        var version = typeof(StartPage).Assembly.GetName().Version?.ToString(2) ?? "";
        return (new MemoryStream(System.Text.Encoding.UTF8.GetBytes(reader.ReadToEnd().Replace("{versie}", $"beta v1 ({version})"))), headers);
    }
}

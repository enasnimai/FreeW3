using System.Text;

namespace TransparentBrowser;

/// <summary>Een verzoek zoals het echt verstuurd wordt. Body is null als de inhoud geen (volledig leesbare) tekst is.</summary>
public sealed record EditableRequest(string Url, string Method, IReadOnlyList<KeyValuePair<string, string>> Headers, string? Body)
{
    private static readonly string[] Methods = ["GET", "HEAD", "POST", "PUT", "PATCH", "DELETE", "OPTIONS"];

    // Deze bepaalt de netwerklaag zelf uit adres en inhoud.
    private static readonly HashSet<string> Automatic = new(StringComparer.OrdinalIgnoreCase)
        { "Host", "Content-Length", "Connection", "Transfer-Encoding", "Upgrade", "TE", "Trailer" };

    public string HeaderText => string.Join(Environment.NewLine, Headers.Select(h => $"{h.Key}: {h.Value}"));

    /// <summary>Verwerkt wat in het venster getypt is. Gooit FormatException met een leesbare uitleg als het niet kan.</summary>
    public EditableRequest With(string url, string method, string headerText, string body)
    {
        url = url.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new FormatException("Het adres klopt niet. Het moet met http:// of https:// beginnen.");
        method = method.Trim().ToUpperInvariant();
        if (!Methods.Contains(method)) throw new FormatException($"Onbekende methode. Kies uit {string.Join(", ", Methods)}.");
        if (method is "GET" or "HEAD" && (Body is null || body.Length > 0))
            throw new FormatException($"Een {method}-verzoek kan geen inhoud hebben. Kies een andere methode of maak de inhoud leeg.");
        return new EditableRequest(url == Url ? Url : uri.AbsoluteUri, method, ParseHeaders(headerText), Body is null ? null : body);
    }

    private List<KeyValuePair<string, string>> ParseHeaders(string text)
    {
        var result = new List<KeyValuePair<string, string>>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            int colon = line.IndexOf(':');
            var name = colon > 0 ? line[..colon].Trim() : "";
            var value = colon > 0 ? line[(colon + 1)..].Trim() : "";
            if (name.Length == 0 || !name.All(c => char.IsAsciiLetterOrDigit(c) || "!#$%&'*+-.^_`|~".Contains(c)))
                throw new FormatException($"Deze headerregel klopt niet: \"{line}\". Gebruik Naam: waarde.");
            if (value.Any(c => c is < ' ' or > '~')) throw new FormatException($"De waarde van {name} bevat tekens die niet in een header mogen.");
            if (Automatic.Contains(name) && !Headers.Any(h => Same(h.Key, name) && h.Value == value))
                throw new FormatException($"{name} wordt automatisch bepaald en kan niet aangepast worden.");
            int existing = result.FindIndex(h => Same(h.Key, name));
            if (existing >= 0) result[existing] = new(result[existing].Key, $"{result[existing].Value}, {value}");
            else result.Add(new(name, value));
        }
        return result;
    }

    /// <summary>Headers die toegevoegd of gewijzigd zijn ten opzichte van het origineel.</summary>
    public IEnumerable<KeyValuePair<string, string>> HeadersToSet(EditableRequest original) =>
        Headers.Where(h => !original.Headers.Any(o => Same(o.Key, h.Key) && o.Value == h.Value));

    public IEnumerable<string> HeadersToRemove(EditableRequest original) =>
        original.Headers.Select(o => o.Key).Where(o => !Headers.Any(h => Same(h.Key, o))).Distinct(StringComparer.OrdinalIgnoreCase);

    public bool IsChangedFrom(EditableRequest original) =>
        Url != original.Url || Method != original.Method || Body != original.Body
        || HeadersToSet(original).Any() || HeadersToRemove(original).Any();

    /// <summary>Tekst als de bytes geldige UTF-8 zijn en ongewijzigd terug te schrijven zijn, anders null (bv. een foto).</summary>
    public static string? DecodeText(byte[] bytes)
    {
        try
        {
            var text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
            return text.Contains('\0') ? null : text;
        }
        catch (DecoderFallbackException) { return null; }
    }

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
}

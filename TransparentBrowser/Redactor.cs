using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

/// <summary>Maskeert gevoelige waarden voordat ze in de UI verschijnen. Wijzigt nooit het echte verzoek.</summary>
public static class Redactor
{
    public const string Mask = "[GEMASKEERD]";

    private const string Keys =
        "passw|passwd|pwd|wachtwoord|token|secret|authorization|api[_-]?key|credential|cookie";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);
    private static readonly Regex SensitiveName = new(Keys, RegexOptions.IgnoreCase, Timeout);

    // naam=waarde in een querystring of formulier; de waarde loopt tot de volgende & of regeleinde.
    private static readonly Regex Pair = new(
        @"(?<pre>^|[?&#;\r\n])(?<name>[^=&?#;\r\n]*)=(?<value>[^&#\r\n]*)", RegexOptions.None, Timeout);

    // multipart/form-data: kopregels van een deel, lege regel, waarde tot de volgende boundary.
    private static readonly Regex Multipart = new(
        @"(?<head>name=""(?<name>[^""\r\n]*)""[^\r\n]*(?:\r?\n[^\r\n]+)*\r?\n\r?\n)(?<value>.*?)(?=\r?\n--|\z)",
        RegexOptions.IgnoreCase | RegexOptions.Singleline, Timeout);

    // Terugval voor tekst die op JSON lijkt maar niet te parsen is.
    private static readonly Regex LooseJson = new(
        @"(?<head>[""'](?<name>[^""'\r\n]*)[""']\s*:\s*)(?<value>""(?:\\.|[^""\\])*""?|'[^']*'?|[^,}\]\r\n]+)",
        RegexOptions.None, Timeout);

    public static bool IsSensitiveName(string name)
    {
        string decoded;
        try { decoded = Uri.UnescapeDataString(name); }
        catch { decoded = name; }
        return SensitiveName.IsMatch(decoded);
    }

    public static string Header(string name, string value) => IsSensitiveName(name) ? Mask : value;

    public static string Url(string url)
    {
        int start = url.IndexOfAny(['?', '#']);
        if (start < 0) return url;
        try { return url[..start] + MaskPairs(url[start..]); }
        catch (RegexMatchTimeoutException) { return url[..start] + "?" + Mask; }
    }

    public static string Body(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return body;
        try
        {
            char first = body.TrimStart()[0];
            if (first is '{' or '[')
            {
                try
                {
                    var node = JsonNode.Parse(body);
                    MaskNode(node);
                    return node?.ToJsonString(new JsonSerializerOptions
                    {
                        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                    }) ?? body;
                }
                catch (Exception ex) when (ex is JsonException or ArgumentException)
                {
                    return LooseJson.Replace(body, MaskMatch);
                }
            }

            if (body.Contains("name=\"", StringComparison.OrdinalIgnoreCase))
                return Multipart.Replace(body, MaskMatch);

            return MaskPairs(LooseJson.Replace(body, MaskMatch));
        }
        catch (RegexMatchTimeoutException)
        {
            return "[body niet getoond: maskeren duurde te lang]";
        }
    }

    private static string MaskMatch(Match m) =>
        IsSensitiveName(m.Groups["name"].Value) ? m.Groups["head"].Value + Mask : m.Value;

    private static string MaskPairs(string text) => Pair.Replace(text, m =>
        IsSensitiveName(m.Groups["name"].Value)
            ? $"{m.Groups["pre"].Value}{m.Groups["name"].Value}={Mask}"
            : m.Value);

    private static void MaskNode(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            foreach (var name in obj.Select(p => p.Key).ToList())
            {
                if (IsSensitiveName(name)) obj[name] = Mask;
                else MaskNode(obj[name]);
            }
        }
        else if (node is JsonArray array)
        {
            foreach (var item in array) MaskNode(item);
        }
    }
}

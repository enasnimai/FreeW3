using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

/// <summary>Maakt je pc minder herkenbaar voor websites. Het werk in de pagina zelf gebeurt in shield.js.</summary>
public static partial class Disguise
{
    /// <summary>De kopregels waarin de motor zichzelf voorstelt.</summary>
    public static readonly string[] BrandHeaders = ["Sec-CH-UA", "Sec-CH-UA-Full-Version-List"];

    /// <summary>Elke sessie een andere, zodat een site je morgen niet aan dezelfde afwijking herkent.</summary>
    public static string NewSecret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    /// <summary>Haalt het merk weg dat verklapt dat dit niet Edge zelf is.</summary>
    public static string PlainBrands(string header) => string.Join(", ", Brand().Matches(header).Select(m => m.Value).Where(b => !b.StartsWith("\"Microsoft Edge WebView2\"", StringComparison.Ordinal)));

    /// <summary>Een site mag weten welke Edge en of het Windows 10 of 11 is, niet welke versie precies. Zelfde regels als in shield.js.</summary>
    /// <returns>De nieuwe waarde, of null als deze regel mag blijven zoals ze is.</returns>
    public static string? Coarse(string header, string value) => header.ToLowerInvariant() switch
    {
        "sec-ch-ua-full-version" or "sec-ch-ua-full-version-list" => Exact().Replace(value, "$1$2.0.0.0"),
        "sec-ch-ua-platform-version" => Platform(value),
        _ => null
    };
    public static readonly string[] ExactHeaders = ["Sec-CH-UA-Full-Version", "Sec-CH-UA-Full-Version-List", "Sec-CH-UA-Platform-Version"];

    private static string Platform(string value)
    {
        var text = value.Trim().Trim('"');
        return !int.TryParse(text.Split('.')[0], out int main) ? value : main >= 13 ? "\"15.0.0\"" : main >= 10 ? "\"10.0.0\"" : value;
    }

    [GeneratedRegex(@"(^""|;v="")(\d+)(?:\.\d+)+(?="")")]
    private static partial Regex Exact();

    // Een merk kan zelf komma's, haakjes en puntkomma's bevatten.
    [GeneratedRegex("""
        "(?:[^"\\]|\\.)*";v="[^"]*"
        """, RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Brand();

    /// <param name="off">Sites waar de vingerafdruk ongemoeid blijft.</param>
    /// <param name="top">Alleen voor een worker: de site van het tabblad. Een pagina zoekt dat zelf uit.</param>
    public static string Script(string template, string secret, IEnumerable<string> off, bool plain, string? top = null) => template
        .Replace("__SECRET__", JsonSerializer.Serialize(secret)).Replace("__OFF__", JsonSerializer.Serialize(off))
        .Replace("__SECOND__", JsonSerializer.Serialize(Domains.SecondLevels)).Replace("__SHARED__", JsonSerializer.Serialize(Domains.Shared)).Replace("__PLAIN__", plain ? "true" : "false").Replace("__TOP__", JsonSerializer.Serialize(top));
}

using System.IO;

namespace TransparentBrowser;

/// <summary>Een link of bestand dat een ander programma door FreeW3 laat openen.</summary>
public static class OpenRequest
{
    public const string Argument = "--open";
    public static readonly string[] FileTypes = [".htm", ".html", ".xhtml", ".svg", ".pdf"];

    /// <summary>Geeft een adres terug dat veilig te openen is, of null. Andere argumenten hebben geen enkel gevolg.</summary>
    public static string? Parse(string[] args)
    {
        var value = args is [Argument, var asked, ..] ? asked : args is [var first] && !first.StartsWith('-') ? first : null;
        return value is null ? null : Address(value);
    }

    public static string? Address(string value)
    {
        value = value.Trim();
        if (value.Length is 0 or > 32000 || value.Any(char.IsControl)) return null;
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https") return uri!.Host.Length > 0 ? uri.AbsoluteUri : null;
        try
        {
            var path = uri is { IsFile: true } ? uri.LocalPath : value;
            return (FileTypes.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) || OfficeSuite.FileTypes.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) && Path.IsPathFullyQualified(path) && File.Exists(path)
                ? new Uri(Path.GetFullPath(path)).AbsoluteUri : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or UriFormatException) { return null; }
    }
}

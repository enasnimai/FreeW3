using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

public sealed record SubtitleLine(long From, long To, string Text);

/// <summary>Een eigen ondertitelbestand: srt, vtt, ass of ssa. FreeW3 leest het zelf en geeft VLC alleen de tekst, zodat het bestand nooit leesbaar op schijf hoeft.</summary>
public static partial class Subtitles
{
    public static readonly string[] Endings = [".srt", ".vtt", ".ass", ".ssa"];
    private const int MostLines = 20_000;

    [GeneratedRegex(@"^\s*(?:([0-9]{1,3}):)?([0-9]{1,2}):([0-9]{1,2})[.,]([0-9]{1,3})\s*-->\s*(?:([0-9]{1,3}):)?([0-9]{1,2}):([0-9]{1,2})[.,]([0-9]{1,3})")] private static partial Regex Times();
    [GeneratedRegex(@"<[^<>]{0,200}>|\{\\[^{}]{0,400}\}")] private static partial Regex Marks();

    public static List<SubtitleLine> Parse(byte[] data)
    {
        var lines = Decode(data).ReplaceLineEndings("\n").Split('\n');
        var found = lines.Any(l => l.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase)) ? Ass(lines) : Srt(lines);
        return found.Where(l => l.To > l.From && l.Text.Length > 0).OrderBy(l => l.From).Take(MostLines).ToList();
    }

    /// <summary>Wat er op dit moment moet staan; twee sprekers tegelijk komen onder elkaar.</summary>
    public static string At(List<SubtitleLine> lines, long time) => string.Join('\n', lines.Where(l => l.From <= time && time < l.To).Select(l => l.Text).Distinct().Take(3));

    private static string Decode(byte[] data)
    {
        if (data is [0xFF, 0xFE, ..]) return Encoding.Unicode.GetString(data, 2, data.Length - 2);
        if (data is [0xFE, 0xFF, ..]) return Encoding.BigEndianUnicode.GetString(data, 2, data.Length - 2);
        try { return new UTF8Encoding(false, true).GetString(data).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { return CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetString(data); } // Oude bestanden uit West-Europa.
    }

    private static List<SubtitleLine> Srt(string[] lines)
    {
        var found = new List<SubtitleLine>();
        for (int i = 0; i < lines.Length; i++)
        {
            if (Times().Match(lines[i]) is not { Success: true } m) continue;
            var text = new List<string>();
            while (++i < lines.Length && lines[i].Trim().Length > 0) text.Add(lines[i]);
            found.Add(new(Time(m, 1), Time(m, 5), Clean(string.Join('\n', text))));
        }
        return found;
    }

    private static long Time(Match m, int at)
    {
        long Part(int i) => m.Groups[i].Success ? long.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture) : 0;
        return ((Part(at) * 60 + Part(at + 1)) * 60 + Part(at + 2)) * 1000 + long.Parse(m.Groups[at + 3].Value.PadRight(3, '0'), CultureInfo.InvariantCulture);
    }

    private static List<SubtitleLine> Ass(string[] lines)
    {
        var found = new List<SubtitleLine>();
        foreach (var line in lines.Where(l => l.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase)))
        {
            var parts = line[9..].Split(',', 10); // Laag, begin, einde, stijl, naam, drie marges, effect, tekst.
            if (parts.Length == 10 && TimeSpan.TryParse(parts[1].Trim(), CultureInfo.InvariantCulture, out var from) && TimeSpan.TryParse(parts[2].Trim(), CultureInfo.InvariantCulture, out var to))
                found.Add(new((long)from.TotalMilliseconds, (long)to.TotalMilliseconds, Clean(parts[9].Replace("\\N", "\n").Replace("\\n", "\n").Replace("\\h", " "))));
        }
        return found;
    }

    private static string Clean(string text)
    {
        text = System.Net.WebUtility.HtmlDecode(Marks().Replace(text, "")).Trim();
        return text.Length > 500 ? text[..500] : text;
    }
}

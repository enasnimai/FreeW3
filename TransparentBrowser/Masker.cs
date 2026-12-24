using System.Net;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

/// <summary>
/// Vervangt gegevens van je eigen netwerk door vaste plaatshouders zoals [IP-1]. Hetzelfde adres krijgt steeds dezelfde,
/// en deze pc onthoudt tot het afsluiten wat erachter zit. Zo kan een voorstel van Claude met [IP-1] hier gewoon werken.
/// </summary>
public sealed partial class Masker
{
    public const string Name = "NAAM", Ip = "IP", Mac = "MAC";
    private readonly Dictionary<string, string> _marks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _learned = new(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"(?<![\w:-])[0-9A-Fa-f]{2}([:-])(?:[0-9A-Fa-f]{2}\1){4}[0-9A-Fa-f]{2}(?![\w:-])")] private static partial Regex Macs();
    [GeneratedRegex(@"(?<![\w.])(?:\d{1,3}\.){4}in-addr\.arpa|(?<![\w.])(?:[0-9a-f]\.){32}ip6\.arpa", RegexOptions.IgnoreCase)] private static partial Regex Reverse();
    [GeneratedRegex(@"(?<![\w.])\d{1,3}(?:\.\d{1,3}){3}(?![\w]|\.\d)")] private static partial Regex V4();
    [GeneratedRegex(@"(?<![\w:.])[0-9A-Fa-f]{0,4}(?::[0-9A-Fa-f]{0,4}){2,7}(?:\.\d{1,3}){0,3}(?:%\w+)?(?![\w:])")] private static partial Regex V6();
    [GeneratedRegex(@"\[(?:NAAM|IP|MAC)-\d+\]", RegexOptions.IgnoreCase)] private static partial Regex Marks();

    /// <summary>Onthoudt een naam of adres dat verborgen moet worden, waar het ook staat.</summary>
    public void Learn(string kind, string value)
    {
        value = value.Trim();
        if (value.Length < 2 || Marks().IsMatch(value)) return;
        Mark(kind, value);
        _learned.Add(value);
    }

    private string Mark(string kind, string value)
    {
        if (_marks.TryGetValue(value, out var known)) return known;
        var mark = $"[{kind}-{_values.Keys.Count(k => k.StartsWith($"[{kind}-")) + 1}]";
        _values[mark] = value;
        return _marks[value] = mark;
    }

    public string Hide(string text)
    {
        foreach (var value in _learned.OrderByDescending(v => v.Length))
            // Een naam vlak na [ kan al een plaatshouder zijn; een IPv6-adres staat gewoon zo geschreven.
            text = Regex.Replace(text, $@"(?<![\w.{(_marks[value].StartsWith($"[{Name}") ? @"\[" : "")}-]){Regex.Escape(value)}(?![\w-]|\.\w)", _marks[value], RegexOptions.IgnoreCase);
        text = Macs().Replace(text, m => Mark(Mac, m.Value));
        text = Reverse().Replace(text, m => Mark(Name, m.Value));
        string Address(Match m) => IPAddress.TryParse(m.Value, out var ip) && Subnet.IsPrivate(ip) && !IPAddress.IsLoopback(ip) ? Mark(Ip, m.Value) : m.Value;
        return V6().Replace(V4().Replace(text, Address), Address);
    }

    public string Show(string text) => Marks().Replace(text, m => _values.GetValueOrDefault(m.Value, m.Value));

    public static bool HasMark(string text) => Marks().IsMatch(text);

    /// <summary>Namen die alleen in een eigen netwerk bestaan.</summary>
    public static bool IsLocalName(string host) => host.Length > 0 && !IPAddress.TryParse(host, out _) && !host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        && (!host.Contains('.') || new[] { ".local", ".lan", ".home", ".box", ".internal", ".intranet", ".corp", ".localdomain", ".home.arpa" }.Any(s => host.EndsWith(s, StringComparison.OrdinalIgnoreCase)));
}

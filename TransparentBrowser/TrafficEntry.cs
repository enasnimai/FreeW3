using System.ComponentModel;

namespace TransparentBrowser;

/// <summary>Eén regel in het netwerkpaneel. Het eerste woord bepaalt de kleur.</summary>
public sealed class TrafficEntry(DateTime time, string text, string detail = "", string headers = "", bool stopped = false) : INotifyPropertyChanged
{
    private string _place = "", _answer = "";

    public DateTime Time => time;

    /// <summary>Er is niets naar deze server vertrokken. Bij de motor zegt het eerste woord dat niet, dus daar komt het van de poortwachter.</summary>
    public bool Denied => stopped || Kind is "Ad" or "Firewall" || text.StartsWith("BLOCK", StringComparison.Ordinal);
    public string Detail => Place.Length > 0 ? $"{detail}{(detail.Length > 0 ? ", " : "")}server: {Place}" : detail;
    public string Line => $"{time:HH:mm:ss}  {text}";

    /// <summary>IP-adres, land en provider; pas bekend als de server geantwoord heeft.</summary>
    public string Place { get => _place; set { _place = value; PropertyChanged?.Invoke(this, new(nameof(Below))); } }

    /// <summary>Toestand, soort en grootte van het antwoord.</summary>
    public string Answer { get => _answer; set { _answer = value; PropertyChanged?.Invoke(this, new(nameof(Below))); } }

    public string Below => string.Join("   ", new[] { Answer, Place }.Where(x => x.Length > 0));

    /// <summary>Gemaskeerd, en alleen in de Expertmodus.</summary>
    public string Headers => headers;

    /// <summary>Het getoonde adres, om een antwoord bij zijn verzoek te vinden.</summary>
    public string Address { get; } = text[(text.LastIndexOf(' ') + 1)..];

    public string Method { get; } = text.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 2 } parts ? parts[1] : "";

    /// <summary>De site die het verzoek deed.</summary>
    public string Page { get; } = detail.IndexOf("page: ", StringComparison.Ordinal) is >= 0 and var start ? detail[(start + 6)..].Split(',')[0] : "";

    public string Host { get; } = text.IndexOf("://", StringComparison.Ordinal) is > 0 and var at
        && Uri.TryCreate(text[(text.LastIndexOf(' ', at) + 1)..].Split(' ')[0], UriKind.Absolute, out var uri) ? uri.Host : text.StartsWith("ENGINE ", StringComparison.Ordinal) ? text[(text.LastIndexOf(' ') + 1)..] : "";

    /// <summary>Het adres om te kopiëren. In een foutregel staat er nog uitleg achter.</summary>
    public string Link => text.Split(' ').FirstOrDefault(word => word.Contains("://")) is { } word
        ? text.StartsWith("LIST-ERROR ", StringComparison.Ordinal) && word.EndsWith(':') ? word[..^1] : word : Host;

    /// <summary>Soort inhoud volgens de motor, zoals Script of Image.</summary>
    public string Type { get; } = detail.StartsWith("type: ", StringComparison.Ordinal) ? detail[6..].Split(',')[0] : "";

    public string Kind => text.Split(' ', 2)[0] switch
    {
        "ADBLOCK" => "Ad",
        "FIREWALL" => "Firewall",
        "BLOCK" or "BLOCK*" or "INSPECT-ERROR" or "LIST-ERROR" => "Blocked",
        "EDITED" => "Edited",
        "BROWSER" => "Own",
        "ENGINE" => "Engine",
        _ => ""
    };

    public event PropertyChangedEventHandler? PropertyChanged;
    public override string ToString() => Denied ? $"{Line}  (blocked)" : Line; // Ook wat een schermlezer voorleest.
}

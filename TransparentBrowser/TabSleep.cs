namespace TransparentBrowser;

/// <summary>Wanneer een tabblad mag slapen. De pagina blijft staan zoals ze is, ook een half ingevuld formulier; alleen haar scripts staan stil.</summary>
public static class TabSleep
{
    /// <summary>Alles wat een slapende pagina zou storen.</summary>
    public sealed record Facts(bool Shown, bool Sound, bool Busy, string Url);

    public static bool May(Facts tab, TimeSpan idle, int minutes, IEnumerable<string> awake, IReadOnlyDictionary<string, bool> rights) =>
        minutes > 0 && idle >= TimeSpan.FromMinutes(minutes) && Can(tab) && !KeepsAwake(tab.Url, awake) && !Calls(tab.Url, rights);

    public static bool Can(Facts tab) => tab is { Shown: false, Sound: false, Busy: false };

    public static bool KeepsAwake(string url, IEnumerable<string> awake) => SiteOf(url) is { } site && awake.Contains(site);

    public static string? SiteOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? Domains.Registrable(uri!.IdnHost.ToLowerInvariant()) : null;

    /// <summary>Mag de site altijd je camera of microfoon gebruiken, dan kan er een gesprek lopen waarin even niemand praat.</summary>
    private static bool Calls(string url, IReadOnlyDictionary<string, bool> rights) => SiteRights.Origin(url) is { } origin
        && rights.Any(r => r.Value && (r.Key == $"{origin}|Camera" || r.Key == $"{origin}|Microphone" || r.Key.EndsWith($" in {origin}|Camera") || r.Key.EndsWith($" in {origin}|Microphone")));
}

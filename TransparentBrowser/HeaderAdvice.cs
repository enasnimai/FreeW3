namespace TransparentBrowser;

/// <summary>Het antwoord van de server op de pagina zelf.</summary>
public sealed record SiteAnswer(string Url, int Status, string Reason, IReadOnlyList<KeyValuePair<string, string>> Headers)
{
    public string Get(string name) => string.Join(", ", Headers.Where(h => h.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(h => h.Value));
}

public enum HeaderState { Good, Note, Bad }
public sealed record HeaderCheck(HeaderState State, string Name, string Text);

/// <summary>Leest de beveiligingsheaders van een site en legt ze in gewone taal uit.</summary>
public static class HeaderAdvice
{
    public static List<HeaderCheck> Check(SiteAnswer answer)
    {
        var checks = new List<HeaderCheck>();
        void Add(bool good, string name, string yes, string no, HeaderState otherwise = HeaderState.Note) => checks.Add(new(good ? HeaderState.Good : otherwise, name, good ? yes : no));
        bool https = answer.Url.StartsWith("https:", StringComparison.OrdinalIgnoreCase);
        Add(https, "HTTPS", "De verbinding is versleuteld.", "De verbinding is niet versleuteld: anderen op het netwerk kunnen meelezen.", HeaderState.Bad);
        var hsts = answer.Get("Strict-Transport-Security");
        if (https) Add(hsts.Contains("max-age", StringComparison.OrdinalIgnoreCase) && !hsts.Replace(" ", "").Contains("max-age=0", StringComparison.OrdinalIgnoreCase), "HSTS",
            "De site verplicht je browser om altijd HTTPS te gebruiken.", "De site verplicht HTTPS niet; een eerste bezoek via http blijft mogelijk.");
        var csp = answer.Get("Content-Security-Policy");
        Add(csp.Length > 0, "Content-Security-Policy", "De site legt vast van waar scripts mogen komen. Dat beperkt ingespoten code.", "Geen regels over welke scripts mogen draaien.");
        Add(csp.Contains("frame-ancestors", StringComparison.OrdinalIgnoreCase) || answer.Get("X-Frame-Options").Length > 0, "Inbedden",
            "Andere sites kunnen deze pagina niet zomaar onzichtbaar over hun eigen knoppen leggen.", "Andere sites mogen deze pagina in hun eigen pagina tonen.");
        Add(answer.Get("X-Content-Type-Options").Contains("nosniff", StringComparison.OrdinalIgnoreCase), "Bestandstypes",
            "De browser hoeft niet te raden wat voor bestand hij krijgt.", "De browser mag zelf raden wat voor bestand hij krijgt.");
        var referrer = answer.Get("Referrer-Policy");
        checks.Add(referrer.Contains("unsafe-url", StringComparison.OrdinalIgnoreCase)
            ? new(HeaderState.Bad, "Referrer", "Klik je op een link, dan krijgt de volgende site het volledige adres van deze pagina.")
            : new(HeaderState.Good, "Referrer", referrer.Length > 0 ? $"De site kiest zelf wat een volgende site te weten komt ({referrer})." : "Niets ingesteld; je browser geeft een volgende site alleen de naam van deze site door."));
        var software = string.Join(", ", new[] { answer.Get("Server"), answer.Get("X-Powered-By") }.Where(x => x.Any(char.IsDigit)));
        if (software.Length > 0) checks.Add(new(HeaderState.Note, "Versie zichtbaar", $"De server vertelt welke software hij draait: {software}."));
        return checks;
    }

    /// <summary>De headers zelf, met waarden zoals cookies gemaskeerd.</summary>
    public static string Text(SiteAnswer answer) => string.Join(Environment.NewLine,
        answer.Headers.Select(h => $"{h.Key}: {Redactor.Header(h.Key, h.Value)}").Prepend($"{answer.Status} {answer.Reason}".TrimEnd()));

    public static string Summary(SiteAnswer answer, string security) => string.Join('\n',
        Check(answer).Select(c => $"- {c.Name}: {c.Text}").Prepend(security.Length > 0 ? $"- Verbinding: {security}" : "").Where(l => l.Length > 0)) + "\n\n" + Text(answer);
}

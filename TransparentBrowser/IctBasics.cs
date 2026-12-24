namespace TransparentBrowser;

/// <summary>Wat er over de zichtbare site bekend is op het moment van de uitleg.</summary>
public sealed record SiteFacts(string Host, bool Https, int Cookies = 0, int Blocked = 0, bool AdBlock = true, bool ThirdPartyBlocked = true, bool Vpn = false);

public sealed record Lesson(string Id, string Title, Func<SiteFacts, string> Text);

/// <summary>Korte uitleg in gewone taal boven de pagina, met cijfers van de site die je bekijkt. Elk onderwerp heeft een langere versie op de pagina ICT-basics.</summary>
public static class IctBasics
{
    public static readonly Lesson Unsafe = new("https", "GEEN HTTPS", f =>
        $"Let op: je verbinding met {f.Host} is niet versleuteld. Wie op hetzelfde netwerk zit, kan meelezen. Vul hier geen wachtwoorden of kaartgegevens in.");

    public static readonly Lesson[] All =
    [
        new("https", "HTTPS-VERSLEUTELING", f => !f.Https ? $"{f.Host} is je eigen pc. Er gaat niets over het netwerk, dus versleuteling is hier niet nodig."
            : $"Je verbinding met {f.Host} is versleuteld. Wie op hetzelfde netwerk zit, kan niet meelezen. Het zegt niet of de site zelf te vertrouwen is."),
        new("dns", "DNS", f => f.Vpn
            ? $"Om {f.Host} te vinden, was eerst het IP-adres nodig. Dat opzoeken heet DNS. Met je VPN aan gebeurt dat door de tunnel, dus je provider ziet het niet."
            : $"Om {f.Host} te vinden, vroeg je pc eerst het IP-adres op bij een DNS-server, een soort telefoonboek. Die server weet dus welke sites je bezoekt."),
        new("cookies", "COOKIES", f => (f.Cookies == 0 ? $"{f.Host} bewaart nu geen cookies bij je." : $"{f.Host} bewaart {f.Cookies} {(f.Cookies == 1 ? "cookie" : "cookies")} op je pc, bijvoorbeeld om je aangemeld te houden.")
            + (f.ThirdPartyBlocked ? " Cookies van andere sites op deze pagina houdt FreeW3 tegen." : " Cookies van andere sites op deze pagina zijn nu toegelaten.")),
        new("trackers", "TRACKERS", f => !f.AdBlock ? "Trackers volgen je van site naar site om een profiel te maken. De adblocker staat hier uit, dus ze worden nu niet tegengehouden."
            : f.Blocked > 0 ? $"FreeW3 hield op deze pagina {f.Blocked} {(f.Blocked == 1 ? "advertentie of tracker" : "advertenties en trackers")} tegen. Trackers volgen je van site naar site om een profiel te maken."
            : "Trackers volgen je van site naar site om een profiel te maken. Op deze pagina was er nog niets om tegen te houden."),
        new("adres", "HET ADRES LEZEN", f => $"Kijk naar het stuk vlak voor de eerste /: hier is dat {f.Host}. Bij een nepsite staat de bekende naam vaak op een andere plaats, zoals jouwbank.voorbeeld.com."),
        new("ip", "IP-ADRES", f => f.Vpn
            ? $"{f.Host} ziet het IP-adres van je VPN, niet dat van je eigen verbinding."
            : $"{f.Host} ziet het IP-adres van je internetverbinding. Daaruit volgt je provider en ongeveer je streek, maar niet je naam of straat."),
        new("headers", "HEADERS", f => $"Bij elk bezoek stuurt je browser wat gegevens mee aan {f.Host}, zoals je taal en het soort browser. In Pro Mode lees je die zelf."),
        new("cache", "CACHE", f => $"Je pc bewaart stukken van {f.Host}, zoals foto's, zodat de pagina de volgende keer sneller opent. Oude stukken zijn soms de reden dat een site er vreemd uitziet.")
    ];

    /// <summary>Een onveilige verbinding gaat altijd voor; anders elke site het volgende onderwerp.</summary>
    public static Lesson For(SiteFacts facts, int turn) =>
        !facts.Https && !(facts.Host is "localhost" or "[::1]" || facts.Host.StartsWith("127.")) ? Unsafe : All[(turn % All.Length + All.Length) % All.Length];
}

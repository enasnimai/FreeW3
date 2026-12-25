using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

public enum ConfigRestart { None, Engine }

/// <summary>Eén regel van about:config. Path is de eigenschap in BrowserSettings; de naam is hetzelfde met kleine letters vooraan.</summary>
public sealed class ConfigItem(string path, string text)
{
    public string Path => path;
    public string Name { get; init; } = string.Join('.', path.Split('.').Select(p => char.ToLowerInvariant(p[0]) + p[1..]));
    public string Text => text;
    public int Min { get; init; } = int.MinValue;
    public int Max { get; init; } = int.MaxValue;
    public string[] Choices { get; init; } = [];
    public ConfigRestart Restart { get; init; }
    /// <summary>Waar je dit wel wijzigt; dan is het hier alleen te lezen.</summary>
    public string Elsewhere { get; init; } = "";
    public bool Internal { get; init; }        // Houdt FreeW3 zelf bij; nooit "gewijzigd".
    public bool Hidden { get; init; }          // Kan een sleutel of wachtwoord bevatten.
    public string Flag { get; init; } = "";    // Een schakelaar van de motor in plaats van een eigenschap.
    public Func<string, string?>? Check { get; init; }

    private (object Owner, PropertyInfo Property) Find(BrowserSettings settings)
    {
        object owner = settings;
        var parts = path.Split('.');
        foreach (var part in parts[..^1]) owner = owner.GetType().GetProperty(part)!.GetValue(owner)!;
        return (owner, owner.GetType().GetProperty(parts[^1])!);
    }

    public Type Type(BrowserSettings settings) => Flag.Length > 0 ? typeof(bool) : Find(settings).Property.PropertyType;
    public bool IsSwitch(BrowserSettings settings) => Type(settings) == typeof(bool);

    public string Read(BrowserSettings settings)
    {
        if (Flag.Length > 0) return settings.EngineFlags.Contains(Flag) ? "true" : "false";
        var (owner, property) = Find(settings);
        return property.GetValue(owner) switch
        {
            null => "", bool on => on ? "true" : "false", string s => Hidden && s.Length > 0 ? "(verborgen)" : s, double d => d.ToString("0.##", CultureInfo.InvariantCulture),
            DateTime t => t == default ? "nooit" : t.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), System.Collections.ICollection list => list.Count == 0 ? "leeg" : $"{list.Count} in de lijst", { } other => other.ToString()!
        };
    }

    /// <returns>null als het lukte, anders wat er mis is.</returns>
    public string? Write(BrowserSettings settings, string value)
    {
        if (Elsewhere.Length > 0) return $"Dit wijzig je bij {Elsewhere}.";
        value = value.Trim();
        if (value.Length > 2000 || value.Any(char.IsControl)) return "Die waarde bevat tekens die niet mogen, of is te lang.";
        if (Choices.Length > 0 && !Choices.Contains(value)) return $"Kies uit: {string.Join(", ", Choices.Select(c => c.Length == 0 ? "(leeg)" : c))}.";
        var type = Type(settings);
        object result;
        if (type == typeof(bool)) { if (value is not ("true" or "false")) return "Gebruik true of false."; result = value == "true"; }
        else if (type == typeof(int))
        {
            if (!int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n) || n < Min || n > Max) return $"Gebruik een getal van {Min} tot {Max}.";
            result = n;
        }
        else if (type.IsEnum) result = Enum.Parse(type, value);
        else if (type == typeof(string)) { if (Check?.Invoke(value) is { } wrong) return wrong; result = value; }
        else return "Deze waarde is hier alleen te lezen.";
        if (Flag.Length > 0)
        {
            settings.EngineFlags.Remove(Flag);
            if ((bool)result) settings.EngineFlags.Add(Flag);
            return null;
        }
        var (owner, property) = Find(settings);
        property.SetValue(owner, result);
        return null;
    }
}

/// <summary>Alle instellingen van FreeW3 op naam, zoals about:config in Firefox.</summary>
public static class ConfigBook
{
    public const string Address = "about:config";
    public static bool IsAddress(string input) => input.Trim().TrimEnd('/').ToLowerInvariant() is Address or "freew3:config" or "about:about";

    private static string? CheckFeatures(string text) => Regex.IsMatch(text, "^[A-Za-z0-9_,:/.]*$") ? null : "Gebruik namen met komma's ertussen, bijvoorbeeld OverlayScrollbar,WebContentsForceDark.";
    private static string? CheckAgent(string text) => text.Any(c => c is < ' ' or > '~') ? "De User-Agent bevat tekens die niet mogen." : null;

    public static readonly ConfigItem[] Items =
    [
        new("HomePage", "Adres dat opent bij het starten en in een nieuw tabblad.") { Check = v => Uri.TryCreate(v, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? null : "Gebruik een volledig adres, bijvoorbeeld https://www.voorbeeld.be/." },
        new("Theme", "Uiterlijk van het venster.") { Choices = BrowserSettings.Themes },
        new("ProMode", "Pro Mode met het netwerkpaneel, Tools, Cookies en Firewall."),
        new("PanelTab", "Laatst gekozen tabblad in het netwerkpaneel.") { Elsewhere = "het netwerkpaneel", Internal = true },
        new("ShowFavoritesBar", "Balk met favorieten onder de adresbalk."),
        new("Favorites", "Je favorieten.") { Elsewhere = "Favorieten" },
        new("QuickLinks", "Snelkoppelingen op de startpagina.") { Elsewhere = "de startpagina" },
        new("IctBasics", "Uitleg over veilig surfen bij gevoelige sites."),
        new("Start.Background", "Achtergrond van de startpagina.") { Choices = StartLook.Backgrounds },
        new("Start.ShowLinks", "Snelkoppelingen op de startpagina tonen."), new("Start.ShowPrivacy", "Privacyknoppen op de startpagina tonen."),
        new("SearchEngine", "Zoekmachine. Leeg: FreeW3 vraagt het bij de eerste zoekopdracht.") { Choices = ["", .. SearchEngines.Known.Select(e => e.Id)] },
        new("CustomSearchName", "Naam van je eigen zoekmachine.") { Elsewhere = "de knop van de zoekmachine" }, new("CustomSearchUrl", "Adres van je eigen zoekmachine.") { Elsewhere = "de knop van de zoekmachine" },
        new("SearchSuggestions", "Suggesties tijdens het typen. Stuurt je tekst naar de zoekmachine."),
        new("AdBlockEnabled", "Reclame en trackers blokkeren."), new("AdBlockAllowedSites", "Sites waar reclame mag.") { Elsewhere = "de knop Adblock" }, new("FilterLists", "Lijsten van de adblocker.") { Elsewhere = "de knop Adblock" },
        new("PrivacyEnabled", "Privacy: geen geschiedenis, cookies of cache na het sluiten."),
        new("BlockThirdPartyCookies", "Cookies van andere sites weigeren.") { Restart = ConfigRestart.Engine },
        new("ThirdPartySites", "Sites waar cookies van derden mogen.") { Elsewhere = "Cookies" }, new("ProtectedCookieSites", "Sites waarvan de cookies altijd blijven.") { Elsewhere = "Cookies" },
        new("ClearCookiesOnExit", "Cookies wissen bij het afsluiten, behalve van beschermde sites."),
        new("VpnEnabled", "VPN voor alleen deze browser."), new("VpnMode", "Soort VPN.") { Elsewhere = "VPN-instellingen" },
        new("WireGuardConfig", "Configuratie van WireGuard. Bevat je sleutel en wordt niet getoond.") { Elsewhere = "VPN-instellingen", Hidden = true },
        new("ProxyAddress", "Adres van de proxy.") { Elsewhere = "VPN-instellingen", Hidden = true },
        new("Firewall", "Stand van de firewall.") { Elsewhere = "Firewall" }, new("FirewallCustom", "Zelf gekozen onderdelen van de firewall.") { Elsewhere = "Firewall" },
        new("FirewallSites", "Sites die in Slot open mogen.") { Elsewhere = "Firewall" }, new("FirewallInsecure", "Sites die zonder HTTPS mogen.") { Elsewhere = "Firewall" }, new("FirewallRules", "Je eigen regels.") { Elsewhere = "Firewall" },
        new("Container", "Downloads blijven versleuteld binnen FreeW3 tot je ze exporteert."), new("WindowsApps", "Bestanden uit de container mogen openen in programma's van Windows. Daarvoor komt er een gewone kopie op je pc."),
        new("LockOnUsbRemoval", "Op slot zodra je de USB-sleutel uittrekt."), new("LockAfterMinutes", "Op slot na zoveel minuten zonder toetsenbord of muis. 0 is nooit.") { Min = 0, Max = 1440 },
        new("Logging", "Logboek bijhouden, zonder bezochte adressen."),
        new("KeepPages", "Bezochte pagina's in de geschiedenis."), new("KeepTools", "Resultaten van tools in de geschiedenis."), new("KeepExpert", "Sessies in Pro Mode in de geschiedenis."),
        new("HistoryDays", "Hoeveel dagen de geschiedenis blijft. 0 is altijd.") { Min = 0, Max = 3650 },
        new("TorrentOnlyVpn", "Torrents werken alleen met de VPN aan."), new("Torrent", "Snelheid, wachtrij, delen en de rest.") { Elsewhere = "Torrents, Instellingen", Internal = true, Hidden = true },
        new("IrcServer", "Server voor IRC.") { Check = Host }, new("IrcPort", "Poort voor IRC.") { Min = 1, Max = 65535 }, new("IrcSecure", "Versleuteld verbinden met IRC."), new("IrcNick", "Bijnaam op IRC.") { Check = Word }, new("IrcChannels", "Kanalen om te openen.") { Check = Short },
        new("ToolShortcuts", "Snelkoppelingen naast Tools.") { Elsewhere = "het menu Tools" }, new("WakeAddress", "Laatst gebruikt MAC-adres bij Wake-on-LAN.") { Elsewhere = "Wake-on-LAN" },
        new("ShowPlaces", "Land en provider in het netwerkpaneel."), new("TrafficFloating", "Netwerkpaneel in een los venster.") { Elsewhere = "het netwerkpaneel", Internal = true }, new("TrafficMaximized", "Los netwerkpaneel op volledige grootte.") { Elsewhere = "het netwerkpaneel", Internal = true },
        new("TrafficWidth", "Breedte van het netwerkpaneel.") { Elsewhere = "het netwerkpaneel", Internal = true }, new("TrafficBounds", "Plaats van het losse netwerkpaneel.") { Elsewhere = "het netwerkpaneel", Internal = true },
        new("Extensions", "Je extensies.") { Elsewhere = "Extensies" }, new("ExtensionsInPrivate", "Extensies ook met Privacy aan.") { Elsewhere = "Extensies" },
        new("AutoUpdateEngine", "De motor (Edge WebView2) vanzelf bijwerken."), new("AutoUpdateApp", "Elke dag zoeken naar een nieuwe versie van FreeW3. Installeren gebeurt pas als je het vraagt."), new("LastAppCheckUtc", "Laatste keer dat naar een nieuwe FreeW3 gezocht is.") { Elsewhere = "de knop Update", Internal = true }, new("LastBackup", "Laatste back-up.") { Elsewhere = "Instellingen, Back-up", Internal = true }, new("LastEngineCheckUtc", "Laatste keer dat naar een nieuwe motor gezocht is.") { Elsewhere = "de knop van de motor", Internal = true },
        new("SettingsVersion", "Versie van dit instellingenbestand.") { Elsewhere = "FreeW3 zelf", Internal = true },

        new("Edge.Scripts", "JavaScript op websites. Zonder werkt bijna niets meer."), new("Edge.SmartScreen", "SmartScreen van Microsoft waarschuwt voor gevaarlijke sites en downloads."),
        new("Edge.SavePasswords", "Wachtwoorden bewaren in de motor."), new("Edge.Passkeys", "Wachtwoordsleutels van Windows aanbieden: Windows Hello en beveiligingssleutels. Uit: sites vragen je gewone wachtwoord."), new("Edge.Autofill", "Naam en adres automatisch invullen."), new("Edge.Dialogs", "Meldingen van websites tonen."),
        new("Edge.ErrorPages", "Foutpagina's van de motor."), new("Edge.ContextMenus", "Rechtermuismenu op pagina's."), new("Edge.Shortcuts", "Sneltoetsen van de motor, zoals Ctrl+F."), new("Edge.DevTools", "Ontwikkelhulpmiddelen met F12."),
        new("Edge.StatusBar", "Adres van een koppeling tonen als je erop wijst."), new("Edge.ZoomControl", "Zoomen met Ctrl en het muiswiel."), new("Edge.PinchZoom", "Zoomen met twee vingers."), new("Edge.Swipe", "Vegen om terug en vooruit te gaan."),
        new("Edge.ColorScheme", "Kleur van websites: 0 volgt het uiterlijk van FreeW3, 1 licht, 2 donker.") { Min = 0, Max = 2 }, new("Edge.Zoom", "Zoom in procent.") { Min = 25, Max = 500 },
        new("Edge.Language", "Taal van websites, bijvoorbeeld nl-BE. Leeg volgt Windows.") { Restart = ConfigRestart.Engine, Check = v => v.Length == 0 || EdgeOptions.IsLanguage(v) ? null : "De taal klopt niet. Gebruik bijvoorbeeld nl, nl-BE of en-US." },
        new("Edge.DownloadFolder", "Map voor downloads als de container uit staat. Leeg is de map Downloads.") { Check = v => v.Length == 0 || System.IO.Directory.Exists(v) ? null : "Die map bestaat niet." },
        new("Edge.UserAgent", "Hoe de browser zich voorstelt. Leeg is de gewone.") { Check = CheckAgent },

        .. EngineFlags.All.Select(f => new ConfigItem("EngineFlags", f.Text) { Name = "motor." + f.Id, Flag = f.Id, Restart = ConfigRestart.Engine }),
        new("EngineFeaturesOn", "Extra functies van Chromium aanzetten, met komma's ertussen. Een verkeerde keuze kan pagina's breken.") { Name = "motor.functiesAan", Restart = ConfigRestart.Engine, Check = CheckFeatures },
        new("EngineFeaturesOff", "Functies van Chromium uitzetten, met komma's ertussen. Dit kan ook beveiliging uitzetten.") { Name = "motor.functiesUit", Restart = ConfigRestart.Engine, Check = CheckFeatures },
    ];

    private static string? Short(string text) => text.Length > 200 ? "Dat is te lang." : null;
    private static string? Word(string text) => text.Contains(' ') || text.Length > 30 ? "Gebruik één woord van hoogstens 30 tekens." : null;
    private static string? Host(string text) => Uri.CheckHostName(text) == UriHostNameType.Unknown ? "Dat is geen geldige servernaam." : null;
}

/// <summary>Schakelaars waarmee de motor start. Alleen deze lijst kan aan: vrije schakelaars zouden de VPN of de beveiliging kunnen omzeilen.</summary>
public static class EngineFlags
{
    public sealed record Flag(string Id, string Text, string Switch, string On = "", string Off = "");

    public static readonly Flag[] All =
    [
        new("donkereSites", "Alle websites donker maken, ook als ze dat zelf niet kunnen.", "", On: "WebContentsForceDark"),
        new("zonderWebGL", "WebGL uitzetten. Minder herkenbaar voor trackers, maar kaarten en 3D werken dan niet.", "--disable-3d-apis"),
        new("zonderJit", "JavaScript zonder JIT: een kleiner aanvalsoppervlak. Zware sites en spelletjes worden een stuk trager.", "--js-flags=--jitless"),
        new("zonderQuic", "Geen HTTP/3 (QUIC) gebruiken, alleen HTTP/1.1 en HTTP/2.", "--disable-quic"),
        new("zonderAutoplay", "Video en geluid beginnen pas nadat je op de pagina klikt.", "--autoplay-policy=document-user-activation-required"),
        new("zonderVideokaart", "Tekenen met de processor. Helpt bij zwarte vlakken of flikkeren.", "--disable-gpu"),
        new("zonderSoepelScrollen", "Scrollen zonder animatie.", "--disable-smooth-scrolling"),
        new("zonderLettertypes", "Geen lettertypes van websites laden.", "--disable-remote-fonts")
    ];

    /// <summary>De schakelaars voor het starten. Onbekende namen in het bestand tellen niet mee.</summary>
    public static string Arguments(BrowserSettings settings)
    {
        var chosen = All.Where(f => settings.EngineFlags.Contains(f.Id)).ToList();
        static string Clean(string text) => Regex.IsMatch(text, "^[A-Za-z0-9_,:/.]*$") ? text.Trim(',') : "";
        // De motor leest maar één --enable-features; daarom alles samen.
        var on = string.Join(',', chosen.Select(f => f.On).Append(Clean(settings.EngineFeaturesOn)).Where(x => x.Length > 0));
        var off = string.Join(',', chosen.Select(f => f.Off).Append(Clean(settings.EngineFeaturesOff)).Where(x => x.Length > 0));
        return string.Join(' ', chosen.Select(f => f.Switch).Append(on.Length > 0 ? $"--enable-features={on}" : "").Append(off.Length > 0 ? $"--disable-features={off}" : "").Where(x => x.Length > 0));
    }
}

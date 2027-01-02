using System.IO;
using System.Text.Json;

namespace TransparentBrowser;

public enum VpnMode { WireGuard, Proxy }

/// <param name="Vpn">Het kenmerk van de VPN waarin deze favoriet opent; leeg is gewoon.</param>
public sealed record Favorite(string Title, string Url, string Folder = "", string Vpn = "");

public sealed record InstalledExtension(string Id, string Name, string Folder, string? Page, bool Enabled);

/// <summary>Instellingen die Edge zelf ook kent. De beginwaarden zijn die van de motor.</summary>
public sealed class EdgeOptions
{
    public bool Scripts { get; set; } = true;
    public bool SmartScreen { get; set; } = true;
    public bool SavePasswords { get; set; }
    public bool Autofill { get; set; } = true;
    public bool Passkeys { get; set; } = true;
    public bool Dialogs { get; set; } = true;
    public bool ErrorPages { get; set; } = true;
    public bool ContextMenus { get; set; } = true;
    public bool Shortcuts { get; set; } = true;
    public bool DevTools { get; set; } = true;
    public bool StatusBar { get; set; } = true;
    public bool ZoomControl { get; set; } = true;
    public bool PinchZoom { get; set; } = true;
    public bool Swipe { get; set; } = true;
    public int ColorScheme { get; set; } // 0 volgt Windows, 1 licht, 2 donker
    public int Zoom { get; set; } = 100;
    public string Language { get; set; } = "";
    public string DownloadFolder { get; set; } = "";
    public string UserAgent { get; set; } = "";

    public static bool IsLanguage(string text) => System.Text.RegularExpressions.Regex.IsMatch(text, "^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})*$");
}

/// <summary>Het uiterlijk van de ingebouwde startpagina.</summary>
public sealed class StartLook
{
    public static readonly string[] Backgrounds = ["foto", "freew3", "eigen", "blauw", "donker", "groen", "zand"];

    public string Background { get; set; } = "foto";
    public bool ShowLinks { get; set; } = true;
    public bool ShowPrivacy { get; set; } = true;

    /// <returns>false als de sleutel of waarde niet bestaat.</returns>
    public bool Set(string key, string value)
    {
        switch (key)
        {
            case "background" when Backgrounds.Contains(value): Background = value; return true;
            case "links": ShowLinks = value == "1"; return true;
            case "privacy": ShowPrivacy = value == "1"; return true;
            default: return false;
        }
    }
}

public sealed class BrowserSettings
{
    public string HomePage { get; set; } = StartPage.Url;
    public StartLook Start { get; set; } = new();
    public string SearchEngine { get; set; } = ""; // Leeg: vraag het bij de eerste zoekopdracht.
    public string CustomSearchName { get; set; } = "";
    public string CustomSearchUrl { get; set; } = "";
    public bool SearchSuggestions { get; set; } = true;
    public List<Favorite> QuickLinks { get; set; } =
    [
        new("YouTube", "https://www.youtube.com/"), new("Outlook", "https://outlook.live.com/mail/"),
        new("Wikipedia", "https://en.wikipedia.org/"), new("Amazon", "https://www.amazon.com.be/")
    ];
    public List<Favorite> Favorites { get; set; } = new();
    public bool ShowFavoritesBar { get; set; }
    public double TrafficWidth { get; set; } = 460;
    public bool TrafficFloating { get; set; }
    public bool TrafficHidden { get; set; }
    public bool TrafficMaximized { get; set; }
    public double[]? TrafficBounds { get; set; }
    public EdgeOptions Edge { get; set; } = new();
    public List<InstalledExtension> Extensions { get; set; } = new();
    public bool ExtensionsInPrivate { get; set; }
    public bool AdBlockEnabled { get; set; } = true;
    public List<string> AdBlockAllowedSites { get; set; } = new();
    /// <summary>De standaardlijsten tot en met 0.23. Wie er zelf andere koos, houdt die.</summary>
    private static readonly string[] OldLists =
    [
        "https://easylist.to/easylist/easylist.txt",
        "https://easylist.to/easylist/easyprivacy.txt",
        "https://easylist-downloads.adblockplus.org/easylistdutch.txt"
    ];
    public List<string> FilterLists { get; set; } =
    [
        .. OldLists,
        .. FilterListStore.UblockLists
    ];
    public bool VpnEnabled { get; set; }
    public VpnMode VpnMode { get; set; } = VpnMode.WireGuard;
    public string WireGuardConfig { get; set; } = "";
    public string WireGuardName { get; set; } = ""; // Naam van het bestand dat FreeW3 zelf bewaart.
    public string ProxyAddress { get; set; } = "";
    /// <summary>Wat er met cookies gebeurt als je de VPN aanzet: ask, clean of keep.</summary>
    public static readonly string[] VpnCookieChoices = ["ask", "clean", "keep"];
    public string VpnCookies { get; set; } = "ask";
    /// <summary>Favorieten in deze mappen openen in een venster met een eigen VPN.</summary>
    public Dictionary<string, string> FolderVpns { get; set; } = new();
    public int VpnWindowsMost { get; set; } = 3; // Elk venster heeft een eigen engine, en dat kost geheugen.
    public int SleepAfterMinutes { get; set; } = 60; // Zo lang niet bekeken: het tabblad slaapt. 0: nooit.
    public List<string> AwakeSites { get; set; } = new(); // Deze sites slapen nooit.
    public bool VpnEnglish { get; set; } // Met de VPN aan alleen Engels als taal doorgeven.
    public string SecureDns { get; set; } = ""; // Leeg: Windows zoekt namen op.
    public string SecureDnsHome { get; set; } = ""; // Namen die alleen je eigen netwerk kent.
    [System.Text.Json.Serialization.JsonIgnore] public string WebLanguage => VpnEnabled && VpnEnglish ? "en-US" : Edge.Language;
    public bool PrivacyEnabled { get; set; }
    /// <summary>Elke site een eigen, lichtjes andere vingerafdruk, en voordoen als gewone Edge.</summary>
    public bool FingerprintShield { get; set; } = true;
    public List<string> ShieldOffSites { get; set; } = new();
    /// <summary>DNT en Sec-GPC meesturen. Weinig browsers doen dat, dus het maakt je ook herkenbaarder.</summary>
    public bool PrivacySignals { get; set; }
    /// <summary>Camera, microfoon en zo: "adres|soort" met ja of nee.</summary>
    public Dictionary<string, bool> SiteRights { get; set; } = new();
    /// <summary>Bij het starten de tabbladen van de vorige keer openen.</summary>
    public bool RestoreTabs { get; set; }
    public int SettingsVersion { get; set; }
    public string Theme { get; set; } = Themes[0];
    public static readonly string[] Themes = ["freew3", "windows", "licht"];
    public bool ProMode { get; set; }
    public string PanelTab { get; set; } = "netwerk";
    public bool IctBasics { get; set; } = true;
    public bool BlockThirdPartyCookies { get; set; } = true;
    public List<string> ThirdPartySites { get; set; } = new(); // Hier mogen cookies van derden wel.
    public List<string> ProtectedCookieSites { get; set; } = new();
    public bool ClearCookiesOnExit { get; set; }
    public bool Logging { get; set; } = true;
    /// <summary>Downloads blijven versleuteld binnen FreeW3 tot je ze exporteert.</summary>
    public bool Container { get; set; } = true;
    /// <summary>Mogen programma's van Windows een bestand uit de container openen?</summary>
    public bool WindowsApps { get; set; }
    public bool TorrentOnlyVpn { get; set; } = true;
    public TorrentOptions Torrent { get; set; } = new();
    public string IrcServer { get; set; } = "irc.libera.chat";
    public int IrcPort { get; set; } = 6697;
    public string IrcNick { get; set; } = "";
    public string IrcChannels { get; set; } = "";
    public bool IrcSecure { get; set; } = true;
    /// <summary>De taal waarin je pagina's wilt lezen. Leeg: die van Windows.</summary>
    public string TranslateTo { get; set; } = "";
    /// <summary>Welke AI: een dienst (via de website), het kenmerk van een koppeling, of "none".</summary>
    public string AiDefault { get; set; } = "claude";
    /// <summary>Per taak een andere AI. Wat er niet in staat, volgt de gewone keuze.</summary>
    public Dictionary<string, string> AiTasks { get; set; } = new();
    public bool LockOnUsbRemoval { get; set; } = true;
    public int LockAfterMinutes { get; set; } = 15; // 0: nooit.
    public FirewallMode Firewall { get; set; }
    public List<string> FirewallSites { get; set; } = new(); // De lijst voor Slot.
    public List<string> FirewallInsecure { get; set; } = new(); // Mag zonder HTTPS.
    public List<FirewallRule> FirewallRules { get; set; } = new();
    /// <summary>Zelf gekozen wat geweigerd wordt; null: volgens de stand van de schuif.</summary>
    public FirewallParts? FirewallCustom { get; set; }
    /// <summary>Regels tot FreeW3 sluit; die komen nooit op schijf.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public List<FirewallRule> FirewallTemporary { get; } = new();
    [System.Text.Json.Serialization.JsonIgnore] public IEnumerable<FirewallRule> AllFirewallRules => FirewallRules.Concat(FirewallTemporary);
    public List<string> EngineFlags { get; set; } = new(); // Zie about:config.
    public string EngineFeaturesOn { get; set; } = "";
    public string EngineFeaturesOff { get; set; } = "";
    public bool AutoUpdateEngine { get; set; } = true;
    public bool HideLocalAddresses { get; set; } = true;
    public bool Gatekeeper { get; set; } = true;
    public bool BlockTelemetry { get; set; } = true;
    /// <summary>Servers die je zelf blokkeerde of net toeliet voor de motor.</summary>
    public List<string> EngineBlocked { get; set; } = [];
    public List<string> EngineAllowed { get; set; } = [];
    public string EngineStrictness { get; set; } = "Normal"; // Normal, Strict of Needed.
    [System.Text.Json.Serialization.JsonIgnore]
    public EngineRules EngineRules => new(Enum.TryParse<EngineLevel>(EngineStrictness, out var level) && level is EngineLevel.Strict or EngineLevel.Needed ? level : EngineLevel.Normal, BlockTelemetry, Edge.SmartScreen, EngineBlocked, EngineAllowed);
    /// <summary>Sites met een gewone naam die op je thuisnetwerk staan en die je zelf opende.</summary>
    public List<string> HomeSites { get; set; } = [];
    public bool AutoUpdateApp { get; set; } = true; // Zoeken en vragen; installeren doe je zelf.
    public string SkippedVersion { get; set; } = "";
    public DateTime LastAppCheckUtc { get; set; }
    public bool KeepPages { get; set; } = true;
    public bool KeepTools { get; set; } = true;
    public bool KeepExpert { get; set; } = true;
    public int HistoryDays { get; set; } = 90; // 0: altijd
    public List<string> ToolShortcuts { get; set; } = new();
    public bool ShowPlaces { get; set; } = true; // Land en provider in het netwerkpaneel.
    public string WakeAddress { get; set; } = "";
    public DateTime LastBackup { get; set; }
    public string BackupPlace { get; set; } = "";
    public string SavePageAs { get; set; } = "Pdf"; // Hoe je een pagina het laatst bewaarde.
    public string AiPicked { get; set; } = ""; // Welke AI-keuze uit het installatieprogramma al overgenomen is.
    public string ExtrasDone { get; set; } = ""; // Welke keuze uit het installatieprogramma al opgehaald is.
    public DateTime LastEngineCheckUtc { get; set; }

    /// <summary>FreeW3 is hier nog nooit gebruikt.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool IsNew { get; private set; }

    private string _path = "";

    public static BrowserSettings Load(string path)
    {
        BrowserSettings? settings = null;
        try
        {
            if (File.Exists(path)) settings = JsonSerializer.Deserialize<BrowserSettings>(Secrets.Uncover(File.ReadAllBytes(path)));
        }
        catch (JsonException)
        {
            File.Move(path, path + ".beschadigd", overwrite: true);
        }
        if (settings is null && !File.Exists(path) && !File.Exists(path + ".beschadigd")) (settings = new BrowserSettings()).IsNew = true;
        settings ??= new BrowserSettings();
        settings._path = path;
        if (!Enum.IsDefined(settings.Firewall)) settings.Firewall = FirewallMode.Normal;
        // Tot 0.9 stond de privémodus vanzelf aan; sinds 0.10 kies je hem zelf.
        if (settings.SettingsVersion < 10) (settings.PrivacyEnabled, settings.SettingsVersion) = (false, 10);
        // 0.11 zette een donkere achtergrond; sinds 0.12 is de foto van Transparent Browser weer de standaard.
        if (settings.SettingsVersion < 12) (settings.Start.Background, settings.SettingsVersion) = (settings.Start.Background == "freew3" ? "foto" : settings.Start.Background, 12);
        // De lijsten van uBlock Origin erbij, behalve voor wie zelf koos wat er in de lijst staat.
        if (settings.SettingsVersion is >= 12 and < 13 && settings.FilterLists.ToHashSet().SetEquals(OldLists)) settings.FilterLists.AddRange(FilterListStore.UblockLists);
        if (settings.SettingsVersion == 12) settings.SettingsVersion = 13;
        // Tot 0.21.0 hadden de schakelaars van de motor Nederlandse namen.
        settings.EngineFlags = settings.EngineFlags.Select(TransparentBrowser.EngineFlags.Rename).Distinct().ToList();
        if (settings.HomePage == "https://duckduckgo.com/") settings.HomePage = StartPage.Url; // De startpagina van 0.4 en 0.5.
        return settings;
    }

    /// <summary>De instellingen voor een venster met een eigen VPN: die van het hoofdvenster, altijd privé. Ze komen nooit op schijf.</summary>
    public static BrowserSettings ForVpnWindow(VpnWindowStart start)
    {
        var settings = JsonSerializer.Deserialize<BrowserSettings>(start.Settings) ?? new BrowserSettings();
        (settings.PrivacyEnabled, settings.ExtensionsInPrivate, settings.RestoreTabs, settings.Logging) = (true, false, false, false);
        settings.Container = true; // Anders bleef een download leesbaar achter, en kwam ze nooit in het hoofdvenster.
        (settings.VpnEnabled, settings.VpnMode, settings.ProxyAddress) = (true, start.Vpn.Proxy.Length > 0 ? VpnMode.Proxy : VpnMode.WireGuard, start.Vpn.Proxy);
        (settings.WireGuardConfig, settings.WireGuardName) = (start.Vpn.Config.Length > 0 ? WireGuardFile.Inside : "", start.Vpn.Name);
        // Bijwerken, back-ups, koppelingen en torrents horen bij het hoofdvenster.
        (settings.AutoUpdateApp, settings.AutoUpdateEngine, settings.BackupPlace, settings.Torrent) = (false, false, "", new TorrentOptions());
        // Sleutels van een AI blijven in het hoofdvenster. Geen AI dus, en zeker niet ongevraagd een andere.
        if (!AiChoice.IsService(settings.AiDefault)) settings.AiDefault = AiChoice.None;
        foreach (var task in settings.AiTasks.Where(t => t.Value.Length > 0 && !AiChoice.IsService(t.Value)).ToList()) settings.AiTasks[task.Key] = AiChoice.None;
        return settings;
    }

    public void Save()
    {
        if (_path.Length == 0) return; // In een VPN-venster blijft niets bewaard.
        Secrets.Write(_path, Secrets.Cover(JsonSerializer.SerializeToUtf8Bytes(this, new JsonSerializerOptions { WriteIndented = true })));
    }

    /// <summary>Eén regel per site en doel; de nieuwste geldt.</summary>
    public void SetFirewallRule(string site, string target, bool allow) => SetFirewallRule(new FirewallRule(site, target, allow));

    public void SetFirewallRule(FirewallRule rule, bool temporary = false)
    {
        FirewallRules.RemoveAll(r => r.Same(rule));
        FirewallTemporary.RemoveAll(r => r.Same(rule));
        (temporary ? FirewallTemporary : FirewallRules).Add(rule);
    }

    /// <summary>Laat een site toe die als pagina geweigerd werd.</summary>
    public void TrustSite(string site, FirewallReason reason)
    {
        var list = reason == FirewallReason.Insecure ? FirewallInsecure : FirewallSites;
        if (!list.Contains(site)) list.Add(site);
    }

    public bool IsShieldOff(string? pageUrl) =>
        Uri.TryCreate(pageUrl, UriKind.Absolute, out var uri)
        && Domains.BestMatch(ShieldOffSites.ToArray(), uri.IdnHost.ToLowerInvariant()) > 0;

    public bool IsSiteAllowed(string? pageUrl) =>
        Uri.TryCreate(pageUrl, UriKind.Absolute, out var uri)
        && Domains.BestMatch(AdBlockAllowedSites.ToArray(), uri.IdnHost.ToLowerInvariant()) > 0;
}

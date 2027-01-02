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
            null => "", bool on => on ? "true" : "false", string s => Hidden && s.Length > 0 ? "(hidden)" : s, double d => d.ToString("0.##", CultureInfo.InvariantCulture),
            DateTime t => t == default ? "never" : t.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), System.Collections.ICollection list => list.Count == 0 ? "empty" : $"{list.Count} in the list", { } other => other.ToString()!
        };
    }

    /// <returns>null als het lukte, anders wat er mis is.</returns>
    public string? Write(BrowserSettings settings, string value)
    {
        if (Elsewhere.Length > 0) return $"You change this in {Elsewhere}.";
        value = value.Trim();
        if (value.Length > 2000 || value.Any(char.IsControl)) return "That value contains characters that are not allowed, or is too long.";
        if (Choices.Length > 0 && !Choices.Contains(value)) return $"Choose from: {string.Join(", ", Choices.Select(c => c.Length == 0 ? "(empty)" : c))}.";
        var type = Type(settings);
        object result;
        if (type == typeof(bool)) { if (value is not ("true" or "false")) return "Use true or false."; result = value == "true"; }
        else if (type == typeof(int))
        {
            if (!int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n) || n < Min || n > Max) return $"Use a number from {Min} to {Max}.";
            result = n;
        }
        else if (type.IsEnum) result = Enum.Parse(type, value);
        else if (type == typeof(string)) { if (Check?.Invoke(value) is { } wrong) return wrong; result = value; }
        else return "This value is read-only here.";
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

    private static string? CheckFeatures(string text) => Regex.IsMatch(text, "^[A-Za-z0-9_,:/.]*$") ? null : "Use names separated by commas, for example OverlayScrollbar,WebContentsForceDark.";
    private static string? CheckAgent(string text) => text.Any(c => c is < ' ' or > '~') ? "The User-Agent contains characters that are not allowed." : null;

    public static readonly ConfigItem[] Items =
    [
        new("HomePage", "Address that opens at startup and in a new tab.") { Check = v => Uri.TryCreate(v, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? null : "Use a full address, for example https://www.example.com/." },
        new("Theme", "Appearance of the window.") { Choices = BrowserSettings.Themes },
        new("ProMode", "Pro Mode with the network panel, and Cookies, Firewall and network tools in the Toolbox."),
        new("PanelTab", "Last selected tab in the network panel.") { Elsewhere = "the network panel", Internal = true },
        new("ShowFavoritesBar", "Favorites bar below the address bar."),
        new("Favorites", "Your favorites.") { Elsewhere = "Favorites" },
        new("QuickLinks", "Shortcuts on the start page.") { Elsewhere = "the start page" },
        new("IctBasics", "Tips about safe browsing on sensitive sites."),
        new("Start.Background", "Background of the start page.") { Choices = StartLook.Backgrounds },
        new("Start.ShowLinks", "Show shortcuts on the start page."), new("Start.ShowPrivacy", "Show privacy buttons on the start page."),
        new("SearchEngine", "Search engine. Empty: FreeW3 asks at the first search.") { Choices = ["", .. SearchEngines.Known.Select(e => e.Id)] },
        new("CustomSearchName", "Name of your own search engine.") { Elsewhere = "the search engine button" }, new("CustomSearchUrl", "Address of your own search engine.") { Elsewhere = "the search engine button" },
        new("SearchSuggestions", "Suggestions while typing. Sends your text to the search engine."),
        new("AdBlockEnabled", "Block ads and trackers."), new("AdBlockAllowedSites", "Sites where ads are allowed.") { Elsewhere = "the Adblock button" }, new("FilterLists", "Ad blocker lists.") { Elsewhere = "the Adblock button" },
        new("PrivacyEnabled", "Privacy: no history, cookies or cache after closing."),
        new("FingerprintShield", "Fingerprint protection: every site sees a slightly different PC, and FreeW3 presents itself as ordinary Edge."), new("ShieldOffSites", "Sites without fingerprint protection.") { Elsewhere = "right-click on the Privacy button" },
        new("SiteRights", "Which sites may use your camera, microphone, location and so on.") { Elsewhere = "Site permissions, right-click the Privacy button" },
        new("RestoreTabs", "Open the tabs of last time at startup. Never in Privacy."),
        new("SleepAfterMinutes", "Minutes until a tab you do not look at goes to sleep. 0 is never.") { Min = 0, Max = 1440 },
        new("AwakeSites", "Sites whose tabs never sleep.") { Elsewhere = "right-click a tab" },
        new("FolderVpns", "Folders with favorites that open in a VPN window.") { Elsewhere = "Manage favorites", Internal = true },
        new("VpnWindowsMost", "How many VPN windows can be open at once.") { Min = 1, Max = 10 },
        new("PrivacySignals", "Ask sites not to track you (DNT and Sec-GPC). Few browsers do, so it also makes you easier to recognize."),
        new("BlockThirdPartyCookies", "Refuse cookies from other sites.") { Restart = ConfigRestart.Engine },
        new("ThirdPartySites", "Sites where third-party cookies are allowed.") { Elsewhere = "Cookies" }, new("ProtectedCookieSites", "Sites whose cookies always stay.") { Elsewhere = "Cookies" },
        new("ClearCookiesOnExit", "Erase cookies on exit, except from protected sites."),
        new("VpnEnabled", "VPN for this browser only."), new("VpnMode", "Type of VPN.") { Elsewhere = "VPN settings" },
        new("VpnCookies", "Cookies of websites when you turn the VPN on: ask, clean or keep.") { Choices = BrowserSettings.VpnCookieChoices },
        new("VpnEnglish", "Tell websites only English as your language while the VPN is on.") { Restart = ConfigRestart.Engine },
        new("SecureDns", "Encrypted DNS when the VPN is off: quad9, mullvad, adguard, cloudflare or your own https address. Empty: Windows looks names up.") { Check = TransparentBrowser.SecureDns.Check },
        new("SecureDnsHome", "Names that only your own network knows, such as office.example.com, separated by commas. Encrypted DNS leaves those to Windows.") { Check = v => Regex.IsMatch(v, @"^[A-Za-z0-9.,\s-]*$") ? null : "Use names separated by commas, for example office.example.com, nas.example.com." },
        new("WireGuardConfig", "WireGuard configuration. Contains your key and is not shown.") { Elsewhere = "VPN settings", Hidden = true },
        new("WireGuardName", "Name of the WireGuard file FreeW3 keeps.") { Elsewhere = "VPN settings" },
        new("ProxyAddress", "Address of the proxy.") { Elsewhere = "VPN settings", Hidden = true },
        new("Firewall", "Firewall level.") { Elsewhere = "Firewall" }, new("FirewallCustom", "Firewall parts you chose yourself.") { Elsewhere = "Firewall" },
        new("FirewallSites", "Sites allowed to open in Lockdown.") { Elsewhere = "Firewall" }, new("FirewallInsecure", "Sites allowed without HTTPS.") { Elsewhere = "Firewall" }, new("FirewallRules", "Your own rules.") { Elsewhere = "Firewall" },
        new("Container", "Downloads stay encrypted inside FreeW3 until you export them."), new("WindowsApps", "Files from the container may open in Windows programs. This puts an ordinary copy on your PC."),
        new("LockOnUsbRemoval", "Lock as soon as you remove the USB key."), new("LockAfterMinutes", "Lock after this many minutes without keyboard or mouse. 0 is never.") { Min = 0, Max = 1440 },
        new("Logging", "Keep a log, without visited addresses."),
        new("KeepPages", "Visited pages in the history."), new("KeepTools", "Tool results in the history."), new("KeepExpert", "Pro Mode sessions in the history."),
        new("HistoryDays", "How many days the history is kept. 0 is forever.") { Min = 0, Max = 3650 },
        new("AiDefault", "Which AI you use.") { Elsewhere = "Settings, AI" }, new("AiTasks", "Another AI for some tasks.") { Elsewhere = "Settings, AI" },
        new("TranslateTo", "The language you want to read pages in, for example nl. Empty: the language of Windows.") { Check = Word },
        new("TorrentOnlyVpn", "Torrents only work with the VPN on."), new("Torrent", "Speed, queue, seeding and the rest.") { Elsewhere = "Torrents, Settings", Internal = true, Hidden = true },
        new("IrcServer", "IRC server.") { Check = Host }, new("IrcPort", "IRC port.") { Min = 1, Max = 65535 }, new("IrcSecure", "Use an encrypted connection for IRC."), new("IrcNick", "Nickname on IRC.") { Check = Word }, new("IrcChannels", "Channels to open.") { Check = Short },
        new("ToolShortcuts", "Shortcuts next to Toolbox.") { Elsewhere = "the Toolbox" }, new("WakeAddress", "Last MAC address used with Wake-on-LAN.") { Elsewhere = "Wake-on-LAN" },
        new("ShowPlaces", "Country and provider in the network panel."), new("TrafficFloating", "Network panel in a separate window.") { Elsewhere = "the network panel", Internal = true }, new("TrafficHidden", "Network panel hidden while Pro Mode is on.") { Elsewhere = "the network panel", Internal = true }, new("TrafficMaximized", "Separate network panel maximized.") { Elsewhere = "the network panel", Internal = true },
        new("TrafficWidth", "Width of the network panel.") { Elsewhere = "the network panel", Internal = true }, new("TrafficBounds", "Position of the separate network panel.") { Elsewhere = "the network panel", Internal = true },
        new("Extensions", "Your extensions.") { Elsewhere = "Extensions" }, new("ExtensionsInPrivate", "Extensions also with Privacy on.") { Elsewhere = "Extensions" },
        new("Gatekeeper", "All traffic of the engine passes through FreeW3, which shows it and can block it.") { Restart = ConfigRestart.Engine }, new("BlockTelemetry", "Block Microsoft usage data (telemetry) of the engine."),
        new("EngineStrictness", "How strict FreeW3 is for the engine: Normal, Strict or Needed (only what is needed).") { Elsewhere = "Toolbox, Engine traffic" }, new("EngineBlocked", "Servers you blocked for the engine.") { Elsewhere = "Toolbox, Engine traffic" }, new("EngineAllowed", "Servers you allowed for the engine.") { Elsewhere = "Toolbox, Engine traffic" },
        new("HomeSites", "Sites with an ordinary name on your home network that you opened yourself.") { Elsewhere = "FreeW3 itself", Internal = true },
        new("HideLocalAddresses", "Video calls do not show sites the addresses of your home network. Turn it off if a call does not connect.") { Restart = ConfigRestart.Engine }, new("AutoUpdateEngine", "Update the engine (Edge WebView2) automatically."), new("AutoUpdateApp", "Look for a new version of FreeW3 at every start and unlock, and ask if you want it. It is only installed when you say yes."), new("SkippedVersion", "The version of FreeW3 you do not want to be asked about."), new("LastAppCheckUtc", "Last time FreeW3 looked for a new version.") { Elsewhere = "the Update button", Internal = true }, new("BackupPlace", "Folder of your last backup.") { Elsewhere = "Settings, Backup", Internal = true }, new("LastBackup", "Last backup.") { Elsewhere = "Settings, Backup", Internal = true }, new("SavePageAs", "How you saved a page the last time.") { Elsewhere = "Save as on a page", Internal = true }, new("AiPicked", "Which AI choice in the installer FreeW3 has taken over.") { Elsewhere = "the installer", Internal = true, Hidden = true }, new("ExtrasDone", "Which choice of extra components from the installer has been dealt with.") { Elsewhere = "Toolbox, Components", Internal = true }, new("LastEngineCheckUtc", "Last time FreeW3 looked for a new engine.") { Elsewhere = "the engine button", Internal = true },
        new("SettingsVersion", "Version of this settings file.") { Elsewhere = "FreeW3 itself", Internal = true },

        new("Edge.Scripts", "JavaScript on websites. Almost nothing works without it."), new("Edge.SmartScreen", "Microsoft SmartScreen warns about dangerous sites and downloads."),
        new("Edge.SavePasswords", "Save passwords in the engine."), new("Edge.Passkeys", "Offer Windows passkeys: Windows Hello and security keys. Off: sites ask for your regular password."), new("Edge.Autofill", "Fill in name and address automatically."), new("Edge.Dialogs", "Show messages from websites."),
        new("Edge.ErrorPages", "Error pages of the engine."), new("Edge.ContextMenus", "Right-click menu on pages."), new("Edge.Shortcuts", "Shortcut keys of the engine, such as Ctrl+F."), new("Edge.DevTools", "Developer tools with F12."),
        new("Edge.StatusBar", "Show a link's address when you point at it."), new("Edge.ZoomControl", "Zoom with Ctrl and the mouse wheel."), new("Edge.PinchZoom", "Zoom with two fingers."), new("Edge.Swipe", "Swipe to go back and forward."),
        new("Edge.ColorScheme", "Color of websites: 0 follows FreeW3's appearance, 1 light, 2 dark.") { Min = 0, Max = 2 }, new("Edge.Zoom", "Zoom in percent.") { Min = 25, Max = 500 },
        new("Edge.Language", "Language of websites, for example en-GB. Empty follows Windows.") { Restart = ConfigRestart.Engine, Check = v => v.Length == 0 || EdgeOptions.IsLanguage(v) ? null : "The language is not valid. Use for example en, en-GB or nl-BE." },
        new("Edge.DownloadFolder", "Folder for downloads when the container is off. Empty is the Downloads folder.") { Check = v => v.Length == 0 || System.IO.Directory.Exists(v) ? null : "That folder does not exist." },
        new("Edge.UserAgent", "How the browser introduces itself. Empty is the normal one.") { Check = CheckAgent },

        .. EngineFlags.All.Select(f => new ConfigItem("EngineFlags", f.Text) { Name = "engine." + f.Id, Flag = f.Id, Restart = ConfigRestart.Engine }),
        new("EngineFeaturesOn", "Turn on extra Chromium features, separated by commas. A wrong choice can break pages.") { Name = "engine.featuresOn", Restart = ConfigRestart.Engine, Check = CheckFeatures },
        new("EngineFeaturesOff", "Turn off Chromium features, separated by commas. This can also turn off security.") { Name = "engine.featuresOff", Restart = ConfigRestart.Engine, Check = CheckFeatures },
    ];

    private static string? Short(string text) => text.Length > 200 ? "That is too long." : null;
    private static string? Word(string text) => text.Contains(' ') || text.Length > 30 ? "Use one word of at most 30 characters." : null;
    private static string? Host(string text) => Uri.CheckHostName(text) == UriHostNameType.Unknown ? "That is not a valid server name." : null;
}

/// <summary>Schakelaars waarmee de motor start. Alleen deze lijst kan aan: vrije schakelaars zouden de VPN of de beveiliging kunnen omzeilen.</summary>
public static class EngineFlags
{
    public sealed record Flag(string Id, string Text, string Switch, string On = "", string Off = "");

    public static readonly Flag[] All =
    [
        new("darkSites", "Make all websites dark, even if they cannot do so themselves.", "", On: "WebContentsForceDark"),
        new("noWebGL", "Turn off WebGL. Less recognizable to trackers, but maps and 3D will not work.", "--disable-3d-apis"),
        new("noJit", "JavaScript without JIT: a smaller attack surface. Heavy sites and games become a lot slower.", "--js-flags=--jitless"),
        new("noQuic", "Do not use HTTP/3 (QUIC), only HTTP/1.1 and HTTP/2.", "--disable-quic"),
        new("noAutoplay", "Video and sound only start after you click on the page.", "--autoplay-policy=document-user-activation-required"),
        new("noGpu", "Draw with the processor. Helps with black areas or flickering.", "--disable-gpu"),
        new("noSmoothScrolling", "Scroll without animation.", "--disable-smooth-scrolling"),
        new("noWebFonts", "Do not load fonts from websites.", "--disable-remote-fonts")
    ];

    /// <summary>Oude Nederlandse naam naar de huidige.</summary>
    public static string Rename(string id) => id switch
    {
        "donkereSites" => "darkSites", "zonderWebGL" => "noWebGL", "zonderJit" => "noJit", "zonderQuic" => "noQuic", "zonderAutoplay" => "noAutoplay",
        "zonderVideokaart" => "noGpu", "zonderSoepelScrollen" => "noSmoothScrolling", "zonderLettertypes" => "noWebFonts", _ => id
    };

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

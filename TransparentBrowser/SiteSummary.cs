namespace TransparentBrowser;

/// <summary>Wat FreeW3 op een site doet, zonder vaktaal. false: daar let je best zelf op; null: gewoon ter info.</summary>
public static class SiteSummary
{
    public static List<(bool? Good, string Text)> Lines(BrowserSettings settings, string url, int blocked, int refused, bool connected)
    {
        var uri = new Uri(url);
        bool secure = uri.Scheme == "https";
        static string Count(int n, string one, string more) => n == 1 ? $"1 {one}" : $"{n} {more}";
        return
        [
            (secure, secure ? "Nobody on the way can read what you send and receive here." : "Not encrypted: others on the network can read along. Do not enter passwords here."),
            !settings.AdBlockEnabled ? (false, "The ad blocker is off.") : settings.IsSiteAllowed(url) ? (false, "You allow ads and trackers on this site.") : (true, blocked == 0 ? "No ads or trackers found." : $"{Count(blocked, "ad or tracker", "ads and trackers")} blocked."),
            (true, $"Firewall: {TransparentBrowser.Firewall.Name(settings)}{(refused > 0 ? $", {Count(refused, "connection", "connections")} denied" : "")}."),
            settings.BlockThirdPartyCookies && !ThirdParty(settings, uri) ? (true, "Other companies cannot follow you here with cookies.") : (false, "Other companies may set cookies here."),
            settings.FingerprintShield && !settings.IsShieldOff(url) ? (true, "Harder to recognize your PC.") : (false, "Fingerprint protection is off here."),
            settings.Edge.SmartScreen ? (true, "Microsoft SmartScreen warns about dangerous sites.") : (false, "SmartScreen is off: no warning for dangerous sites."),
            settings.VpnEnabled ? connected ? (true, "The VPN hides your own address.") : (false, "The VPN is on but not connected. Nothing is loaded.") : (null, "No VPN: the site sees your own address, as usual.")
        ];
    }

    private static bool ThirdParty(BrowserSettings settings, Uri uri) => Domains.BestMatch(settings.ThirdPartySites.ToArray(), uri.IdnHost.ToLowerInvariant()) > 0;
}

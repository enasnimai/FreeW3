using System.Net.Http;
using System.Net.Sockets;

namespace TransparentBrowser;

// De poortwachter: al het verkeer van de motor langs een eigen doorgang.
public partial class MainWindow
{
    private Gatekeeper? _gate;
    private string _gateState = "";
    private readonly HashSet<string> _toldStrict = []; // Een keer per dienst is genoeg.

    /// <summary>Start de doorgang, of legt uit waarom dat hier niet kan. Dan werkt alles zoals vroeger, ook de VPN.</summary>
    private void OpenGate()
    {
        _gate?.Dispose();
        _gate = null;
        if (!_settings.Gatekeeper) { _gateState = "The gatekeeper is off (about:config, Gatekeeper). FreeW3 does not see what the engine does by itself."; return; }
        // Een http-proxy laat vaak alleen poort 443 door zoals wij het vragen; de motor kan er zelf beter mee overweg.
        if (_route is { Scheme: not "socks5" }) { _gateState = "The gatekeeper does not work with an http proxy. The engine uses your proxy directly."; return; }
        if (_route is null && UsesSystemProxy()) { _gateState = "Windows uses a proxy on this network. The engine follows it directly, so the gatekeeper is off."; return; }
        try
        {
            _gate = new Gatekeeper(() => new(_settings.VpnEnabled && _route is null, _route), h => EngineServices.Denied(h, _settings.EngineRules));
            _gate.Seen += async contact =>
            {
                bool stopped = EngineServices.Denied(contact.Host, _settings.EngineRules); // Zoals het op dat moment was.
                await Task.Delay(3000); // Vraagt een pagina er zo meteen om, dan is het geen eigen contact van de motor.
                if (contact.ByEngine) await Dispatcher.InvokeAsync(() => AddTraffic($"ENGINE   CONNECT {contact.Host}", EngineServices.Of(contact.Host)?.Text ?? "no page asked for this", stopped: stopped));
                if (EngineServices.Why(contact.Host, _settings.EngineRules) == EngineDenial.Level && EngineServices.Of(contact.Host) is { From: EngineLevel.Needed } service)
                    await Dispatcher.InvokeAsync(() => { if (_toldStrict.Add(service.Ending)) StatusText.Text = $"Blocked by your strictness: {service.Ending} ({service.Text}). You can allow it in Toolbox, Engine traffic."; });
            };
            foreach (var host in _ownSites.Concat(_settings.HomeSites).Concat(_settings.PrivacyEnabled ? _privateSites : [])) _gate.Opened(host);
            _gate.AtHome += host => Dispatcher.InvokeAsync(() =>
            {
                if (_settings.PrivacyEnabled || _settings.HomeSites.Contains(host)) return;
                _settings.HomeSites = [.. _settings.HomeSites.TakeLast(199), host];
                _settings.Save();
            });
            _gateState = "The gatekeeper is on.";
        }
        catch (SocketException ex)
        {
            _gateState = $"The gatekeeper could not start: {ex.Message}";
            Log.Error(Log.Problem, _gateState);
        }
    }

    private readonly HashSet<string> _ownSites = [];
    /// <summary>Gekozen terwijl Privacy aanstond; dat vergeten we daarna.</summary>
    private readonly HashSet<string> _privateSites = [];

    /// <summary>Jij koos dit adres, niet een website.</summary>
    private void ChoseSite(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return;
        var sites = _settings.PrivacyEnabled ? _privateSites : _ownSites;
        if (sites.Count > 2000) sites.Clear();
        sites.Add(uri.IdnHost);
        _gate?.Opened(uri.IdnHost);
    }

    /// <summary>Een pagina op je eigen netwerk mag wel naar je andere toestellen verwijzen, bijvoorbeeld een overzicht van je servers.</summary>
    private void FollowFromHome(string from, string to)
    {
        if (_gate is { } gate && Uri.TryCreate(from, UriKind.Absolute, out var page) && page.Scheme is ("http" or "https") && gate.IsAtHome(page.IdnHost)) ChoseSite(to);
    }

    private static bool UsesSystemProxy()
    {
        try { var site = new Uri("https://www.example.com/"); return HttpClient.DefaultProxy.GetProxy(site) is { } proxy && proxy != site; }
        catch (Exception ex) when (ex is InvalidOperationException or PlatformNotSupportedException) { return false; }
    }

    private void FollowNetwork() => System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += (_, _) => { _gate?.NetworkChanged(); SecureDns.Active?.Forget(); };

    private async Task ShowEngineTrafficAsync()
    {
        if (AllTabs.FirstOrDefault(t => t.Inner is EnginePage) is { } open) { await ShowTabAsync(open); return; }
        await OpenInnerAsync(new EnginePage(_settings, () => _gate, () => _gateState, text => AskAi("engine", text)) { AsksAi = AiFor("engine") is not null }, "Engine traffic");
    }
}

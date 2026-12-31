using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;

namespace TransparentBrowser;

// Nieuwe versies van FreeW3 zelf.
public partial class MainWindow
{
    private UpdateOffer? _offer;
    private bool _updating;
    /// <summary>Gaat de VPN aan of uit, dan mag een download niet langs de oude weg doorlopen.</summary>
    private CancellationTokenSource _updateStop = new();
    /// <summary>Deze versie is al opgehaald en nagekeken.</summary>
    private UpdateOffer? _ready;
    private string UpdateFolder => Path.Combine(DataFolder, "updates");
    private readonly System.Windows.Threading.DispatcherTimer _appTimer = new() { Interval = TimeSpan.FromHours(1) };

    private string _askedFor = ""; // Welke versie sinds het aanmelden al voorgesteld is.
    private bool _lookedOnce, _suggesting;

    /// <summary>Bij het starten, en daarna elk uur: is het weer een dag geleden?</summary>
    private async Task FollowAppAsync()
    {
        if (!UpdateSource.Built.Ready) return;
        if (Updater.Installed && await Task.Run(() => Updater.Waiting(UpdateFolder, UpdateSource.Built.Key, Updater.Current)) is { } waiting)
        {
            _offer = _ready = waiting;
            StatusText.Text = $"FreeW3 {waiting.Version} is ready. Click 'Update' to install it.";
            ShowButtons();
        }
        _appTimer.Tick += async (_, _) => await LookAsync(TimeSpan.FromHours(24));
        _appTimer.Start();
        await LookAsync(BetweenSignIns);
    }

    /// <summary>Wie vlak na elkaar opent en sluit, hoeft niet telkens opnieuw naar GitHub.</summary>
    private static readonly TimeSpan BetweenSignIns = TimeSpan.FromMinutes(1);

    /// <summary>Je hebt FreeW3 net ontgrendeld.</summary>
    private async Task SignedInAsync()
    {
        _askedFor = "";
        if (_appTimer.IsEnabled) await LookAsync(BetweenSignIns); // Anders is het starten nog bezig, en dat zoekt zelf.
    }

    private async Task LookAsync(TimeSpan between)
    {
        if (!_settings.AutoUpdateApp || _leaving) return;
        // Was de VPN bij het aanmelden nog niet klaar, dan telt de eerste keer daarna als aanmelden.
        if (DateTime.UtcNow - _settings.LastAppCheckUtc > (_lookedOnce ? between : BetweenSignIns)) await CheckAppAsync(asked: false);
        await SuggestAppAsync();
        await PrepareAppAsync();
    }

    /// <summary>De VPN is er: kon het zoeken bij het aanmelden niet, dan nu wel.</summary>
    private void LookOnceConnected() { if (!_lookedOnce && _appTimer.IsEnabled) _ = LookAsync(BetweenSignIns); }

    private Task _preparing = Task.CompletedTask;
    private CancellationTokenSource _prepareStop = new();

    /// <summary>Haalt een nieuwe versie alvast op, pas na de vraag: anders wacht die op een trage lijn. Installeren gebeurt enkel als jij dat vraagt.</summary>
    private Task PrepareAppAsync()
    {
        if (!_preparing.IsCompleted) return _preparing;
        if (_offer is not { } offer || _ready == offer || !Updater.Installed || !_settings.AutoUpdateApp || _updating || _leaving || _settings.VpnEnabled && _route is null) return Task.CompletedTask;
        return _preparing = GetAsync(offer, _prepareStop = new());
    }

    private async Task GetAsync(UpdateOffer offer, CancellationTokenSource stop)
    {
        try
        {
            using var slow = VpnRoute.CreateHttpClient(_route);
            slow.Timeout = TimeSpan.FromMinutes(30);
            await Updater.DownloadAsync(slow, UpdateSource.Built, offer, UpdateFolder, null, stop.Token);
            if (_offer == offer) _ready = offer;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException or InvalidDataException)
        {
            if (!stop.IsCancellationRequested) Log.Warn(Log.Problem, $"Could not download FreeW3 {offer.Version} yet: {ex.Message}"); // Bij het installeren volgt een nieuwe poging.
        }
    }

    /// <summary>Stelt de nieuwe versie voor, zodra dat niemand stoort.</summary>
    private async Task SuggestAppAsync()
    {
        if (_suggesting || !Updater.Installed) return;
        _suggesting = true;
        try
        {
            while (Updater.MayAsk(_offer, _settings.SkippedVersion, _askedFor) && _settings.AutoUpdateApp && !_leaving)
            {
                if (_locked || _updating || !Quiet()) { await Task.Delay(2000); continue; }
                var offer = _offer!;
                _askedFor = offer.Version;
                var answer = UpdateWindow.Ask(this, offer, Updater.Current, byItself: true);
                if (answer == UpdateAnswer.Skip) { _settings.SkippedVersion = offer.Version; _settings.Save(); StatusText.Text = $"FreeW3 does not ask about {offer.Version} again. The Update button still installs it."; }
                if (answer == UpdateAnswer.Now) await InstallAppAsync(agreed: true);
            }
        }
        finally { _suggesting = false; }
    }

    /// <summary>Geen ander venster dat op antwoord wacht, geen film op volledig scherm, en FreeW3 staat voor je neus.</summary>
    private bool Quiet() => IsActive && IsVisible && WindowState != WindowState.Minimized && _fullTab is null && _floats.All(f => !f.Full.On)
        && !System.Windows.Interop.ComponentDispatcher.IsThreadModal && IsWindowEnabled(new System.Windows.Interop.WindowInteropHelper(this).Handle);

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint window);

    /// <param name="asked">Je klikte zelf op Update: dan zeggen we ook dat er niets is, of wat er misging.</param>
    private async Task CheckAppAsync(bool asked)
    {
        if (!UpdateSource.Built.Ready || _updating || _settings.VpnEnabled && _route is null) return;
        _updating = true; // Voor het hele werk: twee tegelijk zouden in dezelfde map schrijven.
        var stop = _updateStop = new();
        try
        {
            using var http = VpnRoute.CreateHttpClient(_route);
            http.Timeout = TimeSpan.FromSeconds(30);
            AddTraffic($"BROWSER  GET     {UpdateSource.Built.Latest}{Updater.ManifestName}");
            var offer = await Updater.CheckAsync(http, UpdateSource.Built, stop.Token);
            _settings.LastAppCheckUtc = DateTime.UtcNow;
            _lookedOnce = true;
            _settings.Save();
            (_offer, _ready) = (offer, _ready == offer ? _ready : null);
            if (_offer is not null) StatusText.Text = $"FreeW3 {_offer.Version} is here{(_ready == _offer ? " and has been verified" : "")}. Click 'Update' to install it.";
            else if (asked) StatusText.Text += $" FreeW3 {Updater.Current} is the latest version.";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException)
        {
            Log.Warn(Log.Problem, $"Could not look for a new FreeW3: {ex.Message}");
            if (asked || ex is InvalidDataException) StatusText.Text = $"Could not look for a new FreeW3: {ex.Message}";
        }
        finally { _updating = false; }
        ShowButtons();
    }

    /// <param name="agreed">Je hebt al ja gezegd.</param>
    private async Task InstallAppAsync(bool agreed = false)
    {
        if (_offer is not { } offer) return;
        if (_updating) { StatusText.Text = "FreeW3 is still busy with the update. Try again in a moment."; return; }
        if (!Updater.Installed) { StatusText.Text = $"FreeW3 {offer.Version} is here. This FreeW3 was not installed with the MSI and cannot update itself."; return; }
        if (!agreed && UpdateWindow.Ask(this, offer, Updater.Current, byItself: false) != UpdateAnswer.Now) return;
        if (_updating) return; // Intussen kan er een controle begonnen zijn.
        _updating = true;
        var stop = _updateStop = new();
        EngineButton.IsEnabled = false;
        try
        {
            // Twee keer tegelijk in dezelfde map schrijven kan niet: wat al bezig was, stopt eerst.
            _prepareStop.Cancel();
            await _preparing;
            using var http = VpnRoute.CreateHttpClient(_route);
            http.Timeout = TimeSpan.FromMinutes(30);
            var progress = new Progress<double>(v => { if (_updating) StatusText.Text = $"Downloading FreeW3 {offer.Version}: {v:0%}"; });
            var folder = _ready == offer && await Task.Run(() => Updater.Waiting(UpdateFolder, UpdateSource.Built.Key, Updater.Current)) == offer ? Path.Combine(UpdateFolder, "freew3")
                : await Updater.DownloadAsync(http, UpdateSource.Built, offer, UpdateFolder, progress, stop.Token);
            StatusText.Text = $"FreeW3 {offer.Version} has been verified.";
            if (!Updater.Start(folder)) { StatusText.Text = "Not installed: you did not give Windows permission."; return; }
            Log.Info(Log.EngineUpdated, $"Updating FreeW3 from {Updater.Current} to {offer.Version}.");
            Close(); // De installatie wacht tot wij weg zijn.
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException or CryptographicException)
        {
            Log.Warn(Log.Problem, $"Could not update FreeW3: {ex.Message}");
            StatusText.Text = $"Could not update: {ex.Message}";
        }
        finally
        {
            _updating = false;
            EngineButton.IsEnabled = true;
        }
    }
}

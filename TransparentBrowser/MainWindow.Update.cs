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

    /// <param name="asked">Je klikte zelf op Update: dan zeggen we ook dat er niets is, of wat er misging.</param>
    private async Task CheckAppAsync(bool asked)
    {
        if (!UpdateSource.Built.Ready || _updating || _settings.VpnEnabled && _route is null) return;
        try
        {
            using var http = VpnRoute.CreateHttpClient(_route);
            http.Timeout = TimeSpan.FromSeconds(30);
            AddTraffic($"BROWSER  GET     {UpdateSource.Built.Latest}{Updater.ManifestName}");
            _offer = await Updater.CheckAsync(http, UpdateSource.Built);
            _settings.LastAppCheckUtc = DateTime.UtcNow;
            _settings.Save();
            if (_offer is not null) StatusText.Text = $"FreeW3 {_offer.Version} is er. Klik op 'Update' om te installeren.";
            else if (asked) StatusText.Text += $" FreeW3 {Updater.Current} is de nieuwste versie.";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or OperationCanceledException)
        {
            Log.Warn(Log.Problem, $"Zoeken naar een nieuwe FreeW3 lukte niet: {ex.Message}");
            if (asked || ex is InvalidDataException) StatusText.Text = $"Zoeken naar een nieuwe FreeW3 lukte niet: {ex.Message}";
        }
        ShowButtons();
    }

    private async Task InstallAppAsync()
    {
        if (_offer is not { } offer || _updating) return;
        if (!Updater.Installed) { StatusText.Text = $"FreeW3 {offer.Version} is er. Deze FreeW3 is niet met de MSI geïnstalleerd en kan zichzelf niet bijwerken."; return; }
        var notes = offer.Notes.Length > 900 ? offer.Notes[..900] + "…" : offer.Notes;
        if (MessageBox.Show(this, $"FreeW3 {offer.Version} installeren? Je hebt nu {Updater.Current}.\n\n{notes}\n\nWindows vraagt je toestemming. Daarna sluit FreeW3 en start het opnieuw. Je gegevens blijven staan.", "Nieuwe versie", MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.Yes) != MessageBoxResult.Yes) return;
        _updating = true;
        EngineButton.IsEnabled = false;
        try
        {
            using var http = VpnRoute.CreateHttpClient(_route);
            http.Timeout = TimeSpan.FromMinutes(30);
            var progress = new Progress<double>(v => { if (_updating) StatusText.Text = $"FreeW3 {offer.Version} downloaden: {v:0%}"; });
            var folder = await Updater.DownloadAsync(http, UpdateSource.Built, offer, Path.Combine(DataFolder, "updates"), progress, default);
            StatusText.Text = $"FreeW3 {offer.Version} is nagekeken.";
            if (!Updater.Start(folder)) { StatusText.Text = "Niet geïnstalleerd: je gaf Windows geen toestemming."; return; }
            Log.Info(Log.EngineUpdated, $"FreeW3 wordt bijgewerkt van {Updater.Current} naar {offer.Version}.");
            Close(); // De installatie wacht tot wij weg zijn.
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException or CryptographicException)
        {
            Log.Warn(Log.Problem, $"FreeW3 bijwerken lukte niet: {ex.Message}");
            StatusText.Text = $"Bijwerken lukte niet: {ex.Message}";
        }
        finally
        {
            _updating = false;
            EngineButton.IsEnabled = true;
        }
    }
}

using System.IO;
using System.Security.Cryptography;
using System.Windows;

namespace TransparentBrowser;

// Een WireGuard-bestand in FreeW3 zelf bewaren, en de weg naar een gratis VPN.
public partial class MainWindow
{
    private FreeVpnWindow? _freeVpn;

    private void FreeVpn_Click(object sender, RoutedEventArgs e) { VpnPopup.IsOpen = false; ShowFreeVpn(); }

    private void ShowFreeVpn()
    {
        if (_freeVpn is { } open) { open.Activate(); return; }
        _freeVpn = new FreeVpnWindow(url => _ = OpenTabAsync(url), ChooseVpnFile) { Owner = this, WindowStartupLocation = WindowStartupLocation.Manual };
        var area = SystemParameters.WorkArea;
        (_freeVpn.Left, _freeVpn.Top) = (Math.Max(area.Left, area.Right - _freeVpn.Width - 24), area.Top + 120);
        _freeVpn.Closed += (_, _) => _freeVpn = null;
        _freeVpn.Show();
    }

    private async void ChooseVpnFile()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "WireGuard configuration (*.conf)|*.conf" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            string? text;
            using (var data = File.OpenRead(dialog.FileName)) text = WireGuardFile.Recognise(dialog.FileName, data);
            if (text is null) { MessageBox.Show(this, VpnRoute.ValidateWireGuard(dialog.FileName) ?? "This is not a WireGuard file.", "Get a free VPN", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            await UseVpnFileAsync(Path.GetFileNameWithoutExtension(dialog.FileName), text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { StatusText.Text = $"The file cannot be read: {ex.Message}"; }
    }

    /// <summary>Net gedownload: is dit een WireGuard-bestand, dan bieden we aan om het te gebruiken.</summary>
    /// <param name="remove">Haalt de gedownloade kopie weg, want daar staat je sleutel in.</param>
    private async Task OfferVpnFileAsync(string name, Func<Stream> open, Action remove)
    {
        if (InVpnWindow) return;
        string? text;
        try { using var data = open(); text = WireGuardFile.Recognise(name, data); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { return; }
        if (text is null) return;
        if (MessageBox.Show(this, $"{name} is a WireGuard file. Use it as the VPN for this browser?\n\nFreeW3 then keeps it encrypted and removes the downloaded copy, because it contains your private key.", "VPN file found", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try { WireGuardFile.Save(DataFolder, text); remove(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { StatusText.Text = $"Could not store the VPN file: {ex.Message}"; return; }
        HideDownloadBar();
        await UseVpnFileAsync(Path.GetFileNameWithoutExtension(name), null);
    }

    /// <param name="text">null: het bestand is al bewaard.</param>
    private async Task UseVpnFileAsync(string name, string? text)
    {
        if (text is not null) WireGuardFile.Save(DataFolder, text);
        (_settings.VpnMode, _settings.WireGuardConfig, _settings.WireGuardName) = (VpnMode.WireGuard, WireGuardFile.Inside, name);
        _settings.Save();
        _freeVpn?.Close();
        if (MessageBox.Show(this, "The VPN is ready. Turn it on now? Open pages load again.", "VPN", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) == MessageBoxResult.Yes && AsksClean() is { } clean) await SwitchVpnAsync(true, clean);
        else StatusText.Text = "The VPN is ready. Turn it on with the VPN button.";
    }
}

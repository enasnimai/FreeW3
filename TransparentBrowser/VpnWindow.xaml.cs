using System.Windows;

namespace TransparentBrowser;

public partial class VpnWindow : Window
{
    private readonly BrowserSettings _settings;

    private readonly string _root;
    private string? _text; // Een net gekozen bestand.
    private string _name;

    /// <summary>Je wil eerst een gratis VPN halen.</summary>
    public bool Free { get; private set; }

    public VpnWindow(BrowserSettings settings, string root)
    {
        InitializeComponent();
        _settings = settings;
        (_root, _name) = (root, settings.WireGuardName);
        ConfigBox.Text = WireGuardFile.IsInside(settings.WireGuardConfig) ? $"{_name} (stored in FreeW3)" : settings.WireGuardConfig;
        ProxyBox.Text = settings.ProxyAddress;
        WireGuardOption.IsChecked = settings.VpnMode == VpnMode.WireGuard;
        ProxyOption.IsChecked = settings.VpnMode == VpnMode.Proxy;
        CookiesChoice.SelectedIndex = Math.Max(0, Array.IndexOf(BrowserSettings.VpnCookieChoices, settings.VpnCookies));
        EnglishBox.IsChecked = settings.VpnEnglish;
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "WireGuard configuration (*.conf)|*.conf" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (VpnRoute.ValidateWireGuard(dialog.FileName) is { } problem) { ErrorText.Text = problem; return; }
            (_text, _name) = (System.IO.File.ReadAllText(dialog.FileName), System.IO.Path.GetFileNameWithoutExtension(dialog.FileName));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { ErrorText.Text = ex.Message; return; }
        ErrorText.Text = "";
        ConfigBox.Text = dialog.FileName;
        WireGuardOption.IsChecked = true;
    }

    private void Free_Click(object sender, RoutedEventArgs e) { Free = true; DialogResult = false; }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        bool wireGuard = WireGuardOption.IsChecked == true;
        try
        {
            if (!wireGuard) VpnRoute.Parse(ProxyBox.Text);
            else if (_text is null && !WireGuardFile.IsInside(_settings.WireGuardConfig))
            {
                // Een pad van een oudere versie: neem dat bestand nu ook over.
                if (VpnRoute.ValidateWireGuard(_settings.WireGuardConfig) is { } problem) throw new FormatException(_settings.WireGuardConfig.Length == 0 ? "Choose a WireGuard file first." : problem);
                (_text, _name) = (System.IO.File.ReadAllText(_settings.WireGuardConfig), System.IO.Path.GetFileNameWithoutExtension(_settings.WireGuardConfig));
            }
            if (_text is not null)
            {
                WireGuardFile.Save(_root, _text);
                (_settings.WireGuardConfig, _settings.WireGuardName) = (WireGuardFile.Inside, _name);
            }
        }
        catch (Exception ex) when (ex is FormatException or System.IO.IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            ErrorText.Text = ex.Message;
            return;
        }
        _settings.VpnMode = wireGuard ? VpnMode.WireGuard : VpnMode.Proxy;
        _settings.ProxyAddress = ProxyBox.Text.Trim();
        (_settings.VpnCookies, _settings.VpnEnglish) = (BrowserSettings.VpnCookieChoices[CookiesChoice.SelectedIndex], EnglishBox.IsChecked == true);
        _settings.Save();
        DialogResult = true;
    }
}

using System.Windows;

namespace TransparentBrowser;

public partial class VpnWindow : Window
{
    private readonly BrowserSettings _settings;

    public VpnWindow(BrowserSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        ConfigBox.Text = settings.WireGuardConfig;
        ProxyBox.Text = settings.ProxyAddress;
        WireGuardOption.IsChecked = settings.VpnMode == VpnMode.WireGuard;
        ProxyOption.IsChecked = settings.VpnMode == VpnMode.Proxy;
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "WireGuard-configuratie (*.conf)|*.conf" };
        if (dialog.ShowDialog(this) != true) return;
        ConfigBox.Text = dialog.FileName;
        WireGuardOption.IsChecked = true;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        bool wireGuard = WireGuardOption.IsChecked == true;
        try
        {
            if (wireGuard && VpnRoute.ValidateWireGuard(ConfigBox.Text.Trim()) is { } problem) throw new FormatException(problem);
            if (!wireGuard) VpnRoute.Parse(ProxyBox.Text);
        }
        catch (Exception ex) when (ex is FormatException or System.IO.IOException or UnauthorizedAccessException)
        {
            ErrorText.Text = ex.Message;
            return;
        }
        _settings.VpnMode = wireGuard ? VpnMode.WireGuard : VpnMode.Proxy;
        _settings.WireGuardConfig = ConfigBox.Text.Trim();
        _settings.ProxyAddress = ProxyBox.Text.Trim();
        _settings.Save();
        DialogResult = true;
    }
}

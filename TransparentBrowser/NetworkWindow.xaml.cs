using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

public partial class NetworkWindow : Window
{
    private List<NetworkInterface> _adapters = new();

    public NetworkWindow()
    {
        InitializeComponent();
        if (!NetworkHelper.IsInstalled)
        {
            BootMacBox.IsEnabled = false;
            BootMacBox.ToolTip = "Werkt alleen als de browser met de MSI geïnstalleerd is.";
        }
        LoadAdapters(null);
    }

    private NetworkInterface? Selected => AdapterBox.SelectedIndex >= 0 ? _adapters[AdapterBox.SelectedIndex] : null;

    private void LoadAdapters(string? selectId)
    {
        _adapters = NetworkHelper.Adapters();
        AdapterBox.ItemsSource = _adapters
            .Select(a => $"{a.Name} — {(a.OperationalStatus == OperationalStatus.Up ? "verbonden" : "niet verbonden")} ({a.Description})").ToList();
        AdapterBox.SelectedIndex = _adapters.Count == 0 ? -1 : Math.Max(0, _adapters.FindIndex(a => a.Id == selectId));
        ApplyButton.IsEnabled = _adapters.Count > 0;
        if (_adapters.Count == 0) ErrorText.Text = "Geen netwerkadapter gevonden.";
    }

    private void AdapterBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Selected is not { } adapter) return;
        var ip = adapter.GetIPProperties();
        var address = ip.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork);
        var dns = ip.DnsAddresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()).ToList();
        DhcpBox.IsChecked = ip.GetIPv4Properties()?.IsDhcpEnabled ?? true;
        AddressBox.Text = address?.Address.ToString() ?? "";
        MaskBox.Text = address?.IPv4Mask.ToString() ?? "";
        GatewayBox.Text = ip.GatewayAddresses.FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork
                                                                  && g.Address.ToString() != "0.0.0.0")?.Address.ToString() ?? "";
        AutoDnsBox.IsChecked = !NetworkHelper.HasManualDns(adapter.Id);
        Dns1Box.Text = dns.ElementAtOrDefault(0) ?? "";
        Dns2Box.Text = dns.ElementAtOrDefault(1) ?? "";
        MacModeBox.SelectedIndex = 0;
        MacBox.Text = NetworkChange.FormatMac(adapter.GetPhysicalAddress().ToString());
        BootMacBox.IsChecked = string.Equals(NetworkHelper.RandomMacAdapter(), adapter.Id, StringComparison.OrdinalIgnoreCase);
        ErrorText.Text = "";
        ShowModes();
    }

    private void Mode_Click(object sender, RoutedEventArgs e) => ShowModes();

    private void MacModeBox_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        MacBox.IsEnabled = MacModeBox.SelectedIndex == (int)MacMode.Fixed;

    private void ShowModes()
    {
        if (DhcpBox.IsChecked != true) AutoDnsBox.IsChecked = false; // Zonder DHCP komt er geen DNS-server mee.
        AutoDnsBox.IsEnabled = DhcpBox.IsChecked == true;
        AddressGrid.IsEnabled = DhcpBox.IsChecked != true;
        DnsGrid.IsEnabled = AutoDnsBox.IsChecked != true;
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        var change = new NetworkChange
        {
            AdapterId = Selected?.Id ?? "",
            Dhcp = DhcpBox.IsChecked == true,
            Address = AddressBox.Text.Trim(), Mask = MaskBox.Text.Trim(), Gateway = GatewayBox.Text.Trim(),
            AutoDns = AutoDnsBox.IsChecked == true,
            Dns1 = Dns1Box.Text.Trim(), Dns2 = Dns2Box.Text.Trim(),
            Mac = (MacMode)MacModeBox.SelectedIndex, MacAddress = MacBox.Text,
            RandomMacAtBoot = BootMacBox.IsChecked == true
        };
        if (change.Validate() is { } problem) { ErrorText.Text = problem; return; }

        IsEnabled = false;
        ErrorText.Text = "Bezig… de verbinding kan even wegvallen.";
        bool done = false;
        try { done = await NetworkHelper.RequestAsync(change); }
        catch (Exception ex) { ErrorText.Text = ex.Message; }
        IsEnabled = true;
        LoadAdapters(change.AdapterId);
        ErrorText.Text = done ? "Toegepast." : "Niet of maar gedeeltelijk aangepast. Hierboven zie je de huidige instellingen.";
    }

    private void Windows_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("ms-settings:network") { UseShellExecute = true });
}

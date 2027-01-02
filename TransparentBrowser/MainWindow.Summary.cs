using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

// De knop vóór het adres: wat FreeW3 op deze site doet, in gewone woorden.
public partial class MainWindow
{
    private string SiteNow => _browser?.CoreWebView2?.Source is { } url && IsWebUri(url) && !StartPage.Is(url) ? url : "";

    private void ShowSummaryButton()
    {
        var url = SiteNow;
        bool open = url.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
        SummaryButton.Content = url.Length == 0 ? "\uE946" : open ? "\uE7BA" : "\uE72E";
        SummaryButton.IsEnabled = url.Length > 0;
        if (open) SummaryButton.SetResourceReference(ForegroundProperty, "SystemFillColorCautionBrush"); else SummaryButton.ClearValue(ForegroundProperty);
    }

    private void Summary_Click(object sender, RoutedEventArgs e)
    {
        if (SiteNow is not { Length: > 0 } url || _tab is not { } tab) return;
        SummaryTitle.Text = new Uri(url).Host;
        SummaryRows.Children.Clear();
        foreach (var (good, text) in SiteSummary.Lines(_settings, url, tab.Blocked, tab.Refused, _route is not null)) SummaryRows.Children.Add(Row(good, text));
        bool ads = _settings.IsSiteAllowed(url), shield = _settings.IsShieldOff(url);
        SummaryAdsButton.Content = ads ? "Block ads here" : "Allow ads here";
        SummaryAdsButton.Visibility = _settings.AdBlockEnabled ? Visibility.Visible : Visibility.Collapsed;
        SummaryShieldButton.Content = shield ? "Fingerprint protection on here" : "Fingerprint protection off here";
        SummaryShieldButton.Visibility = _settings.FingerprintShield ? Visibility.Visible : Visibility.Collapsed;
        SummaryPopup.IsOpen = true;

        UIElement Row(bool? good, string text)
        {
            var icon = new TextBlock { Text = good switch { true => "\uE73E", false => "\uE7BA", _ => "\uE946" }, FontSize = 13, Margin = new Thickness(0, 3, 9, 0), VerticalAlignment = VerticalAlignment.Top };
            icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            icon.SetResourceReference(TextBlock.ForegroundProperty, good switch { true => "SystemFillColorSuccessBrush", false => "SystemFillColorCautionBrush", _ => "TextFillColorSecondaryBrush" });
            DockPanel.SetDock(icon, System.Windows.Controls.Dock.Left);
            return new DockPanel { Margin = new Thickness(0, 0, 0, 6), Children = { icon, new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap } } };
        }
    }

    private void SummaryAds_Click(object sender, RoutedEventArgs e) { SummaryPopup.IsOpen = false; AllowSite_Click(sender, e); }
    private void SummaryShield_Click(object sender, RoutedEventArgs e) { SummaryPopup.IsOpen = false; ShieldSite_Click(sender, e); }
    private void SummaryRights_Click(object sender, RoutedEventArgs e) { SummaryPopup.IsOpen = false; Rights_Click(sender, e); }
    private void SummaryCookies_Click(object sender, RoutedEventArgs e) { SummaryPopup.IsOpen = false; Cookies_Click(sender, e); }
}

using System.Windows;

namespace TransparentBrowser;

// about:config: openen en een gewijzigde waarde meteen toepassen.
public partial class MainWindow
{
    private async Task OpenConfigAsync()
    {
        if (OnlyMain("Advanced settings")) return;
        if (AllTabs.FirstOrDefault(t => t.Inner is ConfigPage) is { } open) await ShowTabAsync(open);
        else await OpenInnerAsync(new ConfigPage(_settings, WriteConfig, RestartEngineAsync), ConfigBook.Address);
    }

    private string? WriteConfig(ConfigItem item, string value)
    {
        // Deze hebben een knop die meer doet dan de waarde bewaren.
        var button = item.Path switch { "AdBlockEnabled" => "adblock", "VpnEnabled" => "vpn", "PrivacyEnabled" => "privacy", "ProMode" => "expert", _ => null };
        if (button is not null)
        {
            if (value != item.Read(_settings)) Toggle(button);
            return null;
        }
        if (item.Path == "WindowsApps" && value == "true" && MessageBox.Show(this, OutsideRisk + "\n\nPrograms and scripts remain excluded. Turn it on anyway?", "Risk", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return "Not changed.";
        if (item.Write(_settings, value) is { } problem) return problem;
        _settings.Save();
        if (item.Path is "SecureDns" or "SecureDnsHome") UseDns();
        Theme.Apply(_settings.Theme);
        foreach (var core in Cores) ApplyEdgeOptions(core);
        if (item.Path == "Edge.Zoom") foreach (var tab in AllTabs) if (tab.View is { } view) view.ZoomFactor = _settings.Edge.Zoom / 100.0;
        FavoritesChanged();
        ShowEngine();
        ShowBasics();
        ShowButtons();
        return null;
    }
}

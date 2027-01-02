using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TransparentBrowser;

// Navigatieknoppen, favorieten en het verplaatsbare netwerkpaneel.
public partial class MainWindow
{
    private Window? _trafficWindow;

    // ---- Navigatie ----

    private void Back_Click(object sender, RoutedEventArgs e) => _browser?.CoreWebView2?.GoBack();
    private void Forward_Click(object sender, RoutedEventArgs e) => _browser?.CoreWebView2?.GoForward();
    private void Reload_Click(object sender, RoutedEventArgs e) => _browser?.CoreWebView2?.Reload();
    private void Home_Click(object sender, RoutedEventArgs e) => Navigate(_settings.HomePage);

    private void SetHome_Click(object sender, RoutedEventArgs e)
    {
        if (OnlyMain("Home page")) return;
        _settings.HomePage = CurrentUrl();
        _settings.Save();
        StatusText.Text = $"Home page: {_settings.HomePage}";
    }

    private void ShowNavigation()
    {
        var core = _browser?.CoreWebView2;
        ShowInstallButton();
        ShowSummaryButton();
        BackButton.IsEnabled = core?.CanGoBack == true;
        ForwardButton.IsEnabled = core?.CanGoForward == true;
        SiteResetButton.IsEnabled = !_resetting && VisiblePage is not null;
        FavoriteButton.Content = _settings.Favorites.Any(f => f.Url == core?.Source) ? "\uE735" : "\uE734";
    }

    // ---- Netwerkpaneel ----

    private bool _hidingTraffic;

    /// <summary>Het netwerkpaneel hoort bij Pro Mode; vast of los, zoals je het laatst had.</summary>
    private void ShowTraffic()
    {
        if (!_strictMode)
        {
            _hidingTraffic = true;
            _trafficWindow?.Close();
            _hidingTraffic = false;
            PlaceTraffic(visible: false);
        }
        else if (_settings.TrafficFloating) { if (_trafficWindow is null) FloatTraffic(); }
        else PlaceTraffic(visible: true);
        ShowPanel();
    }

    private void PlaceTraffic(bool visible)
    {
        if (TrafficPanel.Parent is null) ContentGrid.Children.Add(TrafficPanel);
        bool open = visible && !_settings.TrafficHidden;
        TrafficPanel.Visibility = TrafficSplitter.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        ShowPanelButton.Visibility = visible && !open ? Visibility.Visible : Visibility.Collapsed;
        TrafficColumn.Width = new GridLength(open ? Math.Clamp(_settings.TrafficWidth, 160, 4000) : visible ? 32 : 0);
    }

    private void HidePanel_Click(object sender, RoutedEventArgs e) { HideTraffic(true); ShowPanelButton.Focus(); StatusText.Text = HiddenHint; }
    private void ShowPanel_Click(object sender, RoutedEventArgs e) { HideTraffic(false); HidePanelButton.Focus(); }
    private const string HiddenHint = "The Pro panel is hidden. Click the bar on the right to bring it back.";

    /// <summary>Verborgen blijft Pro aan en loopt het verkeer door. Een los venster kan je niet verbergen; dat kan je verkleinen.</summary>
    private void HideTraffic(bool hide)
    {
        if (_settings.TrafficHidden == hide || _trafficWindow is not null) return;
        _settings.TrafficHidden = hide;
        _settings.Save();
        PlaceTraffic(_strictMode && _full?.On != true);
        if (!hide && StatusText.Text == HiddenHint) StatusText.Text = "";
    }

    private void Splitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        _settings.TrafficWidth = TrafficColumn.ActualWidth;
        _settings.Save();
    }

    private void FloatButton_Click(object sender, RoutedEventArgs e)
    {
        if (_trafficWindow is not null) _trafficWindow.Close();
        else FloatTraffic();
    }

    private void FloatTraffic()
    {
        PlaceTraffic(visible: false);
        ContentGrid.Children.Remove(TrafficPanel);
        TrafficPanel.Visibility = Visibility.Visible;

        // Geen Owner: zo staat het venster los van de browser en kan elk venster op zijn eigen scherm gemaximaliseerd worden.
        var window = new Window
        {
            Title = "Pro Mode — FreeW3", Icon = Icon,
            Width = 700, Height = 600, MinWidth = 260, MinHeight = 160,
            Content = TrafficPanel
        };
        if (_settings.TrafficBounds is { Length: 4 } b && IsOnScreen(b))
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            (window.Left, window.Top, window.Width, window.Height) = (b[0], b[1], b[2], b[3]);
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            (window.Left, window.Top) = (Left + 60, Top + 120);
        }
        if (_settings.TrafficMaximized) window.Loaded += (_, _) => window.WindowState = WindowState.Maximized;
        window.Closing += (_, _) => RememberTrafficWindow(window);
        window.Closed += (_, _) => DockTraffic();
        _trafficWindow = window;
        FloatButton.Content = "Attach";
        HidePanelButton.Visibility = Visibility.Collapsed;
        window.Show();
        Dispatcher.InvokeAsync(window.Activate, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        _settings.TrafficFloating = true;
        _settings.Save();
    }

    private void DockTraffic()
    {
        _trafficWindow!.Content = null;
        _trafficWindow = null;
        if (_closing) return; // De browser sluit: onthoud dat het paneel los stond.
        FloatButton.Content = "Detach";
        HidePanelButton.Visibility = Visibility.Visible;
        if (_hidingTraffic) return; // Bij de volgende keer Pro komt het venster los terug.
        _settings.TrafficFloating = false;
        _settings.Save();
        PlaceTraffic(visible: true);
    }

    private void RememberTrafficWindow(Window window)
    {
        var r = window.RestoreBounds;
        if (!r.IsEmpty) _settings.TrafficBounds = [r.Left, r.Top, r.Width, r.Height];
        _settings.TrafficMaximized = window.WindowState == WindowState.Maximized;
        _settings.Save();
    }

    /// <summary>Voorkomt een onzichtbaar venster als het tweede scherm intussen losgekoppeld is.</summary>
    private static bool IsOnScreen(double[] b) => new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
        SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight).Contains(new Point(b[0] + b[2] / 2, b[1] + 15))
        && b[2] >= 200 && b[3] >= 100;

    // ---- Netwerkinstellingen ----

    private void Network_Click(object sender, RoutedEventArgs e) => new NetworkWindow { Owner = this }.ShowDialog();

    // ---- Details van een regel ----

    private void TrafficList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var entry = TrafficList.SelectedItems.Count == 1 ? (TrafficEntry)TrafficList.SelectedItems[0]! : null;
        TrafficDetail.Visibility = entry is null ? Visibility.Collapsed : Visibility.Visible;
        TrafficDetail.Text = entry is null ? "" : string.Join(Environment.NewLine, new[]
        {
            entry.Line, entry.Detail, entry.Answer.Length > 0 ? $"response: {entry.Answer}" : "", entry.Headers.Length > 0 ? $"{Environment.NewLine}Headers sent:{Environment.NewLine}{entry.Headers}" : ""
        }.Where(x => x.Length > 0));
    }
}

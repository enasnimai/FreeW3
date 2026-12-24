using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TransparentBrowser;

public partial class TorrentPage : UserControl
{
    private readonly Torrents _torrents;
    private readonly BrowserSettings _settings;
    private readonly Func<string, Task> _add;
    private readonly Func<Task> _pick, _restart;
    private readonly Func<string> _status;

    public TorrentPage(Torrents torrents, BrowserSettings settings, Func<string, Task> add, Func<Task> pick, Func<Task> restart, Func<string> status)
    {
        InitializeComponent();
        (_torrents, _settings, _add, _pick, _restart, _status) = (torrents, settings, add, pick, restart, status);
        VpnBox.IsChecked = settings.TorrentOnlyVpn;
        Refresh();
    }

    public void Refresh()
    {
        var rows = _torrents.Rows();
        var chosen = (List.SelectedItem as TorrentRow)?.Id;
        if (List.ItemsSource is not List<TorrentRow> old || !old.SequenceEqual(rows))
        {
            List.ItemsSource = rows;
            List.SelectedItem = rows.FirstOrDefault(r => r.Id == chosen);
        }
        if (DateTime.UtcNow > _until) StateText.Text = _status();
        Buttons();
    }

    private DateTime _until;
    public void Say(string text) => (StateText.Text, _until) = (text, DateTime.UtcNow.AddSeconds(8));

    private void Buttons()
    {
        var row = List.SelectedItem as TorrentRow;
        var saved = _torrents.Saved.FirstOrDefault(t => t.Id == row?.Id);
        PauseButton.IsEnabled = saved is { Paused: false };
        ResumeButton.IsEnabled = saved is { Paused: true };
        RemoveButton.IsEnabled = saved is not null;
    }

    private void Selection_Changed(object sender, SelectionChangedEventArgs e) => Buttons();
    private void Magnet_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) Add_Click(sender, e); }
    private async void Add_Click(object sender, RoutedEventArgs e) { var text = MagnetBox.Text; MagnetBox.Clear(); await _add(text); }
    private async void File_Click(object sender, RoutedEventArgs e) => await _pick();
    private async void Pause_Click(object sender, RoutedEventArgs e) { if (List.SelectedItem is TorrentRow row) { await _torrents.PauseAsync(row.Id, true); Refresh(); } }
    private async void Resume_Click(object sender, RoutedEventArgs e) { if (List.SelectedItem is TorrentRow row) { await _torrents.PauseAsync(row.Id, false); Refresh(); } }

    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not TorrentRow row || MessageBox.Show(Window.GetWindow(this)!, $"{row.Name} verwijderen, met wat er al binnen is?", "Torrent verwijderen", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await _torrents.RemoveAsync(row.Id);
        Refresh();
    }

    private async void Vpn_Click(object sender, RoutedEventArgs e)
    {
        if (VpnBox.IsChecked != true && MessageBox.Show(Window.GetWindow(this)!, "Zonder VPN ziet iedereen in dezelfde torrent je echte IP-adres, en je provider ziet dat je torrents gebruikt. Toch toelaten?", "Zonder VPN", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            VpnBox.IsChecked = true;
        _settings.TorrentOnlyVpn = VpnBox.IsChecked == true;
        _settings.Save();
        await _restart();
        Refresh();
    }
}

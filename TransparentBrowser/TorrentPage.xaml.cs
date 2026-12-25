using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TransparentBrowser;

public sealed record TorrentActions(Func<string, byte[]?, Task> Add, Func<Task> Pick, Func<Task> Restart, Func<string> Status, Func<HttpClient> Http, Func<Task> ReadFeeds, Func<WhenDone> Done, Action<WhenDone> SetDone);

/// <summary>Eén regel in de lijst. De regel blijft dezelfde en alleen de inhoud verandert, zodat je keuze en een open menu blijven staan.</summary>
public sealed class TorrentLine(TorrentRow row) : INotifyPropertyChanged
{
    private TorrentRow _row = row;
    public TorrentRow Row { get => _row; set { if (_row == value) return; _row = value; PropertyChanged?.Invoke(this, new(nameof(Row))); } }
    public event PropertyChangedEventHandler? PropertyChanged;
    public override string ToString() => _row.Name;
}

public partial class TorrentPage : UserControl
{
    private static readonly (string Text, TorrentGroup[] Groups)[] Views =
    [
        ("Alles", []), ("Bezig", [TorrentGroup.Downloading]), ("Aan het delen", [TorrentGroup.Sharing]), ("Wacht", [TorrentGroup.Waiting]),
        ("Gepauzeerd", [TorrentGroup.Paused]), ("Klaar", [TorrentGroup.Finished]), ("Met een fout", [TorrentGroup.Problem])
    ];

    private readonly Torrents _torrents;
    private readonly BrowserSettings _settings;
    private readonly TorrentActions _actions;
    private readonly ObservableCollection<TorrentLine> _lines = [];
    private bool _loading = true;
    private string _shown = "";

    public TorrentPage(Torrents torrents, BrowserSettings settings, TorrentActions actions)
    {
        InitializeComponent();
        (_torrents, _settings, _actions) = (torrents, settings, actions);
        VpnBox.IsChecked = settings.TorrentOnlyVpn;
        SlowBox.IsChecked = settings.Torrent.Slow;
        GroupBox.ItemsSource = Views.Select(v => v.Text);
        GroupBox.SelectedIndex = 0;
        DoneBox.ItemsSource = new[] { "Als alles binnen is: niets", "Als alles binnen is: slaapstand", "Als alles binnen is: pc uit" };
        OwnSeed.ItemsSource = new[] { "Zoals bij Instellingen", "Stoppen", "Delen tot het doel", "Blijven delen" };
        List.ItemsSource = _lines;
        ShowWhenDone();
        _loading = false;
        ShowRows();
        ShowOptions();
        Loaded += async (_, _) => await RefreshAsync();
    }

    public void ShowWhenDone() { bool was = _loading; _loading = true; DoneBox.SelectedIndex = (int)_actions.Done(); _loading = was; }

    private List<TorrentRow> Selected => List.SelectedItems.OfType<TorrentLine>().Select(l => l.Row).ToList();
    private string Current => (List.SelectedItem as TorrentLine)?.Row.Id ?? "";

    // ---- Tonen ----

    private void ShowRows()
    {
        var groups = Views[Math.Max(0, GroupBox.SelectedIndex)].Groups;
        var text = SearchBox.Text.Trim();
        var rows = _torrents.Rows().Where(r => (groups.Length == 0 || groups.Contains(r.Group)) && (text.Length == 0 || r.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase) || r.Label.Contains(text, StringComparison.CurrentCultureIgnoreCase))).ToList();
        for (int i = _lines.Count - 1; i >= 0; i--) if (rows.All(r => r.Id != _lines[i].Row.Id)) _lines.RemoveAt(i);
        for (int i = 0; i < rows.Count; i++)
        {
            int at = _lines.ToList().FindIndex(l => l.Row.Id == rows[i].Id);
            if (at < 0) _lines.Insert(i, new(rows[i])); else { if (at != i) _lines.Move(at, i); _lines[i].Row = rows[i]; }
        }
        if (DateTime.UtcNow > _until) StateText.Text = _actions.Status();
        Buttons();
    }

    public async Task RefreshAsync()
    {
        ShowRows();
        await ShowDetailsAsync();
    }

    private DateTime _until;
    public void Say(string text) => (StateText.Text, _until) = (text, DateTime.UtcNow.AddSeconds(8));

    private void Buttons()
    {
        var chosen = Selected.Select(r => _torrents.Saved.FirstOrDefault(t => t.Id == r.Id)).OfType<SavedTorrent>().ToList();
        PauseButton.IsEnabled = chosen.Any(t => !t.Paused);
        ResumeButton.IsEnabled = chosen.Any(t => t.Paused);
        RemoveButton.IsEnabled = MoreButton.IsEnabled = UpButton.IsEnabled = DownButton.IsEnabled = chosen.Count > 0;
        Details.IsEnabled = chosen.Count == 1;
    }

    private async Task ShowDetailsAsync()
    {
        var id = Selected.Count == 1 ? Current : "";
        try
        {
            switch (Details.SelectedIndex)
            {
                case 0: { var about = id == "" ? "Kies een torrent om er meer over te zien." : await _torrents.AboutAsync(id); if (AboutText.Text != about && !AboutText.IsKeyboardFocused) AboutText.Text = about; break; }
                case 1: Put(FileList, _torrents.FilesOf(id), f => f.Index); break;
                case 2: Put(PeerList, await _torrents.PeersOfAsync(id), p => p.Address); break;
                case 3: Put(TrackerList, _torrents.TrackersOf(id), t => t.Address); TrackerAdd.IsEnabled = TrackerRemove.IsEnabled = id != "" && !_torrents.IsPrivate(id); break;
                case 4: Draw(id); break;
            }
        }
        catch (Exception ex) when (ex is MonoTorrent.TorrentException or InvalidOperationException) { } // Net verwijderd.
    }

    /// <summary>Alleen vernieuwen als er iets veranderde, en de keuze behouden.</summary>
    private static void Put<T, TKey>(ListView list, List<T> rows, Func<T, TKey> key) where T : class
    {
        if (list.ItemsSource is List<T> old && old.SequenceEqual(rows)) return;
        var chosen = list.SelectedItems.OfType<T>().Select(key).ToHashSet();
        list.ItemsSource = rows;
        foreach (var row in rows.Where(r => chosen.Contains(key(r)))) list.SelectedItems.Add(row);
    }

    private void Draw(string id)
    {
        var speeds = _torrents.SpeedsOf(id);
        long top = Math.Max(1024, speeds.Count == 0 ? 0 : speeds.Max(s => Math.Max(s.Down, s.Up)));
        double width = Graph.ActualWidth, height = Graph.ActualHeight;
        PointCollection Line(Func<(long Down, long Up), long> pick) => new(speeds.Select((s, i) => new Point(width - (speeds.Count - 1 - i) * width / 299, height - 4 - pick(s) * (height - 8) / top)));
        (DownLine.Points, UpLine.Points) = (Line(s => s.Down), Line(s => s.Up));
        var now = speeds.LastOrDefault();
        SpeedText.Text = $"Laatste 5 minuten. Volle lijn: binnen {FileKinds.SizeText(now.Down)}/s. Streepjes: gedeeld {FileKinds.SizeText(now.Up)}/s. Bovenaan: {FileKinds.SizeText(top)}/s.";
    }

    private void ShowOptions()
    {
        var id = Selected.Count == 1 ? Current : "";
        if (id == _shown) return;
        _shown = id;
        OptionsPanel.IsEnabled = id != "";
        var saved = _torrents.Saved.FirstOrDefault(t => t.Id == id) ?? new();
        (OwnDown.Text, OwnUp.Text, OwnLabel.Text, OwnOrder.IsChecked, OwnSeed.SelectedIndex) = ($"{saved.MaxDown}", $"{saved.MaxUp}", saved.Label, saved.Sequential, saved.SeedAfter is { } s ? s + 1 : 0);
    }

    // ---- Bedienen ----

    private async Task EachAsync(Func<string, Task> action) { foreach (var row in Selected) await action(row.Id); await RefreshAsync(); }

    private async void Selection_Changed(object sender, SelectionChangedEventArgs e) { Buttons(); ShowOptions(); await ShowDetailsAsync(); }
    private async void Details_Changed(object sender, SelectionChangedEventArgs e) { if (!_loading && e.OriginalSource == Details) await ShowDetailsAsync(); }
    private void Filter_Changed(object sender, SelectionChangedEventArgs e) { if (!_loading) ShowRows(); }
    private void Search_Changed(object sender, TextChangedEventArgs e) { if (!_loading) ShowRows(); }
    private void Done_Changed(object sender, SelectionChangedEventArgs e) { if (!_loading) _actions.SetDone((WhenDone)DoneBox.SelectedIndex); }
    private void Magnet_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) Add_Click(sender, e); }
    private async void Add_Click(object sender, RoutedEventArgs e) { var text = MagnetBox.Text; MagnetBox.Clear(); await _actions.Add(text, null); }
    private async void File_Click(object sender, RoutedEventArgs e) => await _actions.Pick();
    private async void Pause_Click(object sender, RoutedEventArgs e) => await EachAsync(id => _torrents.PauseAsync(id, true));
    private async void Resume_Click(object sender, RoutedEventArgs e) => await EachAsync(id => _torrents.PauseAsync(id, false));
    private async void Up_Click(object sender, RoutedEventArgs e) => await EachAsync(id => _torrents.MoveAsync(id, -1));
    private async void Down_Click(object sender, RoutedEventArgs e) { foreach (var row in Selected.AsEnumerable().Reverse()) await _torrents.MoveAsync(row.Id, 1); await RefreshAsync(); }
    private void List_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Delete && Selected.Count > 0) Remove_Click(sender, e); }
    private void List_DoubleClick(object sender, MouseButtonEventArgs e) { if (_torrents.Saved.FirstOrDefault(t => t.Id == Current) is { Choose: true }) ChooseFiles(Current); else Details.SelectedIndex = 1; }

    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        var rows = Selected;
        var what = rows.Count == 1 ? rows[0].Name : $"{rows.Count} torrents";
        if (rows.Count == 0 || MessageBox.Show(Window.GetWindow(this)!, $"{what} verwijderen, met wat er nog niet klaar is? Wat al bij Bestanden staat, blijft.", "Torrent verwijderen", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await EachAsync(_torrents.RemoveAsync);
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = MoreButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Add(string text, Func<Task> action, bool enabled = true) { var item = new MenuItem { Header = text, IsEnabled = enabled }; item.Click += async (_, _) => await action(); menu.Items.Add(item); }
        bool one = Selected.Count == 1;
        var saved = _torrents.Saved.FirstOrDefault(t => t.Id == Current);
        Add("Bestanden kiezen…", () => { ChooseFiles(Current); return Task.CompletedTask; }, one && _torrents.FilesOf(Current).Count > 0);
        Add("Voorrang op de wachtrij", () => EachAsync(_torrents.ForceAsync));
        Add("Helemaal bovenaan", () => EachAsync(id => _torrents.MoveAsync(id, int.MinValue)));
        Add("Helemaal onderaan", () => EachAsync(id => _torrents.MoveAsync(id, int.MaxValue)));
        menu.Items.Add(new Separator());
        Add("Nu nieuwe bronnen zoeken", () => EachAsync(_torrents.AnnounceAsync));
        Add("Opnieuw nakijken", () => EachAsync(_torrents.RecheckAsync));
        menu.Items.Add(new Separator());
        Add("Magneetlink kopiëren", () => { Clipboard.SetText(string.Join("\r\n", Selected.Select(r => _torrents.MagnetOf(r.Id)))); Say("De magneetlink staat op het klembord."); return Task.CompletedTask; });
        Add("Torrent-bestand bewaren…", () => { TorrentWindows.Save(Window.GetWindow(this)!, saved!.Name, saved.File); return Task.CompletedTask; }, one && saved?.File.Length > 0);
        menu.IsOpen = true;
    }

    public async void ChooseFiles(string id)
    {
        if (_torrents.Saved.FirstOrDefault(t => t.Id == id) is not { File.Length: > 0 } saved || !MonoTorrent.Torrent.TryLoad(saved.File, out var torrent)) return;
        if (TorrentWindows.Choose(Window.GetWindow(this)!, torrent, _settings.Torrent, _torrents.Saved.Select(t => t.Label), saved) is not { } setup) return;
        var next = new SavedTorrent();
        setup(next);
        await _torrents.ChangeAsync(id, s => (s.Label, s.Sequential, s.Paused) = (next.Label, next.Sequential, next.Paused));
        await _torrents.PrioritiseAsync(id, _torrents.FilesOf(id).ToDictionary(f => f.Index, f => next.Priorities.GetValueOrDefault(f.Index, 4)));
        _shown = "?";
        ShowOptions();
        await RefreshAsync();
    }

    private async void Level_Click(object sender, RoutedEventArgs e)
    {
        int level = int.Parse((string)((Button)sender).Tag);
        var chosen = FileList.SelectedItems.OfType<TorrentFileRow>().ToList();
        if (chosen.Count == 0) { Say("Kies eerst een of meer bestanden."); return; }
        if (level == 0 && _torrents.FilesOf(Current).All(f => f.Priority == "niet" || chosen.Any(c => c.Index == f.Index))) { Say("Er moet minstens één bestand overblijven. Verwijder anders de torrent."); return; }
        await _torrents.PrioritiseAsync(Current, chosen.ToDictionary(f => f.Index, _ => level));
        await RefreshAsync();
    }

    private async void Peer_Click(object sender, RoutedEventArgs e)
    {
        if (!System.Net.IPEndPoint.TryParse(PeerBox.Text.Trim(), out var at) || at.Port == 0) { Say("Gebruik een IP-adres met poort, bijvoorbeeld 203.0.113.5:51413."); return; }
        await _torrents.AddPeerAsync(Current, $"{(at.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? "ipv6" : "ipv4")}://{at}");
        PeerBox.Clear();
    }

    private async void Announce_Click(object sender, RoutedEventArgs e) { Say("Trackers worden gevraagd…"); await _torrents.AnnounceAsync(Current); await RefreshAsync(); }

    private async void TrackerAdd_Click(object sender, RoutedEventArgs e)
    {
        var urls = TorrentOptions.Trackers(TrackerBox.Text);
        if (urls.Count == 0) { Say("Gebruik een adres dat begint met http://, https:// of udp://."); return; }
        await _torrents.ChangeTrackersAsync(Current, urls, []);
        TrackerBox.Clear();
        await RefreshAsync();
    }

    private async void TrackerRemove_Click(object sender, RoutedEventArgs e)
    {
        await _torrents.ChangeTrackersAsync(Current, [], TrackerList.SelectedItems.OfType<TorrentTrackerRow>().Where(t => t.Address.Contains("://")).Select(t => t.Address).ToList());
        await RefreshAsync();
    }

    private async void OwnSave_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(OwnDown.Text, out int down) || !int.TryParse(OwnUp.Text, out int up) || down is < 0 or > 2_000_000 || up is < 0 or > 2_000_000) { Say("Gebruik voor de snelheden een getal van 0 tot 2000000."); return; }
        int seed = OwnSeed.SelectedIndex;
        await _torrents.ChangeAsync(Current, s => (s.MaxDown, s.MaxUp, s.Label, s.Sequential, s.SeedAfter) = (down, up, OwnLabel.Text.Trim(), OwnOrder.IsChecked == true, seed <= 0 ? null : seed - 1));
        Say("Bewaard.");
        await RefreshAsync();
    }

    private async void Slow_Click(object sender, RoutedEventArgs e)
    {
        _settings.Torrent.Slow = SlowBox.IsChecked == true;
        _settings.Save();
        await _torrents.ApplyAsync();
        ShowRows();
    }

    private async void Vpn_Click(object sender, RoutedEventArgs e)
    {
        if (VpnBox.IsChecked != true && MessageBox.Show(Window.GetWindow(this)!, "Zonder VPN ziet iedereen in dezelfde torrent je echte IP-adres, en je provider ziet dat je torrents gebruikt. Toch toelaten?", "Zonder VPN", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            VpnBox.IsChecked = true;
        _settings.TorrentOnlyVpn = VpnBox.IsChecked == true;
        _settings.Save();
        await _actions.Restart();
        await RefreshAsync();
    }

    // ---- Andere vensters ----

    private async void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (!TorrentWindows.Settings(Window.GetWindow(this)!, _settings.Torrent, _torrents, _actions.Http)) return;
        _settings.Save();
        await _torrents.ApplyAsync();
        ShowRows();
    }

    private void Feeds_Click(object sender, RoutedEventArgs e) => TorrentWindows.Feeds(Window.GetWindow(this)!, _settings, _actions);

    private async void Make_Click(object sender, RoutedEventArgs e)
    {
        if (await TorrentWindows.MakeAsync(Window.GetWindow(this)!) is not { } made) return;
        if (!TorrentWindows.Save(Window.GetWindow(this)!, Path.GetFileName(made.Path.TrimEnd('\\', '/')), made.Data) | !made.Share) return;
        Say("Bestanden klaarzetten om te delen…");
        var problem = await _torrents.ShareAsync(made.Data, made.Path);
        await RefreshAsync();
        Say(problem ?? "Je torrent wordt gedeeld. FreeW3 deelt een versleutelde kopie; je eigen bestanden blijven waar ze staan.");
    }
}

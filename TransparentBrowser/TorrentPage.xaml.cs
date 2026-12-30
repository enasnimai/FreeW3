using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TransparentBrowser;

public sealed record TorrentActions(Func<string, byte[]?, Task> Add, Func<Task> Pick, Func<Task> Restart, Func<string> Status, Func<HttpClient> Http, Func<Task> ReadFeeds, Func<WhenDone> Done, Action<WhenDone> SetDone, Func<string, TorrentFileRow, Task> Play);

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
        ("Everything", []), ("Busy", [TorrentGroup.Downloading]), ("Seeding", [TorrentGroup.Sharing]), ("Waiting", [TorrentGroup.Waiting]),
        ("Paused", [TorrentGroup.Paused]), ("Done", [TorrentGroup.Finished]), ("With an error", [TorrentGroup.Problem])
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
        DoneBox.ItemsSource = new[] { "When done: nothing", "When done: sleep", "When done: PC off" };
        OwnSeed.ItemsSource = new[] { "Same as Settings", "Stop", "Seed until the goal", "Keep seeding" };
        PriorityBox.ItemsSource = new[] { "Priority: high", "Priority: normal", "Priority: low" };
        ShowLimits();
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
        if (DateTime.UtcNow > _until)
        {
            var alone = _torrents.Saved.FirstOrDefault(t => (Current.Length == 0 || t.Id == Current) && _torrents.Lonely(t.Id));
            StateText.Text = alone is null ? _actions.Status() : $"{alone.Name}: {_torrents.WhyAlone(alone.Id)}\n{_actions.Status()}";
        }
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
        PriorityBox.IsEnabled = chosen.Count > 0;
        if (PriorityBox.IsDropDownOpen) return;
        bool was = _loading;
        _loading = true;
        PriorityBox.SelectedIndex = chosen.Select(t => t.Priority).Distinct().ToList() is [var same] ? 1 - same : -1;
        _loading = was;
    }

    private async Task ShowDetailsAsync()
    {
        var id = Selected.Count == 1 ? Current : "";
        try
        {
            switch (Details.SelectedIndex)
            {
                case 0: { var about = id == "" ? "Choose a torrent to see more about it." : await _torrents.AboutAsync(id); if (AboutText.Text != about && !AboutText.IsKeyboardFocused) AboutText.Text = about; break; }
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
        SpeedText.Text = $"Last 5 minutes. Solid line: down {FileKinds.SizeText(now.Down)}/s. Dashes: up {FileKinds.SizeText(now.Up)}/s. Top: {FileKinds.SizeText(top)}/s.";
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
    private async void Priority_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || PriorityBox.SelectedIndex < 0) return;
        int priority = 1 - PriorityBox.SelectedIndex;
        await EachAsync(id => _torrents.ChangeAsync(id, t => t.Priority = priority));
    }

    // ---- De grenzen, zonder eerst Instellingen te openen ----

    private void ShowLimits()
    {
        var o = _settings.Torrent;
        (MaxDownBox.Text, MaxUpBox.Text, MaxDownloadsBox.Text, MaxSeedsBox.Text) = ($"{o.MaxDown}", $"{o.MaxUp}", $"{o.MaxDownloads}", $"{o.MaxSeeds}");
    }

    private void Limit_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) Limit_Done(sender, e); }

    private async void Limit_Done(object sender, RoutedEventArgs e)
    {
        var o = _settings.Torrent;
        bool Read(TextBox box, int least, int most, out int value) => int.TryParse(box.Text.Trim(), out value) && value >= least && value <= most;
        if (!Read(MaxDownBox, 0, 2_000_000, out int down) | !Read(MaxUpBox, 0, 2_000_000, out int up) | !Read(MaxDownloadsBox, 1, 100, out int downloads) | !Read(MaxSeedsBox, 1, 100, out int seeds))
        {
            Say("Use whole numbers: speeds from 0 to 2000000 (0 is unlimited), and 1 to 100 torrents at the same time.");
            ShowLimits();
            return;
        }
        if ((down, up, downloads, seeds) == (o.MaxDown, o.MaxUp, o.MaxDownloads, o.MaxSeeds)) return;
        (o.MaxDown, o.MaxUp, o.MaxDownloads, o.MaxSeeds) = (down, up, downloads, seeds);
        _settings.Save();
        await _torrents.ApplyAsync();
        ShowRows();
        Say(o.Slow ? "Saved. Slow mode is on now, with its own speeds from Settings." : "Saved.");
    }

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
    private void List_DoubleClick(object sender, MouseButtonEventArgs e) { if (e.OriginalSource is not DependencyObject source || ItemsControl.ContainerFromElement(List, source) is null) return; if (_torrents.Saved.FirstOrDefault(t => t.Id == Current) is { Choose: true }) ChooseFiles(Current); else Details.SelectedIndex = 1; }

    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        var rows = Selected;
        var what = rows.Count == 1 ? rows[0].Name : $"{rows.Count} torrents";
        if (rows.Count == 0 || MessageBox.Show(Window.GetWindow(this)!, $"Remove {what}, including what is not complete yet? What is already in Files stays.", "Remove torrent", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await EachAsync(_torrents.RemoveAsync);
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = MoreButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Add(string text, Func<Task> action, bool enabled = true) { var item = new MenuItem { Header = text, IsEnabled = enabled }; item.Click += async (_, _) => await action(); menu.Items.Add(item); }
        bool one = Selected.Count == 1;
        var saved = _torrents.Saved.FirstOrDefault(t => t.Id == Current);
        Add("Choose files…", () => { ChooseFiles(Current); return Task.CompletedTask; }, one && _torrents.FilesOf(Current).Count > 0);
        Add("Skip the queue", () => EachAsync(_torrents.ForceAsync));
        Add("To the top", () => EachAsync(id => _torrents.MoveAsync(id, int.MinValue)));
        Add("To the bottom", () => EachAsync(id => _torrents.MoveAsync(id, int.MaxValue)));
        menu.Items.Add(new Separator());
        Add("Look for new peers now", () => EachAsync(_torrents.AnnounceAsync));
        Add("Check again", () => EachAsync(_torrents.RecheckAsync));
        menu.Items.Add(new Separator());
        Add("Copy magnet link", () => { Clipboard.SetText(string.Join("\r\n", Selected.Select(r => _torrents.MagnetOf(r.Id)))); Say("The magnet link is on the clipboard."); return Task.CompletedTask; });
        Add("Save torrent file…", () => { TorrentWindows.Save(Window.GetWindow(this)!, saved!.Name, saved.File); return Task.CompletedTask; }, one && saved?.File.Length > 0);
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
        if (chosen.Count == 0) { Say("Choose one or more files first."); return; }
        if (level == 0 && _torrents.FilesOf(Current).All(f => f.Priority == "no" || chosen.Any(c => c.Index == f.Index))) { Say("At least one file must remain. Otherwise remove the torrent."); return; }
        await _torrents.PrioritiseAsync(Current, chosen.ToDictionary(f => f.Index, _ => level));
        await RefreshAsync();
    }

    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        var chosen = FileList.SelectedItems.OfType<TorrentFileRow>().ToList();
        // Meestal zit er één film in: dan hoef je niets te kiezen.
        if (chosen.Count == 0) chosen = _torrents.FilesOf(Current).Where(f => FileKinds.Of(f.Name) == FileKind.Media && !f.Name.Contains("sample", StringComparison.OrdinalIgnoreCase)).ToList();
        if (chosen is not [var file]) { Say("Choose one video or sound file first."); return; }
        if (FileKinds.Of(file.Name) != FileKind.Media) { Say("Only video and sound can be played while downloading."); return; }
        await _actions.Play(Current, file);
    }

    private async void Peer_Click(object sender, RoutedEventArgs e)
    {
        if (!System.Net.IPEndPoint.TryParse(PeerBox.Text.Trim(), out var at) || at.Port == 0) { Say("Use an IP address with a port, for example 203.0.113.5:51413."); return; }
        await _torrents.AddPeerAsync(Current, $"{(at.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? "ipv6" : "ipv4")}://{at}");
        PeerBox.Clear();
    }

    private async void Announce_Click(object sender, RoutedEventArgs e) { Say("Asking trackers…"); await _torrents.AnnounceAsync(Current); await RefreshAsync(); }

    private async void TrackerAdd_Click(object sender, RoutedEventArgs e)
    {
        var urls = TorrentOptions.Trackers(TrackerBox.Text);
        if (urls.Count == 0) { Say("Use an address that starts with http://, https:// or udp://."); return; }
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
        if (!int.TryParse(OwnDown.Text, out int down) || !int.TryParse(OwnUp.Text, out int up) || down is < 0 or > 2_000_000 || up is < 0 or > 2_000_000) { Say("Use a number from 0 to 2000000 for the speeds."); return; }
        int seed = OwnSeed.SelectedIndex;
        await _torrents.ChangeAsync(Current, s => (s.MaxDown, s.MaxUp, s.Label, s.Sequential, s.SeedAfter) = (down, up, OwnLabel.Text.Trim(), OwnOrder.IsChecked == true, seed <= 0 ? null : seed - 1));
        Say("Saved.");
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
        if (VpnBox.IsChecked != true && MessageBox.Show(Window.GetWindow(this)!, "Without a VPN everyone in the same torrent sees your real IP address, and your provider sees that you use torrents. Allow it anyway?", "Without VPN", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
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
        ShowLimits();
        await _torrents.ApplyAsync();
        ShowRows();
    }

    private void Feeds_Click(object sender, RoutedEventArgs e) => TorrentWindows.Feeds(Window.GetWindow(this)!, _settings, _actions);

    private async void Make_Click(object sender, RoutedEventArgs e)
    {
        if (await TorrentWindows.MakeAsync(Window.GetWindow(this)!) is not { } made) return;
        if (!TorrentWindows.Save(Window.GetWindow(this)!, Path.GetFileName(made.Path.TrimEnd('\\', '/')), made.Data) | !made.Share) return;
        Say("Preparing files for sharing…");
        var problem = await _torrents.ShareAsync(made.Data, made.Path);
        await RefreshAsync();
        Say(problem ?? "Your torrent is being shared. FreeW3 shares an encrypted copy; your own files stay where they are.");
    }
}

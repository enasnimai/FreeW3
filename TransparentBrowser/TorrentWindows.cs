using Microsoft.Win32;
using MonoTorrent;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

/// <summary>De vensters bij torrents: toevoegen, instellingen, RSS en zelf maken.</summary>
public static class TorrentWindows
{
    public static readonly Dictionary<TorrentFeed, List<FeedItem>> FeedItems = [];

    private static Window Make(Window owner, string title, double width, UIElement content, double height = 0)
    {
        var window = new Window { Title = title, Owner = owner, Icon = owner.Icon, Width = width, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = content, ShowInTaskbar = false };
        if (height > 0) window.Height = height; else (window.SizeToContent, window.ResizeMode, window.MaxHeight) = (SizeToContent.Height, ResizeMode.NoResize, SystemParameters.WorkArea.Height);
        return window;
    }

    private static T Named<T>(T element, string id, string name = "") where T : FrameworkElement
    {
        System.Windows.Automation.AutomationProperties.SetAutomationId(element, id);
        if (name.Length > 0) System.Windows.Automation.AutomationProperties.SetName(element, name);
        return element;
    }

    private static TextBlock Text(string text, bool quiet = false)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 8, 6) };
        if (quiet) block.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        return block;
    }

    private static TextBox Box(string id, string name, string value, double width = 80) => Named(new TextBox { Text = value, Width = width, Margin = new(0, 0, 14, 6) }, id, name);
    private static CheckBox Check(string id, string text, bool on) => Named(new CheckBox { Content = text, IsChecked = on, Margin = new(0, 0, 14, 6) }, id);
    private static ComboBox Choice(string id, string name, int chosen, params string[] options) => Named(new ComboBox { ItemsSource = options, SelectedIndex = chosen, MinWidth = 200, Margin = new(0, 0, 14, 6) }, id, name);
    private static WrapPanel Line(params UIElement[] parts) { var line = new WrapPanel(); foreach (var part in parts) line.Children.Add(part); return line; }
    private static StackPanel Stack(params UIElement[] parts) { var stack = new StackPanel { Margin = new(12) }; foreach (var part in parts) stack.Children.Add(part); return stack; }
    private static Button Push(string id, string text, Action action, bool main = false) { var button = Named(new Button { Content = text, Margin = new(0, 0, 8, 6), IsDefault = main }, id); if (main) button.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle"); button.Click += (_, _) => action(); return button; }

    /// <returns>Of het bewaard is.</returns>
    public static bool Save(Window owner, string name, byte[] data)
    {
        var dialog = new SaveFileDialog { Title = "Save torrent file", Filter = "Torrents|*.torrent", FileName = FileKinds.CleanName(name) + ".torrent" };
        if (dialog.ShowDialog(owner) != true) return false;
        try { File.WriteAllBytes(dialog.FileName, data); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { MessageBox.Show(owner, ex.Message, "Could not save", MessageBoxButton.OK, MessageBoxImage.Error); return false; }
    }

    /// <summary>De trackers van een torrent als tekst: één per regel, vrij te wijzigen.</summary>
    /// <returns>null als je annuleert.</returns>
    public static List<string>? EditTrackers(Window owner, string name, IEnumerable<string> trackers)
    {
        List<string>? result = null;
        var box = Named(new TextBox { Text = string.Join("\r\n", trackers), AcceptsReturn = true, Height = 260, FontFamily = new("Consolas"), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new(0, 4, 0, 6) }, "TrackerText", "Trackers");
        var wrong = Named(Text(""), "TrackerWrong");
        Window window = null!;
        var save = Push("TrackerSave", "Save", () =>
        {
            var lines = box.Text.Split((char[])['\r', '\n', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            var good = TorrentOptions.Trackers(box.Text);
            if (lines.FirstOrDefault(l => !good.Contains(l)) is { } bad) { wrong.Text = $"This is not a tracker: {bad}. Use an address that starts with http://, https:// or udp://."; return; }
            result = good;
            window.DialogResult = true;
        }, true);
        window = Make(owner, "Trackers", 640, Stack(Text(name), Text("One address per line. Remove a line to stop using that tracker. This only changes this torrent.", true), box, wrong,
            Line(save, Named(new Button { Content = "Cancel", IsCancel = true, Margin = new(0, 0, 8, 6) }, "TrackerCancel"))));
        window.ShowDialog();
        return result;
    }

    // ---- Toevoegen: welke bestanden? ----

    /// <returns>null als je annuleert.</returns>
    public static Action<SavedTorrent>? Choose(Window owner, Torrent torrent, TorrentOptions options, IEnumerable<string> labels, SavedTorrent? now = null)
    {
        var boxes = torrent.Files.Select((f, i) => (File: f, Index: i)).Where(x => !x.File.Path.Contains(".pad"))
            .Select(x => (x.Index, x.File.Length, Box: Named(new CheckBox { Content = $"{x.File.Path}   {FileKinds.SizeText(x.File.Length)}", IsChecked = now?.Priorities.GetValueOrDefault(x.Index, 4) != 0, MinHeight = 24, Margin = new(2, 0, 0, 0) }, "File_" + x.Index))).ToList();
        var list = new StackPanel();
        foreach (var x in boxes) list.Children.Add(x.Box);
        var total = Text("");
        var label = Named(new ComboBox { IsEditable = true, Width = 160, ItemsSource = labels.Where(l => l.Length > 0).Distinct().Order().ToList(), Text = now?.Label ?? "", Margin = new(0, 0, 14, 6) }, "LabelBox", "Label");
        var paused = Check("PausedBox", "Do not start yet", now is null ? options.StartPaused : now.Paused);
        var order = Check("OrderBox", "Download in order", now?.Sequential ?? false);
        Window? window = null;
        bool ok = false;
        var add = Push("OkButton", now is null ? "Add" : "Save", () => { ok = true; window!.Close(); }, main: true);
        void Count() { total.Text = $"Selected: {FileKinds.SizeText(boxes.Where(b => b.Box.IsChecked == true).Sum(b => b.Length))} of {FileKinds.SizeText(boxes.Sum(b => b.Length))}"; add.IsEnabled = boxes.Any(b => b.Box.IsChecked == true); }
        foreach (var x in boxes) x.Box.Click += (_, _) => Count();
        void All(bool on) { foreach (var x in boxes) x.Box.IsChecked = on; Count(); }
        Count();
        var bottom = new StackPanel { Children = { total, Line(Text("Label"), label, paused, order), Line(add, new Button { Content = "Cancel", IsCancel = true, Margin = new(0, 0, 0, 6) }) } };
        var top = new StackPanel { Children = { Text(torrent.Name), Line(Push("AllButton", "Everything", () => All(true)), Push("NoneButton", "Nothing", () => All(false))) } };
        DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(bottom, Dock.Bottom);
        window = Make(owner, "Add torrent", 720, new DockPanel { Margin = new(18), Children = { top, bottom, new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list, Margin = new(0, 0, 0, 10) } } }, 560);
        window.ShowDialog();
        if (!ok) return null;
        return t =>
        {
            t.Priorities = boxes.Where(b => b.Box.IsChecked != true).ToDictionary(b => b.Index, _ => 0);
            if (now is not null) foreach (var (index, value) in now.Priorities) if (value != 0) t.Priorities.TryAdd(index, value);
            (t.Label, t.Paused, t.Sequential) = (label.Text.Trim(), paused.IsChecked == true, order.IsChecked == true);
        };
    }

    // ---- Instellingen ----

    /// <returns>true als er iets te bewaren valt.</returns>
    public static bool Settings(Window owner, TorrentOptions o, Torrents torrents, Func<HttpClient> http)
    {
        TextBox down = Box("MaxDown", "Down", $"{o.MaxDown}"), up = Box("MaxUp", "Seeding", $"{o.MaxUp}"), slowDown = Box("SlowDown", "Slow download", $"{o.SlowDown}"), slowUp = Box("SlowUp", "Slow upload", $"{o.SlowUp}");
        TextBox from = Box("PlanFrom", "From", o.PlanFrom, 70), to = Box("PlanTo", "Until", o.PlanTo, 70);
        CheckBox planned = Check("Planned", "Use schedule", o.Planned);
        var days = "Mo Tu We Th Fr Sa Su".Split(' ').Select((d, i) => Check("Day" + i, d, (o.PlanDays >> i & 1) == 1)).ToArray();
        ComboBox planKind = Choice("PlanKind", "During those hours", o.PlanStops ? 1 : 0, "Slow mode", "Pause everything");
        TextBox downloads = Box("MaxDownloads", "Downloads at once", $"{o.MaxDownloads}", 60), seeds = Box("MaxSeeds", "Seeds at once", $"{o.MaxSeeds}", 60), connections = Box("MaxConnections", "Connections", $"{o.MaxConnections}", 60), each = Box("MaxPerTorrent", "Connections per torrent", $"{o.MaxPerTorrent}", 60), slots = Box("UploadSlots", "Upload to", $"{o.UploadSlots}", 60), cache = Box("CacheMb", "Memory", $"{o.CacheMb}", 60);
        CheckBox choose = Check("Choose", "Ask which files I want when adding", o.Choose), paused = Check("StartPaused", "Do not start new torrents right away", o.StartPaused), awake = Check("StayAwake", "Keep the PC awake while something is downloading", o.StayAwake);
        ComboBox after = Choice("SeedAfter", "When a torrent is complete", o.SeedAfter, "Stop", "Seed until the goal", "Keep seeding");
        TextBox ratio = Box("SeedRatio", "Ratio", $"{o.SeedRatio}", 60), minutes = Box("SeedMinutes", "Minutes", $"{o.SeedMinutes}", 60);
        CheckBox keep = Check("KeepFinished", "Keep complete torrents in the list (uses extra disk space)", o.KeepFinished);
        ComboBox encryption = Choice("Encryption", "Encryption", o.Encryption, "Any", "Prefer encrypted", "Encrypted only");
        CheckBox dht = Check("Dht", "Find peers via DHT (only without VPN)", o.Dht), exchange = Check("Exchange", "Peers via other peers (PEX)", o.Exchange), listen = Check("Listen", "Allow incoming connections (only without VPN)", o.Listen), upnp = Check("Upnp", "Open the port in the router automatically (UPnP)", o.Upnp);
        TextBox port = Box("Port", "Port", $"{o.Port}", 70);
        var trackers = Named(new TextBox { Text = o.ExtraTrackers, AcceptsReturn = true, Height = 80, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new(0, 0, 0, 10) }, "ExtraTrackers", "Extra trackers");
        CheckBox useList = Check("UseBlocklist", "Refuse addresses on the blocklist", o.UseBlocklist);
        var listUrl = Box("BlocklistUrl", "Address of the list", o.BlocklistUrl, 360);
        var listState = Text(torrents.Blocked > 0 ? $"In use: {torrents.Blocked} ranges." : File.Exists(torrents.FilterFile) ? "A list has been saved." : "No list yet.", quiet: true);
        var message = Text("");
        message.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
        Window? window = null;
        bool saved = false;

        void Take(Stream data) { try { listState.Text = $"Saved: {torrents.SetFilter(data)} ranges."; useList.IsChecked = true; } catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { listState.Text = ex.Message; } }
        var pick = Push("PickList", "From a file…", () => { var d = new OpenFileDialog { Title = "Blocklist", Filter = "Lists|*.dat;*.txt;*.p2p;*.gz;*.zip|All|*.*" }; if (d.ShowDialog(window) == true) { using var data = File.OpenRead(d.FileName); Take(data); } });
        var fetch = Push("FetchList", "Fetch", async () =>
        {
            if (!Uri.TryCreate(listUrl.Text.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) { listState.Text = "Enter the address of a list first."; return; }
            listState.Text = "Fetching…";
            try { using var client = http(); Take(new MemoryStream(await client.GetByteArrayAsync(uri))); }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException) { listState.Text = $"Could not fetch: {ex.Message}"; }
        });

        void Store()
        {
            string? wrong = null;
            int Number(TextBox box, int min, int max) { if (int.TryParse(box.Text.Trim(), out int n) && n >= min && n <= max) return n; wrong ??= $"{System.Windows.Automation.AutomationProperties.GetName(box)}: use a number from {min} to {max}."; return 0; }
            const int Fast = 2_000_000;
            var numbers = (Number(down, 0, Fast), Number(up, 0, Fast), Number(slowDown, 1, Fast), Number(slowUp, 1, Fast), Number(downloads, 1, 50), Number(seeds, 1, 50), Number(connections, 10, 2000), Number(each, 5, 500), Number(slots, 1, 100), Number(cache, 1, 512), Number(ratio, 0, 100_000), Number(minutes, 0, 1_000_000), Number(port, 1024, 65535));
            if (!TorrentOptions.TryTime(from.Text, out _) || !TorrentOptions.TryTime(to.Text, out _)) wrong ??= "Use a time such as 08:00 for the schedule.";
            if (planned.IsChecked == true && days.All(d => d.IsChecked != true)) wrong ??= "Choose at least one day for the schedule.";
            if (after.SelectedIndex == 1 && numbers.Item11 == 0 && numbers.Item12 == 0) wrong ??= "Set a goal: a ratio or a number of minutes.";
            if (wrong is not null) { message.Text = wrong; return; }
            (o.MaxDown, o.MaxUp, o.SlowDown, o.SlowUp, o.MaxDownloads, o.MaxSeeds, o.MaxConnections, o.MaxPerTorrent, o.UploadSlots, o.CacheMb, o.SeedRatio, o.SeedMinutes, o.Port) = numbers;
            (o.Planned, o.PlanFrom, o.PlanTo, o.PlanStops, o.PlanDays) = (planned.IsChecked == true, from.Text.Trim(), to.Text.Trim(), planKind.SelectedIndex == 1, days.Select((d, i) => d.IsChecked == true ? 1 << i : 0).Sum());
            (o.Choose, o.StartPaused, o.StayAwake, o.SeedAfter, o.KeepFinished) = (choose.IsChecked == true, paused.IsChecked == true, awake.IsChecked == true, after.SelectedIndex, keep.IsChecked == true);
            (o.Encryption, o.Dht, o.Exchange, o.Listen, o.Upnp) = (encryption.SelectedIndex, dht.IsChecked == true, exchange.IsChecked == true, listen.IsChecked == true, upnp.IsChecked == true);
            (o.ExtraTrackers, o.UseBlocklist, o.BlocklistUrl) = (string.Join("\r\n", TorrentOptions.Trackers(trackers.Text)), useList.IsChecked == true, listUrl.Text.Trim());
            saved = true;
            window!.Close();
        }

        TabItem Tab(string id, string header, params UIElement[] parts) => Named(new TabItem { Header = header, Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = Stack(parts) } }, id);
        var tabs = new TabControl { Items = {
            Tab("SpeedSettings", "Speed", Text("In kB per second. 0 is unlimited.", quiet: true), Line(Text("Download, at most"), down, Text("Upload, at most"), up), Line(Text("Slow mode: download"), slowDown, Text("upload"), slowUp),
                planned, Line(Text("From"), from, Text("to"), to, planKind), Line(days)),
            Tab("QueueSettings", "Queue", Line(Text("Downloads at once"), downloads, Text("Seeds at once"), seeds), choose, paused, awake),
            Tab("SeedSettings", "Seeding", Line(Text("When a torrent is complete"), after), Line(Text("Goal: uploaded, in % of the size"), ratio, Text("or minutes"), minutes), Text("The first goal reached counts. 0 does not count. Your files are already in Files by then.", quiet: true), keep),
            Tab("NetworkSettings", "Connection", Line(Text("Encryption"), encryption), dht, exchange, listen, Line(Text("Port"), port, upnp), Line(Text("Connections"), connections, Text("per torrent"), each), Line(Text("Upload to at most"), slots, Text("at once per torrent")), Line(Text("Disk memory (MB)"), cache),
                Text("Everything also works without incoming connections, but you may find fewer peers.", quiet: true)),
            Tab("ListSettings", "Trackers and lists", Text("Extra trackers for every torrent, one per line. Private torrents never get them."), trackers, useList, Line(listUrl, fetch, pick), listState) } };
        var foot = new StackPanel { Margin = new(0, 10, 0, 0), Children = { message, Line(Push("SaveSettings", "Save", Store, main: true), new Button { Content = "Cancel", IsCancel = true, Margin = new(0, 0, 0, 6) }) } };
        DockPanel.SetDock(foot, Dock.Bottom);
        window = Make(owner, "Torrent settings", 700, new DockPanel { Margin = new(18), Children = { foot, tabs } }, 500);
        window.ShowDialog();
        return saved;
    }

    // ---- RSS ----

    public static void Feeds(Window owner, BrowserSettings settings, TorrentActions actions)
    {
        var o = settings.Torrent;
        var feeds = Named(new ListBox { Height = 110, Margin = new(0, 0, 0, 8) }, "FeedList", "Channels");
        var items = Named(new ListBox { SelectionMode = SelectionMode.Extended }, "ItemList", "Messages");
        TextBox url = Box("FeedUrl", "Address", "", 420), want = Box("FeedWant", "With these words", "", 190), avoid = Box("FeedAvoid", "Without these words", "", 190), label = Box("FeedLabel", "Label", "", 110), every = Box("FeedMinutes", "Minutes", $"{o.FeedMinutes}", 50);
        var auto = Check("FeedAuto", "Add matches automatically", false);
        var state = Text("", quiet: true);
        TorrentFeed? Current() => feeds.SelectedIndex >= 0 ? o.Feeds[feeds.SelectedIndex] : null;
        void Fill(int choose) { feeds.ItemsSource = o.Feeds.Select(f => f.Url + (f.Auto ? "   (automatic)" : "")).ToList(); feeds.SelectedIndex = Math.Min(choose, o.Feeds.Count - 1); }
        void ShowItems() => items.ItemsSource = Current() is { } f && FeedItems.TryGetValue(f, out var found) ? found : null;
        feeds.SelectionChanged += (_, _) => { if (Current() is { } f) (url.Text, want.Text, avoid.Text, label.Text, auto.IsChecked) = (f.Url, f.Want, f.Avoid, f.Label, f.Auto); ShowItems(); };
        async Task Read() { state.Text = "Fetching…"; await actions.ReadFeeds(); ShowItems(); state.Text = items.Items.Count == 0 ? "Nothing found. Is the VPN on and is the address right?" : $"{items.Items.Count} items."; }
        async void Store(bool fresh)
        {
            if (!Uri.TryCreate(url.Text.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) { state.Text = "Use an address that starts with https:// or http://."; return; }
            if (auto.IsChecked == true && want.Text.Trim().Length == 0) { state.Text = "Enter words an item must contain, or * for everything."; return; }
            if (int.TryParse(every.Text, out int m) && m is >= 5 and <= 1440) o.FeedMinutes = m;
            var feed = fresh ? new TorrentFeed() : Current();
            if (feed is null) { state.Text = "Choose a feed first."; return; }
            (feed.Url, feed.Want, feed.Avoid, feed.Label, feed.Auto) = (uri.AbsoluteUri, want.Text.Trim(), avoid.Text.Trim(), label.Text.Trim(), auto.IsChecked == true);
            if (fresh) o.Feeds.Add(feed);
            settings.Save();
            Fill(o.Feeds.IndexOf(feed));
            await Read();
        }
        Fill(0);
        var top = new StackPanel { Children = { Text("Follow an RSS feed and let FreeW3 add what matches. With the VPN rule at the top of the page, nothing is fetched without a VPN.", quiet: true), feeds,
            Line(Text("Address"), url), Line(Text("With"), want, Text("without"), avoid, Text("label"), label), Line(auto, Text("every"), every, Text("minutes")),
            Line(Push("FeedAdd", "Add as new", () => Store(true), main: true), Push("FeedSave", "Save change", () => Store(false)), Push("FeedRemove", "Remove", () => { if (Current() is { } f) { o.Feeds.Remove(f); FeedItems.Remove(f); settings.Save(); Fill(0); ShowItems(); } }), Push("FeedRead", "Fetch now", async () => await Read())) } };
        var bottom = Line(Push("ItemAdd", "Add selected items", async () =>
        {
            foreach (var item in items.SelectedItems.OfType<FeedItem>().ToList())
                try { if (item.Link.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase)) await actions.Add(item.Link, null); else { using var http = actions.Http(); await actions.Add("", await http.GetByteArrayAsync(item.Link)); } }
                catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException) { state.Text = ex.Message; }
        }), state);
        DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(bottom, Dock.Bottom);
        Make(owner, "RSS for torrents", 760, new DockPanel { Margin = new(18), Children = { top, bottom, items } }, 640).ShowDialog();
    }

    // ---- Zelf maken ----

    public static Task<(byte[] Data, string Path, bool Share)?> MakeAsync(Window owner)
    {
        var path = Box("MakePath", "File or folder", "", 430);
        var trackers = Named(new TextBox { AcceptsReturn = true, Height = 70, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new(0, 0, 0, 8) }, "MakeTrackers", "Trackers");
        var comment = Box("MakeComment", "Note", "", 430);
        CheckBox closed = Check("MakePrivate", "Private: only via these trackers", false), share = Check("MakeShare", "Share right afterwards", true);
        var state = Text("Without a tracker others find you via DHT, and only if you share without a VPN. Your name or computer is not included.", quiet: true);
        var stop = new CancellationTokenSource();
        (byte[], string, bool)? result = null;
        Window? window = null;
        Button? make = null;
        make = Push("MakeOk", "Create", async () =>
        {
            var from = path.Text.Trim().Trim('"');
            var urls = TorrentOptions.Trackers(trackers.Text);
            if (!File.Exists(from) && !(Directory.Exists(from) && Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).Any())) { state.Text = "Choose a file, or a folder with files."; return; }
            if (closed.IsChecked == true && urls.Count == 0) { state.Text = "A private torrent needs at least one tracker."; return; }
            make!.IsEnabled = false;
            try
            {
                var progress = new Progress<double>(p => { if (!stop.IsCancellationRequested) state.Text = $"Calculating: {p:0}%"; });
                bool priv = closed.IsChecked == true;
                var note = comment.Text.Trim();
                result = (await Task.Run(() => Torrents.MakeAsync(from, urls, note, priv, ((IProgress<double>)progress).Report, stop.Token)), from, share.IsChecked == true);
                window!.Close();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TorrentException or ArgumentException) { state.Text = ex.Message; make.IsEnabled = true; }
        }, main: true);
        window = Make(owner, "Create torrent", 620, Stack(Text("File or folder"), Line(path, Push("MakeFile", "File…", () => { var d = new OpenFileDialog { Title = "What do you want to share?" }; if (d.ShowDialog(window) == true) path.Text = d.FileName; }), Push("MakeFolder", "Folder…", () => { var d = new OpenFolderDialog { Title = "What do you want to share?" }; if (d.ShowDialog(window) == true) path.Text = d.FolderName; })),
            Text("Trackers, one per line (optional)"), trackers, Text("Comment (optional)"), comment, closed, share, state, Line(make, new Button { Content = "Cancel", IsCancel = true, Margin = new(0, 0, 0, 6) })));
        window.Closed += (_, _) => stop.Cancel();
        window.ShowDialog();
        return Task.FromResult(result);
    }
}

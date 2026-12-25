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
        var dialog = new SaveFileDialog { Title = "Torrent-bestand bewaren", Filter = "Torrents|*.torrent", FileName = FileKinds.CleanName(name) + ".torrent" };
        if (dialog.ShowDialog(owner) != true) return false;
        try { File.WriteAllBytes(dialog.FileName, data); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { MessageBox.Show(owner, ex.Message, "Bewaren lukte niet", MessageBoxButton.OK, MessageBoxImage.Error); return false; }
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
        var paused = Check("PausedBox", "Nog niet starten", now is null ? options.StartPaused : now.Paused);
        var order = Check("OrderBox", "Op volgorde binnenhalen", now?.Sequential ?? false);
        Window? window = null;
        bool ok = false;
        var add = Push("OkButton", now is null ? "Toevoegen" : "Bewaren", () => { ok = true; window!.Close(); }, main: true);
        void Count() { total.Text = $"Gekozen: {FileKinds.SizeText(boxes.Where(b => b.Box.IsChecked == true).Sum(b => b.Length))} van {FileKinds.SizeText(boxes.Sum(b => b.Length))}"; add.IsEnabled = boxes.Any(b => b.Box.IsChecked == true); }
        foreach (var x in boxes) x.Box.Click += (_, _) => Count();
        void All(bool on) { foreach (var x in boxes) x.Box.IsChecked = on; Count(); }
        Count();
        var bottom = new StackPanel { Children = { total, Line(Text("Label"), label, paused, order), Line(add, new Button { Content = "Annuleren", IsCancel = true, Margin = new(0, 0, 0, 6) }) } };
        var top = new StackPanel { Children = { Text(torrent.Name), Line(Push("AllButton", "Alles", () => All(true)), Push("NoneButton", "Niets", () => All(false))) } };
        DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(bottom, Dock.Bottom);
        window = Make(owner, "Torrent toevoegen", 720, new DockPanel { Margin = new(18), Children = { top, bottom, new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list, Margin = new(0, 0, 0, 10) } } }, 560);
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
        TextBox down = Box("MaxDown", "Binnen", $"{o.MaxDown}"), up = Box("MaxUp", "Delen", $"{o.MaxUp}"), slowDown = Box("SlowDown", "Traag binnen", $"{o.SlowDown}"), slowUp = Box("SlowUp", "Traag delen", $"{o.SlowUp}");
        TextBox from = Box("PlanFrom", "Van", o.PlanFrom, 70), to = Box("PlanTo", "Tot", o.PlanTo, 70);
        CheckBox planned = Check("Planned", "Tijdplan gebruiken", o.Planned);
        var days = "ma di wo do vr za zo".Split(' ').Select((d, i) => Check("Day" + i, d, (o.PlanDays >> i & 1) == 1)).ToArray();
        ComboBox planKind = Choice("PlanKind", "In die uren", o.PlanStops ? 1 : 0, "Trage stand", "Alles stilleggen");
        TextBox downloads = Box("MaxDownloads", "Tegelijk binnenhalen", $"{o.MaxDownloads}", 60), seeds = Box("MaxSeeds", "Tegelijk delen", $"{o.MaxSeeds}", 60), connections = Box("MaxConnections", "Verbindingen", $"{o.MaxConnections}", 60), each = Box("MaxPerTorrent", "Verbindingen per torrent", $"{o.MaxPerTorrent}", 60), slots = Box("UploadSlots", "Delen met", $"{o.UploadSlots}", 60), cache = Box("CacheMb", "Geheugen", $"{o.CacheMb}", 60);
        CheckBox choose = Check("Choose", "Bij het toevoegen vragen welke bestanden ik wil", o.Choose), paused = Check("StartPaused", "Nieuwe torrents niet meteen starten", o.StartPaused), awake = Check("StayAwake", "De pc wakker houden zolang er iets binnenkomt", o.StayAwake);
        ComboBox after = Choice("SeedAfter", "Als een torrent binnen is", o.SeedAfter, "Stoppen", "Delen tot het doel", "Blijven delen");
        TextBox ratio = Box("SeedRatio", "Verhouding", $"{o.SeedRatio}", 60), minutes = Box("SeedMinutes", "Minuten", $"{o.SeedMinutes}", 60);
        CheckBox keep = Check("KeepFinished", "Klare torrents in de lijst houden (neemt extra schijfruimte)", o.KeepFinished);
        ComboBox encryption = Choice("Encryption", "Versleuteling", o.Encryption, "Maakt niet uit", "Liefst versleuteld", "Alleen versleuteld");
        CheckBox dht = Check("Dht", "Bronnen zoeken via DHT (alleen zonder VPN)", o.Dht), exchange = Check("Exchange", "Bronnen via andere bronnen (PEX)", o.Exchange), listen = Check("Listen", "Binnenkomende verbindingen toelaten (alleen zonder VPN)", o.Listen), upnp = Check("Upnp", "Poort automatisch openen in de router (UPnP)", o.Upnp);
        TextBox port = Box("Port", "Poort", $"{o.Port}", 70);
        var trackers = Named(new TextBox { Text = o.ExtraTrackers, AcceptsReturn = true, Height = 80, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new(0, 0, 0, 10) }, "ExtraTrackers", "Extra trackers");
        CheckBox useList = Check("UseBlocklist", "Adressen op de blokkeerlijst weigeren", o.UseBlocklist);
        var listUrl = Box("BlocklistUrl", "Adres van de lijst", o.BlocklistUrl, 360);
        var listState = Text(torrents.Blocked > 0 ? $"In gebruik: {torrents.Blocked} reeksen." : File.Exists(torrents.FilterFile) ? "Er is een lijst opgeslagen." : "Nog geen lijst.", quiet: true);
        var message = Text("");
        message.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
        Window? window = null;
        bool saved = false;

        void Take(Stream data) { try { listState.Text = $"Bewaard: {torrents.SetFilter(data)} reeksen."; useList.IsChecked = true; } catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { listState.Text = ex.Message; } }
        var pick = Push("PickList", "Uit een bestand…", () => { var d = new OpenFileDialog { Title = "Blokkeerlijst", Filter = "Lijsten|*.dat;*.txt;*.p2p;*.gz;*.zip|Alles|*.*" }; if (d.ShowDialog(window) == true) { using var data = File.OpenRead(d.FileName); Take(data); } });
        var fetch = Push("FetchList", "Ophalen", async () =>
        {
            if (!Uri.TryCreate(listUrl.Text.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) { listState.Text = "Vul eerst het adres van een lijst in."; return; }
            listState.Text = "Ophalen…";
            try { using var client = http(); Take(new MemoryStream(await client.GetByteArrayAsync(uri))); }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException) { listState.Text = $"Ophalen lukte niet: {ex.Message}"; }
        });

        void Store()
        {
            string? wrong = null;
            int Number(TextBox box, int min, int max) { if (int.TryParse(box.Text.Trim(), out int n) && n >= min && n <= max) return n; wrong ??= $"{System.Windows.Automation.AutomationProperties.GetName(box)}: gebruik een getal van {min} tot {max}."; return 0; }
            const int Fast = 2_000_000;
            var numbers = (Number(down, 0, Fast), Number(up, 0, Fast), Number(slowDown, 1, Fast), Number(slowUp, 1, Fast), Number(downloads, 1, 50), Number(seeds, 1, 50), Number(connections, 10, 2000), Number(each, 5, 500), Number(slots, 1, 100), Number(cache, 1, 512), Number(ratio, 0, 100_000), Number(minutes, 0, 1_000_000), Number(port, 1024, 65535));
            if (!TorrentOptions.TryTime(from.Text, out _) || !TorrentOptions.TryTime(to.Text, out _)) wrong ??= "Gebruik voor het tijdplan een uur zoals 08:00.";
            if (planned.IsChecked == true && days.All(d => d.IsChecked != true)) wrong ??= "Kies minstens één dag voor het tijdplan.";
            if (after.SelectedIndex == 1 && numbers.Item11 == 0 && numbers.Item12 == 0) wrong ??= "Geef een doel op: een verhouding of een aantal minuten.";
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
            Tab("SpeedSettings", "Snelheid", Text("In kB per seconde. 0 is onbeperkt.", quiet: true), Line(Text("Binnen, hoogstens"), down, Text("Delen, hoogstens"), up), Line(Text("Trage stand: binnen"), slowDown, Text("delen"), slowUp),
                planned, Line(Text("Van"), from, Text("tot"), to, planKind), Line(days)),
            Tab("QueueSettings", "Wachtrij", Line(Text("Tegelijk binnenhalen"), downloads, Text("Tegelijk delen"), seeds), choose, paused, awake),
            Tab("SeedSettings", "Delen", Line(Text("Als een torrent binnen is"), after), Line(Text("Doel: gedeeld, in % van de grootte"), ratio, Text("of minuten"), minutes), Text("Het eerste doel dat bereikt is, telt. 0 telt niet mee. Je bestanden staan dan al bij Bestanden.", quiet: true), keep),
            Tab("NetworkSettings", "Verbinding", Line(Text("Versleuteling"), encryption), dht, exchange, listen, Line(Text("Poort"), port, upnp), Line(Text("Verbindingen"), connections, Text("per torrent"), each), Line(Text("Delen met hoogstens"), slots, Text("tegelijk per torrent")), Line(Text("Geheugen voor de schijf (MB)"), cache),
                Text("Zonder binnenkomende verbindingen werkt alles ook, maar vind je soms minder bronnen.", quiet: true)),
            Tab("ListSettings", "Trackers en lijsten", Text("Extra trackers voor elke torrent, één per regel. Besloten torrents krijgen ze nooit."), trackers, useList, Line(listUrl, fetch, pick), listState) } };
        var foot = new StackPanel { Margin = new(0, 10, 0, 0), Children = { message, Line(Push("SaveSettings", "Bewaren", Store, main: true), new Button { Content = "Annuleren", IsCancel = true, Margin = new(0, 0, 0, 6) }) } };
        DockPanel.SetDock(foot, Dock.Bottom);
        window = Make(owner, "Instellingen voor torrents", 700, new DockPanel { Margin = new(18), Children = { foot, tabs } }, 500);
        window.ShowDialog();
        return saved;
    }

    // ---- RSS ----

    public static void Feeds(Window owner, BrowserSettings settings, TorrentActions actions)
    {
        var o = settings.Torrent;
        var feeds = Named(new ListBox { Height = 110, Margin = new(0, 0, 0, 8) }, "FeedList", "Kanalen");
        var items = Named(new ListBox { SelectionMode = SelectionMode.Extended }, "ItemList", "Berichten");
        TextBox url = Box("FeedUrl", "Adres", "", 420), want = Box("FeedWant", "Met deze woorden", "", 190), avoid = Box("FeedAvoid", "Zonder deze woorden", "", 190), label = Box("FeedLabel", "Label", "", 110), every = Box("FeedMinutes", "Minuten", $"{o.FeedMinutes}", 50);
        var auto = Check("FeedAuto", "Wat past automatisch toevoegen", false);
        var state = Text("", quiet: true);
        TorrentFeed? Current() => feeds.SelectedIndex >= 0 ? o.Feeds[feeds.SelectedIndex] : null;
        void Fill(int choose) { feeds.ItemsSource = o.Feeds.Select(f => f.Url + (f.Auto ? "   (automatisch)" : "")).ToList(); feeds.SelectedIndex = Math.Min(choose, o.Feeds.Count - 1); }
        void ShowItems() => items.ItemsSource = Current() is { } f && FeedItems.TryGetValue(f, out var found) ? found : null;
        feeds.SelectionChanged += (_, _) => { if (Current() is { } f) (url.Text, want.Text, avoid.Text, label.Text, auto.IsChecked) = (f.Url, f.Want, f.Avoid, f.Label, f.Auto); ShowItems(); };
        async Task Read() { state.Text = "Ophalen…"; await actions.ReadFeeds(); ShowItems(); state.Text = items.Items.Count == 0 ? "Niets gevonden. Staat de VPN aan en klopt het adres?" : $"{items.Items.Count} berichten."; }
        async void Store(bool fresh)
        {
            if (!Uri.TryCreate(url.Text.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) { state.Text = "Gebruik een adres dat begint met https:// of http://."; return; }
            if (auto.IsChecked == true && want.Text.Trim().Length == 0) { state.Text = "Geef woorden op waaraan een bericht moet voldoen, of * voor alles."; return; }
            if (int.TryParse(every.Text, out int m) && m is >= 5 and <= 1440) o.FeedMinutes = m;
            var feed = fresh ? new TorrentFeed() : Current();
            if (feed is null) { state.Text = "Kies eerst een kanaal."; return; }
            (feed.Url, feed.Want, feed.Avoid, feed.Label, feed.Auto) = (uri.AbsoluteUri, want.Text.Trim(), avoid.Text.Trim(), label.Text.Trim(), auto.IsChecked == true);
            if (fresh) o.Feeds.Add(feed);
            settings.Save();
            Fill(o.Feeds.IndexOf(feed));
            await Read();
        }
        Fill(0);
        var top = new StackPanel { Children = { Text("Volg een RSS-kanaal en laat FreeW3 toevoegen wat past. Met de VPN-regel hierboven op de pagina wordt er zonder VPN niets opgehaald.", quiet: true), feeds,
            Line(Text("Adres"), url), Line(Text("Met"), want, Text("zonder"), avoid, Text("label"), label), Line(auto, Text("elke"), every, Text("minuten")),
            Line(Push("FeedAdd", "Toevoegen als nieuw", () => Store(true), main: true), Push("FeedSave", "Wijziging bewaren", () => Store(false)), Push("FeedRemove", "Verwijderen", () => { if (Current() is { } f) { o.Feeds.Remove(f); FeedItems.Remove(f); settings.Save(); Fill(0); ShowItems(); } }), Push("FeedRead", "Nu ophalen", async () => await Read())) } };
        var bottom = Line(Push("ItemAdd", "Gekozen berichten toevoegen", async () =>
        {
            foreach (var item in items.SelectedItems.OfType<FeedItem>().ToList())
                try { if (item.Link.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase)) await actions.Add(item.Link, null); else { using var http = actions.Http(); await actions.Add("", await http.GetByteArrayAsync(item.Link)); } }
                catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException) { state.Text = ex.Message; }
        }), state);
        DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(bottom, Dock.Bottom);
        Make(owner, "RSS voor torrents", 760, new DockPanel { Margin = new(18), Children = { top, bottom, items } }, 640).ShowDialog();
    }

    // ---- Zelf maken ----

    public static Task<(byte[] Data, string Path, bool Share)?> MakeAsync(Window owner)
    {
        var path = Box("MakePath", "Bestand of map", "", 430);
        var trackers = Named(new TextBox { AcceptsReturn = true, Height = 70, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new(0, 0, 0, 8) }, "MakeTrackers", "Trackers");
        var comment = Box("MakeComment", "Opmerking", "", 430);
        CheckBox closed = Check("MakePrivate", "Besloten: alleen via deze trackers", false), share = Check("MakeShare", "Daarna meteen delen", true);
        var state = Text("Zonder tracker vinden anderen je via DHT, en alleen als jij zonder VPN deelt. Je naam of computer staat er niet in.", quiet: true);
        var stop = new CancellationTokenSource();
        (byte[], string, bool)? result = null;
        Window? window = null;
        Button? make = null;
        make = Push("MakeOk", "Maken", async () =>
        {
            var from = path.Text.Trim().Trim('"');
            var urls = TorrentOptions.Trackers(trackers.Text);
            if (!File.Exists(from) && !(Directory.Exists(from) && Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).Any())) { state.Text = "Kies een bestand, of een map met bestanden."; return; }
            if (closed.IsChecked == true && urls.Count == 0) { state.Text = "Een besloten torrent heeft minstens één tracker nodig."; return; }
            make!.IsEnabled = false;
            try
            {
                var progress = new Progress<double>(p => { if (!stop.IsCancellationRequested) state.Text = $"Berekenen: {p:0}%"; });
                bool priv = closed.IsChecked == true;
                var note = comment.Text.Trim();
                result = (await Task.Run(() => Torrents.MakeAsync(from, urls, note, priv, ((IProgress<double>)progress).Report, stop.Token)), from, share.IsChecked == true);
                window!.Close();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TorrentException or ArgumentException) { state.Text = ex.Message; make.IsEnabled = true; }
        }, main: true);
        window = Make(owner, "Torrent maken", 620, Stack(Text("Bestand of map"), Line(path, Push("MakeFile", "Bestand…", () => { var d = new OpenFileDialog { Title = "Wat wil je delen?" }; if (d.ShowDialog(window) == true) path.Text = d.FileName; }), Push("MakeFolder", "Map…", () => { var d = new OpenFolderDialog { Title = "Wat wil je delen?" }; if (d.ShowDialog(window) == true) path.Text = d.FolderName; })),
            Text("Trackers, één per regel (mag leeg)"), trackers, Text("Opmerking (mag leeg)"), comment, closed, share, state, Line(make, new Button { Content = "Annuleren", IsCancel = true, Margin = new(0, 0, 0, 6) })));
        window.Closed += (_, _) => stop.Cancel();
        window.ShowDialog();
        return Task.FromResult(result);
    }
}

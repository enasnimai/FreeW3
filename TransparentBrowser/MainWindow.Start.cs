using System.Windows.Media.Imaging;
using System.IO;
using Microsoft.Web.WebView2.Core;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

// Startpagina, zoeken en het wisselen van zoekmachine.
public partial class MainWindow
{
    private SearchEngine? CurrentEngine => _settings.SearchEngine == SearchEngines.CustomId
        ? new SearchEngine(SearchEngines.CustomId, _settings.CustomSearchName, _settings.CustomSearchUrl, null)
        : SearchEngines.Known.FirstOrDefault(e => e.Id == _settings.SearchEngine);

    /// <summary>Opent een adres, of zoekt als de tekst geen adres is.</summary>
    private void Navigate(string input) => Go(_tab, input);

    private async void Go(BrowserTab? tab, string input)
    {
        var core = tab?.Core;
        bool newTab = tab?.Inner is not null; // Een hulpmiddel blijft staan; het adres opent ernaast.
        if (core is null && !newTab || input.Trim().Length == 0) return;
        if (ConfigBook.IsAddress(input)) { ShowPage(); await OpenConfigAsync(); return; }
        if (input.Trim().ToLowerInvariant() is "about:help" or "freew3:help") { ShowPage(); await OpenTabAsync(StartPage.Help); return; }
        if (OpenRequest.Address(input) is { } local && new Uri(local).IsFile)
        {
            if (newTab) await OpenTabAsync(local); else core!.Navigate(local);
            return;
        }
        if (SearchEngines.AsAddress(input) is not { } address)
        {
            // De eerste keer kies je zelf; niets is vooraf ingevuld.
            if (CurrentEngine is null && new SearchWindow(_settings) { Owner = this }.ShowDialog() != true) return;
            ShowEngine();
            address = SearchEngines.Url(CurrentEngine!, input);
        }
        if (!IsWebUri(address))
        {
            MessageBox.Show(this, "Alleen geldige HTTP- en HTTPS-adressen zijn toegestaan.",
                "Ongeldig adres", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (newTab) await OpenTabAsync(new Uri(address).AbsoluteUri);
        else core!.Navigate(new Uri(address).AbsoluteUri);
    }

    private void ShowAddress(string url) => AddressBox.Text = StartPage.Shown(url);

    private void AddressBox_TextChanged(object sender, TextChangedEventArgs e) =>
        AddressHint.Visibility = AddressBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void ShowEngine()
    {
        SearchButton.Content = $"{CurrentEngine?.Name ?? "Zoekmachine"} ▾";
        SendStartState();
    }

    private void Search_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = SearchButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var engine in Engines())
        {
            var item = new MenuItem { Header = new TextBlock { Text = engine.Name }, IsCheckable = true, IsChecked = engine.Id == _settings.SearchEngine };
            item.Click += (_, _) => SetEngine(engine.Id);
            menu.Items.Add(item);
        }
        var other = new MenuItem { Header = "Andere…" };
        other.Click += (_, _) => { if (new SearchWindow(_settings) { Owner = this }.ShowDialog() == true) ShowEngine(); };
        menu.Items.Add(other);
        menu.IsOpen = true;
    }

    private IEnumerable<SearchEngine> Engines() => _settings.CustomSearchUrl.Length == 0 ? SearchEngines.Known
        : SearchEngines.Known.Append(new SearchEngine(SearchEngines.CustomId, _settings.CustomSearchName, _settings.CustomSearchUrl, null));

    private void SetEngine(string id)
    {
        if (Engines().All(e => e.Id != id)) return;
        _settings.SearchEngine = id;
        _settings.Save();
        ShowEngine();
    }

    private void ResetHome_Click(object sender, RoutedEventArgs e)
    {
        _settings.HomePage = StartPage.Url;
        _settings.Save();
        Navigate(StartPage.Url);
    }

    // ---- Gesprek met de startpagina ----

    private void SendStartState()
    {
        foreach (var core in Cores) if (StartPage.IsStart(core.Source)) SendStartState(core);
    }

    private void SendStartState(CoreWebView2 core)
    {
        core.PostWebMessageAsJson(JsonSerializer.Serialize(new
        {
            state = new
            {
                engine = CurrentEngine?.Id,
                engines = Engines().Select(e => new { id = e.Id, name = e.Name }),
                links = _settings.QuickLinks.Select(l => new { name = l.Title, url = l.Url }),
                suggest = SuggestionsActive, adblock = _settings.AdBlockEnabled, privacy = _settings.PrivacyEnabled, vpn = _settings.VpnEnabled, expert = _strictMode,
                look = new
                {
                    background = _settings.Start.Background == "eigen" && !File.Exists(StartPage.OwnImage) ? "foto" : _settings.Start.Background, own = File.Exists(StartPage.OwnImage),
                    links = _settings.Start.ShowLinks, privacy = _settings.Start.ShowPrivacy,
                    version = File.Exists(StartPage.OwnImage) ? File.GetLastWriteTimeUtc(StartPage.OwnImage).Ticks.ToString() : ""
                }
            }
        }));
    }

    // Suggesties sturen wat je typt naar de zoekmachine; bij Stap voor stap gebeurt niets zonder toestemming.
    private bool SuggestionsActive => _settings.SearchSuggestions && !_stepping && CurrentEngine?.Suggest is not null;

    private void OnStartMessage(BrowserTab tab, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (!StartPage.IsStart(args.Source) || args.WebMessageAsJson.Length > 10_000) return; // Alleen onze eigen pagina mag knoppen bedienen.
        Dictionary<string, JsonElement>? message;
        try { message = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(args.WebMessageAsJson); }
        catch (JsonException) { return; }
        string Text(string name) => message!.TryGetValue(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        var action = Text("start");
        if (message is null || action.Length == 0) return;
        // Na de event, want sommige knoppen openen een venster of herstarten de motor.
        Dispatcher.InvokeAsync(async () =>
        {
            switch (action)
            {
                case "ready": if (tab.Core is { } ready) SendStartState(ready); break;
                case "search": Navigate(Text("q")); break;
                case "engine": SetEngine(Text("id")); break;
                case "custom":
                    if (new SearchWindow(_settings) { Owner = this }.ShowDialog() == true) { ShowEngine(); Navigate(Text("q")); }
                    break;
                case "web" when CurrentEngine is { } engine: Navigate(SearchEngines.Home(engine)); break;
                case "open": Navigate(Text("url")); break;
                case "suggest" when message.TryGetValue("n", out var n) && n.TryGetInt32(out var number): await SuggestAsync(tab, Text("q"), number); break;
                case "link": AddQuickLink(Text("name").Trim(), Text("url")); break;
                case "unlink": _settings.QuickLinks.RemoveAll(l => l.Url == Text("url")); _settings.Save(); SendStartState(); break;
                case "look": if (_settings.Start.Set(Text("key"), Text("value"))) { _settings.Save(); SendStartState(); } break;
                case "image": ChooseBackground(); break;
                case "resetlook": _settings.Start = new(); _settings.Save(); SendStartState(); break;
                case "toggle": Toggle(Text("what")); break;
            }
        });
    }

    private async Task SuggestAsync(BrowserTab tab, string query, int number)
    {
        if (!SuggestionsActive || CurrentEngine is not { } engine || query.Length < 2) return;
        AddTraffic($"BROWSER  GET     {engine.Suggest!.Replace("%s", "…")}", "zoeksuggesties");
        using var http = VpnRoute.CreateHttpClient(_route);
        http.Timeout = TimeSpan.FromSeconds(4);
        var suggestions = await SearchEngines.SuggestAsync(http, engine, query);
        if (!tab.IsClosed && tab.Core is { } core && StartPage.IsStart(core.Source))
            core.PostWebMessageAsJson(JsonSerializer.Serialize(new { suggestions, n = number }));
    }

    private void AddQuickLink(string name, string text)
    {
        if (SearchEngines.AsAddress(text) is not { } address || !IsWebUri(address))
        {
            StatusText.Text = "Dat adres klopt niet. Gebruik bijvoorbeeld www.voorbeeld.be.";
            return;
        }
        var url = new Uri(address).AbsoluteUri;
        _settings.QuickLinks.RemoveAll(l => l.Url == url);
        _settings.QuickLinks.Add(new Favorite(name.Length > 0 ? name : new Uri(url).Host, url));
        _settings.Save();
        SendStartState();
    }

    private void ChooseBackground()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Achtergrond kiezen", Filter = "Afbeeldingen|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.tif;*.tiff" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            SaveBackground(dialog.FileName, StartPage.OwnImage);
            _settings.Start.Background = "eigen";
            _settings.Save();
            SendStartState();
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException or OverflowException or System.Runtime.InteropServices.COMException)
        {
            StatusText.Text = "Deze afbeelding kan niet gebruikt worden. Probeer een jpg- of png-bestand.";
        }
    }

    /// <summary>Bewaart een verkleinde kopie, zonder locatie en andere gegevens die in een foto kunnen zitten.</summary>
    private static void SaveBackground(string source, string target)
    {
        var frame = BitmapFrame.Create(new Uri(source), BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
        // De stand van een telefoonfoto staat in de gegevens die we weglaten, dus eerst zelf draaien.
        int turn = 0;
        try { turn = (frame.Metadata as BitmapMetadata)?.GetQuery("System.Photo.Orientation") is ushort o ? o switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 } : 0; }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException) { }
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(source);
        if (frame.PixelWidth > 2560) image.DecodePixelWidth = 2560;
        image.EndInit();
        var turned = new TransformedBitmap(image, new System.Windows.Media.RotateTransform(turn));
        var encoder = new JpegBitmapEncoder { QualityLevel = 88 };
        encoder.Frames.Add(BitmapFrame.Create(turned, null, null, null));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using (var file = File.Create(target + ".tmp")) encoder.Save(file);
        File.Move(target + ".tmp", target, overwrite: true);
    }

    private void Toggle(string what)
    {
        var button = what switch { "adblock" => AdBlockButton, "vpn" => VpnButton, "privacy" => PrivacyButton, "expert" => StrictModeButton, _ => null };
        if (button?.IsEnabled == true) button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }
}

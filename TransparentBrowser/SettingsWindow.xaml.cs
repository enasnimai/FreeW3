using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TransparentBrowser;

public partial class SettingsWindow : Window
{

    private static readonly (string Property, string Text)[] Switches =
    [
        (nameof(EdgeOptions.Scripts), "Allow JavaScript"),
        (nameof(EdgeOptions.SmartScreen), "SmartScreen: warn about dangerous sites and downloads"),
        (nameof(EdgeOptions.SavePasswords), "Save passwords (does not work in private mode)"),
        (nameof(EdgeOptions.Passkeys), "Offer Windows passkeys (Windows Hello, security keys)"),
        (nameof(EdgeOptions.Autofill), "Fill in addresses and forms automatically"),
        (nameof(EdgeOptions.Dialogs), "Show message boxes from sites (alert, confirm)"),
        (nameof(EdgeOptions.ErrorPages), "Show Edge's own error pages"),
        (nameof(EdgeOptions.ContextMenus), "Right-click menu"),
        (nameof(EdgeOptions.Shortcuts), "Shortcut keys such as Ctrl+F, Ctrl+P and F5"),
        (nameof(EdgeOptions.DevTools), "Developer tools (F12)"),
        (nameof(EdgeOptions.StatusBar), "Show a link's address when you point at it"),
        (nameof(EdgeOptions.ZoomControl), "Zoom with Ctrl and the mouse wheel"),
        (nameof(EdgeOptions.PinchZoom), "Zoom with two fingers"),
        (nameof(EdgeOptions.Swipe), "Swipe to open the previous or next page")
    ];

    private readonly BrowserSettings _settings;
    private readonly Dictionary<string, CheckBox> _boxes = new();

    public bool FavoritesChanged { get; private set; }

    public SettingsWindow(BrowserSettings settings, string currentPage = "")
    {
        InitializeComponent();
        _settings = settings;
        foreach (var (property, text) in Switches)
        {
            var box = new CheckBox { Content = text, Margin = new Thickness(0, 1, 0, 1) };
            _boxes[property] = box;
            Toggles.Children.Add(box);
        }
        HomeBox.Text = StartPage.Is(settings.HomePage) ? "" : settings.HomePage;
        _currentPage = StartPage.Is(currentPage) ? "" : currentPage;
        CurrentHomeButton.IsEnabled = _currentPage.Length > 0;
        Fill(settings.Edge);
        SuggestBox.IsChecked = settings.SearchSuggestions;
        ThirdPartyBox.IsChecked = settings.BlockThirdPartyCookies;
        (ShieldBox.IsChecked, SignalsBox.IsChecked) = (settings.FingerprintShield, settings.PrivacySignals);
        BasicsBox.IsChecked = settings.IctBasics;
        RestoreBox.IsChecked = settings.RestoreTabs;
        SleepBox.Text = settings.SleepAfterMinutes.ToString();
        BackupText.Text = "Everything in one encrypted file, also for moving to another PC. " + (settings.LastBackup == default ? "You have not made a backup yet. If this PC breaks, you lose your files in FreeW3." : $"Last backup: {settings.LastBackup:dd/MM/yyyy HH:mm}.");
        LogBox.IsChecked = settings.Logging;
        ContainerBox.IsChecked = settings.Container;
        Container_Changed(this, new RoutedEventArgs());
        AgentLabel.Visibility = AgentBox.Visibility = settings.Edge.UserAgent.Length > 0 ? Visibility.Visible : Visibility.Collapsed; // Verder alleen in about:config.
        foreach (var text in (string[])["Off: Windows looks up names", .. SecureDns.Known.Select(k => k.Name), "My own address"]) DnsBox.Items.Add(text);
        int known = Array.FindIndex(SecureDns.Known, k => k.Id == settings.SecureDns);
        DnsBox.SelectedIndex = settings.SecureDns.Length == 0 ? 0 : known >= 0 ? known + 1 : DnsBox.Items.Count - 1;
        if (known < 0) DnsAddressBox.Text = settings.SecureDns;
        WindowsAppsBox.IsChecked = settings.WindowsApps;
        UsbLockBox.IsChecked = settings.LockOnUsbRemoval;
        IdleBox.Text = settings.LockAfterMinutes.ToString();
        bool locked = Secrets.Vault is not null;
        LockText.Text = locked ? $"FreeW3 is protected with {LockName(Secrets.Vault!.Slot.Lock)}. {DeviceKey.TextOf(Secrets.Vault.Slot.Device)} What FreeW3 stores is encrypted; cookies and sign-ins from the moment you close it."
            : "There is no lock. Choose a password, a USB key or a PIN; everything is then encrypted. If you forget it and also lose the recovery code, your data is gone: there is no back door.";
        LockSetButton.Content = locked ? "Choose another lock" : "Set lock";
        LockRemoveButton.Visibility = LockOptions.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
        ThemeBox.SelectedIndex = Math.Max(0, Array.IndexOf(BrowserSettings.Themes, settings.Theme));
        foreach (var button in (Button[])[ImportButton, ImportChromeButton])
            if (EdgeImport.FindProfile(EdgeImport.UserData((string)button.Tag)) is null) (button.IsEnabled, button.Content) = (false, $"No {button.Tag} profile found");
        _filled = Filled();
        Categories.SelectedIndex = Math.Clamp(_lastCategory, 0, Categories.Items.Count - 1);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) FindBox.Focus();
            else if (e.Key == Key.Escape && FindBox.Text.Length > 0) FindBox.Clear(); // Eerst het zoeken weg, dan pas het venster.
            else return;
            e.Handled = true;
        };
        // Ook bij het kruisje of Alt+F4.
        Closing += (_, e) => { if (!_leaving && !Saved && !Leave()) e.Cancel = true; };
    }

    private void Fill(EdgeOptions options)
    {
        foreach (var (property, _) in Switches) _boxes[property].IsChecked = (bool)typeof(EdgeOptions).GetProperty(property)!.GetValue(options)!;
        SchemeBox.SelectedIndex = options.ColorScheme;
        ZoomBox.Text = options.Zoom.ToString();
        LanguageBox.Text = options.Language;
        DownloadBox.Text = options.DownloadFolder;
        AgentBox.Text = options.UserAgent;
    }

    private readonly string _currentPage;
    private void BuiltInHome_Click(object sender, RoutedEventArgs e) => HomeBox.Text = "";
    private void CurrentHome_Click(object sender, RoutedEventArgs e) => HomeBox.Text = _currentPage;

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        if (EdgeImport.FindProfile(EdgeImport.UserData((string)((Button)sender).Tag)) is not { } profile) return;
        var data = EdgeImport.Read(profile);
        var known = _settings.Favorites.Select(f => f.Url).ToHashSet();
        var added = data.Favorites.Where(f => known.Add(f.Url)).ToList();
        _settings.Favorites.AddRange(added);
        _settings.Save();
        FavoritesChanged |= added.Count > 0;
        if (Directory.Exists(data.DownloadFolder)) DownloadBox.Text = data.DownloadFolder;
        if (data.Language is not null && EdgeOptions.IsLanguage(data.Language)) LanguageBox.Text = data.Language;
        if (data.Zoom is { } zoom) ZoomBox.Text = zoom.ToString();
        if (data.SavePasswords is { } passwords) _boxes[nameof(EdgeOptions.SavePasswords)].IsChecked = passwords;
        if (data.Autofill is { } autofill) _boxes[nameof(EdgeOptions.Autofill)].IsChecked = autofill;
        MessageText.Text = $"{added.Count} favorites added from {((Button)sender).Tag}. Check the other settings and click Save.";
    }

    /// <summary>Een pagina die het hoofdvenster na het sluiten opent.</summary>
    public string? Page { get; private set; }
    private void About_Click(object sender, RoutedEventArgs e) { if (!Leave()) return; Page = StartPage.About; if (IsVisible) Close(); }
    /// <summary>Wat het hoofdvenster na het sluiten doet: "slot", "slotaf" of "log".</summary>
    public string After { get; private set; } = "";
    private void LockSet_Click(object sender, RoutedEventArgs e) { if (!Leave()) return; After = "slot"; if (IsVisible) Close(); }
    private void LockRemove_Click(object sender, RoutedEventArgs e) { if (!Leave()) return; After = "slotaf"; if (IsVisible) Close(); }
    private void Connections_Click(object sender, RoutedEventArgs e) { if (!Leave()) return; After = "koppel"; if (IsVisible) Close(); }
    private void Ai_Click(object sender, RoutedEventArgs e) { if (!Leave()) return; After = "ai"; if (IsVisible) Close(); }
    private void ScanPc_Click(object sender, RoutedEventArgs e) { if (!Leave()) return; After = "scan"; if (IsVisible) Close(); }
    private void Backup_Click(object sender, RoutedEventArgs e) { if (!Leave()) return; After = "backup"; if (IsVisible) Close(); }
    private void Restore_Click(object sender, RoutedEventArgs e) { if (!Leave()) return; After = "herstel"; if (IsVisible) Close(); }
    private void Config_Click(object sender, RoutedEventArgs e) { if (!Leave()) return; After = "config"; if (IsVisible) Close(); }
    private void LogView_Click(object sender, RoutedEventArgs e) { if (!Leave()) return; After = "log"; if (IsVisible) Close(); }

    private static string LockName(LockKind kind) => kind switch
    {
        LockKind.Password => "a password", LockKind.Pin => "a PIN (not secure; switch to a strong password or a USB key)", LockKind.Usb => "a USB key",
        LockKind.Usb | LockKind.Password => "a USB key and a password", _ => "a USB key and a PIN"
    };

    private void WindowsApps_Click(object sender, RoutedEventArgs e)
    {
        if (WindowsAppsBox.IsChecked == true && MessageBox.Show(this, MainWindow.OutsideRisk + "\n\nPrograms and scripts remain excluded. Turn it on anyway?", "Risk", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            WindowsAppsBox.IsChecked = false;
    }

    public bool Components { get; private set; }
    private void Components_Click(object sender, RoutedEventArgs e) { if (!Leave()) return; Components = true; if (IsVisible) Close(); }
    public bool Erase { get; private set; }
    private void Erase_Click(object sender, RoutedEventArgs e) { if (!Leave()) return; Erase = true; if (IsVisible) Close(); }
    private void Basics_Click(object sender, RoutedEventArgs e) { if (!Leave()) return; Page = StartPage.Basics; if (IsVisible) Close(); }

    private void Default_Click(object sender, RoutedEventArgs e) => Try(MainWindow.ChooseDefaultBrowser);
    // ---- Niet-bewaarde wijzigingen ----

    private string _filled = "";
    private bool _leaving;

    // ---- Categorieën en zoeken ----

    private static int _lastCategory; // Zolang FreeW3 loopt, kom je terug waar je was.

    private void Category_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (Categories.SelectedIndex < 0) return;
        _lastCategory = Categories.SelectedIndex;
        if (FindBox.Text.Length > 0) FindBox.Clear(); else ShowSections();
    }

    private void Find_Changed(object sender, TextChangedEventArgs e)
    {
        // Tijdens het zoeken is er geen categorie gekozen; daarna weer die van daarvoor.
        if (FindBox.Text.Length > 0) Categories.SelectedIndex = -1;
        else if (Categories.SelectedIndex < 0) Categories.SelectedIndex = _lastCategory;
        ShowSections();
    }

    private void ShowSections()
    {
        FindHint.Visibility = FindBox.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        var words = FindBox.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var category = (Categories.SelectedItem as ListBoxItem)?.Content as string;
        bool any = false;
        foreach (var section in Sections.Children.OfType<StackPanel>())
        {
            bool show = words.Length > 0 ? words.All(w => $"{section.Tag} {TextOf(section)}".Contains(w, StringComparison.CurrentCultureIgnoreCase)) : category == "Everything" || category == (string)section.Tag;
            section.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            any |= show;
        }
        NothingText.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        Scroller.ScrollToTop();
    }

    /// <summary>Alle woorden die in een deel staan, ook de uitleg die pas bij aanwijzen verschijnt. Niet wat je zelf invulde.</summary>
    private static string TextOf(DependencyObject part)
    {
        var text = part switch { TextBlock block => block.Text, ContentControl { Content: string said } => said, _ => "" };
        if (part is FrameworkElement { ToolTip: string tip }) text += " " + tip;
        return text + " " + string.Join(' ', LogicalTreeHelper.GetChildren(part).OfType<DependencyObject>().Select(TextOf));
    }

    /// <summary>Alles wat je hier kan invullen, als één tekst.</summary>
    private string Filled()
    {
        var parts = new List<string>();
        void Walk(DependencyObject parent)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            {
                if (child is System.Windows.Controls.Primitives.ToggleButton toggle) parts.Add($"{toggle.IsChecked}");
                else if (child is TextBox box) parts.Add(box.Text);
                else if (child is ComboBox combo) { parts.Add($"{combo.SelectedIndex}"); continue; }
                Walk(child);
            }
        }
        Walk(Sections); // Niet het zoekvak: zoeken is geen wijziging.
        return string.Join('\n', parts);
    }

    /// <returns>false als je toch hier wil blijven, of als wat je invulde niet klopt.</returns>
    private bool Leave()
    {
        if (Filled() == _filled) return true;
        switch (MessageBox.Show(this, "You changed settings that are not saved yet. Save them first?", "Settings", MessageBoxButton.YesNoCancel, MessageBoxImage.Question))
        {
            case MessageBoxResult.Yes: return Save();
            case MessageBoxResult.No: return _leaving = true;
            default: return false;
        }
    }

    private void LogClear_Click(object sender, RoutedEventArgs e) => MessageText.Text = $"{Log.Clear()} log files erased. What is already in the Windows Event Viewer stays there.";

    private void Try(Action open)
    {
        try { open(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException) { MessageText.Text = $"Could not open: {ex.Message}"; }
    }

    private void Container_Changed(object sender, RoutedEventArgs e)
    {
        if (DownloadRow is null) return; // Nog aan het opbouwen.
        DownloadLabel.Visibility = DownloadRow.Visibility = ContainerBox.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
    }

    private string DnsChoice => DnsBox.SelectedIndex <= 0 ? "" : DnsBox.SelectedIndex == DnsBox.Items.Count - 1 ? DnsAddressBox.Text.Trim() : SecureDns.Known[DnsBox.SelectedIndex - 1].Id;

    private void Dns_Changed(object sender, SelectionChangedEventArgs e)
    {
        bool own = DnsBox.SelectedIndex == DnsBox.Items.Count - 1 && DnsBox.SelectedIndex > 0;
        DnsAddressBox.Visibility = own ? Visibility.Visible : Visibility.Collapsed;
        DnsNote.Text = DnsBox.SelectedIndex <= 0 ? "Your internet provider can see every name you look up. With the VPN on, the VPN does this."
            : "Your provider no longer sees the names you look up, but the service you choose does, and your provider still sees which servers you connect to. "
              + "If the service does not answer, sites do not open; FreeW3 never falls back by itself. Names on your home network stay with Windows. Torrents partly keep using Windows.";
    }

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog();
        if (dialog.ShowDialog(this) == true) DownloadBox.Text = dialog.FolderName;
    }

    private void Save_Click(object sender, RoutedEventArgs e) { if (Save()) DialogResult = true; }

    /// <summary>Bewaard: het hoofdvenster moet de wijzigingen nog toepassen.</summary>
    public bool Saved { get; private set; }

    private bool Save()
    {
        var options = new EdgeOptions
        {
            ColorScheme = SchemeBox.SelectedIndex, Language = LanguageBox.Text.Trim(),
            DownloadFolder = DownloadBox.Text.Trim(), UserAgent = AgentBox.Text.Trim()
        };
        foreach (var (property, _) in Switches) typeof(EdgeOptions).GetProperty(property)!.SetValue(options, _boxes[property].IsChecked == true);
        var home = HomeBox.Text.Trim().Length == 0 ? StartPage.Url : SearchEngines.AsAddress(HomeBox.Text) is { } address && Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? new Uri(SearchEngines.AsAddress(HomeBox.Text)!).AbsoluteUri : null;
        int zoom = 100;
        var problem = home is null ? "The home page address is not valid. Use for example www.example.com." : !int.TryParse(ZoomBox.Text.Trim().TrimEnd('%'), out zoom) || zoom is < 25 or > 500 ? "The zoom must be between 25 and 500."
            : options.Language.Length > 0 && !EdgeOptions.IsLanguage(options.Language) ? "The language is not valid. Use for example en, en-GB or nl-BE."
            : options.DownloadFolder.Length > 0 && !Directory.Exists(options.DownloadFolder) ? "The download folder does not exist."
            : options.UserAgent.Any(c => c is < ' ' or > '~') ? "The User-Agent contains characters that are not allowed." : null;
        int idle = 0;
        problem ??= !int.TryParse(IdleBox.Text.Trim(), out idle) || idle is < 0 or > 1440 ? "The number of minutes until locking must be between 0 and 1440." : null;
        int sleep = 0;
        problem ??= !int.TryParse(SleepBox.Text.Trim(), out sleep) || sleep is < 0 or > 1440 ? "The number of minutes until a tab sleeps must be between 0 and 1440." : null;
        problem ??= DnsBox.SelectedIndex > 0 && DnsChoice.Length == 0 ? "Fill in the address of your own encrypted DNS, or choose another one." : SecureDns.Check(DnsChoice);
        if (problem is not null) { MessageText.Text = problem; return false; }
        _settings.SecureDns = DnsChoice;
        options.Zoom = zoom;
        _settings.HomePage = home!;
        _settings.Edge = options;
        _settings.BlockThirdPartyCookies = ThirdPartyBox.IsChecked == true;
        (_settings.FingerprintShield, _settings.PrivacySignals) = (ShieldBox.IsChecked == true, SignalsBox.IsChecked == true);
        _settings.IctBasics = BasicsBox.IsChecked == true;
        _settings.RestoreTabs = RestoreBox.IsChecked == true;
        _settings.SleepAfterMinutes = sleep;
        _settings.Logging = LogBox.IsChecked == true;
        (_settings.Container, _settings.WindowsApps, _settings.LockOnUsbRemoval, _settings.LockAfterMinutes) = (ContainerBox.IsChecked == true, WindowsAppsBox.IsChecked == true, UsbLockBox.IsChecked == true, idle);
        _settings.Theme = BrowserSettings.Themes[ThemeBox.SelectedIndex];
        _settings.SearchSuggestions = SuggestBox.IsChecked == true;
        _settings.Save();
        return Saved = true;
    }
}

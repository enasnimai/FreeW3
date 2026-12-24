using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

public partial class SettingsWindow : Window
{

    private static readonly (string Property, string Text)[] Switches =
    [
        (nameof(EdgeOptions.Scripts), "JavaScript toestaan"),
        (nameof(EdgeOptions.SmartScreen), "SmartScreen: waarschuwen voor gevaarlijke sites en downloads"),
        (nameof(EdgeOptions.SavePasswords), "Wachtwoorden bewaren (werkt niet in de privémodus)"),
        (nameof(EdgeOptions.Passkeys), "Wachtwoordsleutels van Windows aanbieden (Windows Hello, beveiligingssleutels)"),
        (nameof(EdgeOptions.Autofill), "Adressen en formulieren automatisch invullen"),
        (nameof(EdgeOptions.Dialogs), "Meldingsvensters van sites tonen (alert, confirm)"),
        (nameof(EdgeOptions.ErrorPages), "Eigen foutpagina's van Edge tonen"),
        (nameof(EdgeOptions.ContextMenus), "Rechtsklikmenu"),
        (nameof(EdgeOptions.Shortcuts), "Sneltoetsen zoals Ctrl+F, Ctrl+P en F5"),
        (nameof(EdgeOptions.DevTools), "Ontwikkelhulpmiddelen (F12)"),
        (nameof(EdgeOptions.StatusBar), "Adres van een link tonen als je erop wijst"),
        (nameof(EdgeOptions.ZoomControl), "Zoomen met Ctrl en het muiswiel"),
        (nameof(EdgeOptions.PinchZoom), "Zoomen met twee vingers"),
        (nameof(EdgeOptions.Swipe), "Vegen om vorige of volgende pagina te openen")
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
        BasicsBox.IsChecked = settings.IctBasics;
        BackupText.Text = "Alles in één versleuteld bestand, ook om naar een andere pc te verhuizen. " + (settings.LastBackup == default ? "Je maakte nog geen back-up. Gaat deze pc stuk, dan ben je je bestanden in FreeW3 kwijt." : $"Laatste back-up: {settings.LastBackup:dd/MM/yyyy HH:mm}.");
        LogBox.IsChecked = settings.Logging;
        ContainerBox.IsChecked = settings.Container;
        WindowsAppsBox.IsChecked = settings.WindowsApps;
        UsbLockBox.IsChecked = settings.LockOnUsbRemoval;
        IdleBox.Text = settings.LockAfterMinutes.ToString();
        bool locked = Secrets.Vault is not null;
        LockText.Text = locked ? $"FreeW3 is beveiligd met {LockName(Secrets.Vault!.Slot.Lock)}. {DeviceKey.TextOf(Secrets.Vault.Slot.Device)} Wat FreeW3 bewaart, is versleuteld; cookies en aanmeldingen vanaf het moment dat je sluit."
            : "Er staat geen slot op. Kies een wachtwoord, een USB-sleutel of een pin; dan wordt alles versleuteld. Vergeet je het en ben je ook de herstelcode kwijt, dan zijn je gegevens weg: er is geen achterdeur.";
        LockSetButton.Content = locked ? "Ander slot kiezen" : "Slot instellen";
        LockRemoveButton.Visibility = LockOptions.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
        LogFolderButton.Visibility = EventsButton.Visibility = locked ? Visibility.Collapsed : Visibility.Visible;
        ThemeBox.SelectedIndex = Math.Max(0, Array.IndexOf(BrowserSettings.Themes, settings.Theme));
        foreach (var button in (Button[])[ImportButton, ImportChromeButton])
            if (EdgeImport.FindProfile(EdgeImport.UserData((string)button.Tag)) is null) (button.IsEnabled, button.Content) = (false, $"Geen {button.Tag}-profiel gevonden");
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
        MessageText.Text = $"{added.Count} favorieten toegevoegd uit {((Button)sender).Tag}. Controleer de andere instellingen en klik op Opslaan.";
    }

    /// <summary>Een pagina die het hoofdvenster na het sluiten opent.</summary>
    public string? Page { get; private set; }
    private void About_Click(object sender, RoutedEventArgs e) { Page = StartPage.About; Close(); }
    /// <summary>Wat het hoofdvenster na het sluiten doet: "slot", "slotaf" of "log".</summary>
    public string After { get; private set; } = "";
    private void LockSet_Click(object sender, RoutedEventArgs e) { After = "slot"; Close(); }
    private void LockRemove_Click(object sender, RoutedEventArgs e) { After = "slotaf"; Close(); }
    private void Backup_Click(object sender, RoutedEventArgs e) { After = "backup"; Close(); }
    private void Restore_Click(object sender, RoutedEventArgs e) { After = "herstel"; Close(); }
    private void Config_Click(object sender, RoutedEventArgs e) { After = "config"; Close(); }
    private void LogView_Click(object sender, RoutedEventArgs e) { After = "log"; Close(); }

    private static string LockName(LockKind kind) => kind switch
    {
        LockKind.Password => "een wachtwoord", LockKind.Pin => "een pin (niet veilig; stap over op een sterk wachtwoord of een USB-sleutel)", LockKind.Usb => "een USB-sleutel",
        LockKind.Usb | LockKind.Password => "een USB-sleutel en een wachtwoord", _ => "een USB-sleutel en een pin"
    };

    private void WindowsApps_Click(object sender, RoutedEventArgs e)
    {
        if (WindowsAppsBox.IsChecked == true && MessageBox.Show(this, MainWindow.OutsideRisk + "\n\nProgramma's en scripts blijven uitgesloten. Toch aanzetten?", "Risico", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            WindowsAppsBox.IsChecked = false;
    }

    public bool Components { get; private set; }
    private void Components_Click(object sender, RoutedEventArgs e) { Components = true; Close(); }
    public bool Erase { get; private set; }
    private void Erase_Click(object sender, RoutedEventArgs e) { Erase = true; Close(); }
    private void Basics_Click(object sender, RoutedEventArgs e) { Page = StartPage.Basics; Close(); }

    private void Default_Click(object sender, RoutedEventArgs e) => Try(MainWindow.ChooseDefaultBrowser);
    private void LogFolder_Click(object sender, RoutedEventArgs e) => Try(MainWindow.OpenLogFolder);
    private void Events_Click(object sender, RoutedEventArgs e) => Try(MainWindow.OpenEventViewer);
    private void LogClear_Click(object sender, RoutedEventArgs e) => MessageText.Text = $"{Log.Clear()} logbestanden gewist. Wat al in de Logboeken van Windows staat, blijft daar.";

    private void Try(Action open)
    {
        try { open(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException) { MessageText.Text = $"Openen lukte niet: {ex.Message}"; }
    }

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog();
        if (dialog.ShowDialog(this) == true) DownloadBox.Text = dialog.FolderName;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var options = new EdgeOptions
        {
            ColorScheme = SchemeBox.SelectedIndex, Language = LanguageBox.Text.Trim(),
            DownloadFolder = DownloadBox.Text.Trim(), UserAgent = AgentBox.Text.Trim()
        };
        foreach (var (property, _) in Switches) typeof(EdgeOptions).GetProperty(property)!.SetValue(options, _boxes[property].IsChecked == true);
        var home = HomeBox.Text.Trim().Length == 0 ? StartPage.Url : SearchEngines.AsAddress(HomeBox.Text) is { } address && Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? new Uri(SearchEngines.AsAddress(HomeBox.Text)!).AbsoluteUri : null;
        int zoom = 100;
        var problem = home is null ? "Het adres van de startpagina klopt niet. Gebruik bijvoorbeeld www.voorbeeld.be." : !int.TryParse(ZoomBox.Text.Trim().TrimEnd('%'), out zoom) || zoom is < 25 or > 500 ? "De zoom moet tussen 25 en 500 liggen."
            : options.Language.Length > 0 && !EdgeOptions.IsLanguage(options.Language) ? "De taal klopt niet. Gebruik bijvoorbeeld nl, nl-BE of en-US."
            : options.DownloadFolder.Length > 0 && !Directory.Exists(options.DownloadFolder) ? "De downloadmap bestaat niet."
            : options.UserAgent.Any(c => c is < ' ' or > '~') ? "De User-Agent bevat tekens die niet mogen." : null;
        int idle = 0;
        problem ??= !int.TryParse(IdleBox.Text.Trim(), out idle) || idle is < 0 or > 1440 ? "Het aantal minuten tot het slot moet tussen 0 en 1440 liggen." : null;
        if (problem is not null) { MessageText.Text = problem; return; }
        options.Zoom = zoom;
        _settings.HomePage = home!;
        _settings.Edge = options;
        _settings.BlockThirdPartyCookies = ThirdPartyBox.IsChecked == true;
        _settings.IctBasics = BasicsBox.IsChecked == true;
        _settings.Logging = LogBox.IsChecked == true;
        (_settings.Container, _settings.WindowsApps, _settings.LockOnUsbRemoval, _settings.LockAfterMinutes) = (ContainerBox.IsChecked == true, WindowsAppsBox.IsChecked == true, UsbLockBox.IsChecked == true, idle);
        _settings.Theme = BrowserSettings.Themes[ThemeBox.SelectedIndex];
        _settings.SearchSuggestions = SuggestBox.IsChecked == true;
        _settings.Save();
        DialogResult = true;
    }
}

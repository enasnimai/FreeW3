using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace TransparentBrowser;

/// <summary>Een slot kiezen of vervangen. Pas na de laatste stap verandert er iets; de oude sleutel vervalt op datzelfde moment.</summary>
public partial class SlotWindow : Window
{
    private readonly string _file;
    private readonly Vault? _vault;
    private readonly string _code = Vault.NewCode(), _usbId = UsbKeys.NewId();
    private readonly byte[] _usbKey = UsbKeys.New();
    private (DeviceKind Kind, byte[]? Data, byte[]? Key) _device;
    private VaultSlot? _slot;
    private bool _finished;

    public Vault? Result { get; private set; }

    /// <param name="vault">De open kluis als er al een slot is.</param>
    /// <param name="must">Na een herstelcode: je kunt er niet omheen.</param>
    public SlotWindow(string file, Vault? vault, bool must)
    {
        (_file, _vault) = (file, vault);
        InitializeComponent();
        IntroText.Text = must ? "Je opende FreeW3 met de herstelcode. Kies nu een nieuwe sleutel. De oude sleutel, je oude USB-sticks en de oude herstelcode vervallen."
            : vault is null ? "Kies hoe je FreeW3 opent. Geschiedenis, bestanden, favorieten, instellingen en logs worden dan versleuteld (AES-256). Cookies en aanmeldingen worden versleuteld zodra je FreeW3 sluit."
            : "Kies een nieuwe sleutel. De oude, je USB-sticks en de oude herstelcode vervallen.";
        CancelButton.Visibility = must ? Visibility.Collapsed : Visibility.Visible;
        Closing += (_, e) => { if (must && !_finished) { e.Cancel = true; MessageText.Text = "Maak eerst een nieuwe sleutel. Tot dan blijft je oude herstelcode geldig."; } };
        Closed += (_, _) => { if (!_finished) DeviceKey.Forget(_device.Data); };
        Loaded += async (_, _) =>
        {
            NextButton.IsEnabled = false;
            DeviceText.Text = "TPM-chip zoeken…";
            _device = await Task.Run(DeviceKey.Create);
            DeviceText.Text = DeviceKey.TextOf(_device.Kind);
            NextButton.IsEnabled = true;
        };
        FillSticks();
        ShowKind();
    }

    private LockKind Kind => PasswordKind.IsChecked == true ? LockKind.Password : UsbPasswordKind.IsChecked == true ? LockKind.Usb | LockKind.Password
        : UsbKind.IsChecked == true ? LockKind.Usb : UsbPinKind.IsChecked == true ? LockKind.Usb | LockKind.Pin : LockKind.Pin;

    private void Kind_Checked(object sender, RoutedEventArgs e) { if (DeviceText is not null) ShowKind(); }

    private void ShowKind()
    {
        bool pin = Kind.HasFlag(LockKind.Pin), typed = pin || Kind.HasFlag(LockKind.Password), usb = Kind.HasFlag(LockKind.Usb);
        UsbPanel.Visibility = usb ? Visibility.Visible : Visibility.Collapsed;
        SecretPanel.Visibility = typed ? Visibility.Visible : Visibility.Collapsed;
        SecretLabel.Text = pin ? "Pin, 4 tot 12 cijfers" : $"Wachtwoord, minstens {Strength.MinimumPassword} tekens";
        KindText.Text = Kind switch
        {
            LockKind.Password => "Vier willekeurige woorden zijn sterk en goed te onthouden.",
            LockKind.Usb => "Wie je stick vindt en aan deze pc kan, komt erin. FreeW3 zet één klein bestand op de stick; de rest blijft ongemoeid.",
            LockKind.Pin => "Een pin is snel te raden. FreeW3 herinnert je er bij elke start aan om over te stappen.",
            _ => "Een gevonden stick is op zich niet genoeg. FreeW3 zet één klein bestand op de stick; de rest blijft ongemoeid."
        };
        Secret_Changed(this, new RoutedEventArgs());
        MessageText.Text = "";
    }

    private void Secret_Changed(object sender, RoutedEventArgs e)
    {
        bool pin = Kind.HasFlag(LockKind.Pin);
        var (level, text) = Strength.Of(FirstBox.Password);
        StrengthText.Text = FirstBox.Password.Length == 0 ? "" : pin ? "Sterkte: een pin is altijd zwak." : $"Sterkte: {text}";
        StrengthText.Foreground = pin || level == 0 ? Brushes.IndianRed : level == 1 ? Brushes.Orange : Brushes.MediumSeaGreen;
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => FillSticks();

    private void FillSticks()
    {
        StickBox.ItemsSource = UsbKeys.Sticks();
        StickBox.SelectedItem = StickBox.Items.Cast<UsbKeys.Stick>().FirstOrDefault(s => !s.Fixed); // Een vaste schijf kies je bewust zelf.
    }

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        MessageText.Text = "";
        if (_slot is null) { Prepare(); return; }
        // Laatste stap: nu pas verandert de kluis.
        NextButton.IsEnabled = CancelButton.IsEnabled = false;
        var input = new VaultInput(FirstBox.Password, _usbKey, _device.Key);
        try
        {
            var old = _vault?.Slot.DeviceData;
            Result = await Task.Run(() =>
            {
                if (_vault is null) return Vault.Create(_file, _slot, input, _code);
                _vault.Rekey(_slot, input, _code);
                return _vault;
            });
            DeviceKey.Forget(old);
            _finished = true;
            DialogResult = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { MessageText.Text = $"Dat lukte niet: {ex.Message}. Je oude sleutel werkt nog."; NextButton.IsEnabled = CancelButton.IsEnabled = true; }
    }

    private void Prepare()
    {
        var kind = Kind;
        if (Strength.Problem(kind, FirstBox.Password) is { } problem) { MessageText.Text = problem; return; }
        if ((kind & (LockKind.Password | LockKind.Pin)) != 0 && FirstBox.Password != SecondBox.Password) { MessageText.Text = "De twee velden zijn niet gelijk."; return; }
        if (kind.HasFlag(LockKind.Usb))
        {
            if (StickBox.SelectedItem is not UsbKeys.Stick stick) { MessageText.Text = "Steek een USB-stick in en klik op Vernieuwen."; return; }
            try { UsbKeys.Put(stick, _usbId, _usbKey); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { MessageText.Text = $"De stick is niet te beschrijven: {ex.Message}"; return; }
        }
        _slot = new VaultSlot { Lock = kind, Device = _device.Kind, DeviceData = _device.Data, UsbId = kind.HasFlag(LockKind.Usb) ? _usbId : "" };
        CodeText.Text = _code;
        ChoosePanel.Visibility = Visibility.Collapsed;
        CodePanel.Visibility = Visibility.Visible;
        StickButton.Visibility = kind.HasFlag(LockKind.Usb) ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Content = "Slot erop";
        NextButton.IsEnabled = false;
    }

    private void Kept_Changed(object sender, RoutedEventArgs e) => NextButton.IsEnabled = KeptBox.IsChecked == true;

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true) return;
        var page = new FlowDocument(new Paragraph(new Run($"Herstelcode van FreeW3, {DateTime.Now:dd/MM/yyyy}\n\n{_code}\n\nBewaar dit blad op een veilige plaats. De code werkt één keer.")) { FontFamily = new FontFamily("Consolas"), FontSize = 18 })
            { PagePadding = new Thickness(70), PageWidth = dialog.PrintableAreaWidth, PageHeight = dialog.PrintableAreaHeight, ColumnWidth = double.PositiveInfinity };
        try { dialog.PrintDocument(((IDocumentPaginatorSource)page).DocumentPaginator, "FreeW3"); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { MessageText.Text = $"Afdrukken lukte niet: {ex.Message}"; }
    }

    private void Spare_Click(object sender, RoutedEventArgs e)
    {
        var free = UsbKeys.Sticks().Where(s => !File.Exists(Path.Combine(s.Root, $"FreeW3-sleutel-{_usbId}.key"))).ToList();
        if (free.Count == 0) { MessageText.Text = "Steek een tweede USB-stick in en klik nog eens."; return; }
        try { UsbKeys.Put(free[0], _usbId, _usbKey); MessageText.Text = $"De sleutel staat nu ook op {free[0]}."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { MessageText.Text = $"De stick is niet te beschrijven: {ex.Message}"; }
    }
}

using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace TransparentBrowser;

/// <summary>Het zwarte slotscherm, bij het starten en als FreeW3 op slot gaat.</summary>
public partial class LockWindow : Window
{
    private readonly string _file;
    private readonly VaultSlot _slot;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _code, _busy, _done;
    private int _wrong;

    public Vault? Result { get; private set; }

    /// <summary>Met de herstelcode geopend: er moet meteen een nieuwe sleutel komen.</summary>
    public bool ByCode { get; private set; }
    public bool WantsSwitch => SwitchBox.IsChecked == true;

    public LockWindow(string file, bool running)
    {
        InitializeComponent();
        _file = file;
        _slot = Vault.ReadHeader(file).Slots.First(s => s.Kind == "gewoon");
        CodeButton.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
        if (running) (WindowState, Topmost) = (WindowState.Maximized, true);
        ShowMode();
        _timer.Tick += (_, _) => WatchUsb();
        _timer.Start();
        Closed += (_, _) => _timer.Stop();
        Loaded += (_, _) => { Activate(); Input(); WatchUsb(); };
    }

    private bool Typed => _slot.Lock.HasFlag(LockKind.Password) || _slot.Lock.HasFlag(LockKind.Pin);
    private bool NeedsUsb => _slot.Lock.HasFlag(LockKind.Usb);
    private void Input() { if (_code) CodeBox.Focus(); else if (Typed) SecretBox.Focus(); }

    private void ShowMode()
    {
        PromptText.Text = _code ? "Typ je herstelcode. Daarna maak je meteen een nieuwe sleutel en krijg je een nieuwe code; deze code werkt dan niet meer."
            : _slot.Lock.HasFlag(LockKind.Pin) ? NeedsUsb ? "Steek je USB-sleutel in en typ je pin." : "Typ je pin."
            : _slot.Lock.HasFlag(LockKind.Password) ? NeedsUsb ? "Steek je USB-sleutel in en typ je wachtwoord." : "Typ je wachtwoord." : "Steek je USB-sleutel in.";
        SecretBox.Visibility = !_code && Typed ? Visibility.Visible : Visibility.Collapsed;
        CodeBox.Visibility = _code ? Visibility.Visible : Visibility.Collapsed;
        UsbText.Visibility = !_code && NeedsUsb ? Visibility.Visible : Visibility.Collapsed;
        PinWarning.Visibility = !_code && _slot.Lock == LockKind.Pin ? Visibility.Visible : Visibility.Collapsed;
        CodeButton.Content = _code ? "Terug" : "Herstelcode gebruiken";
        MessageText.Text = "";
    }

    private void WatchUsb()
    {
        if (!NeedsUsb || _code || _busy) return;
        bool there = UsbKeys.Find(_slot.UsbId).Key is not null;
        UsbText.Text = there ? "USB-sleutel gevonden." : "Nog geen USB-sleutel gevonden.";
        if (there && !Typed && _wrong == 0) Try();
    }

    private void Code_Click(object sender, RoutedEventArgs e) { _code = !_code; ShowMode(); Input(); }
    private void Open_Click(object sender, RoutedEventArgs e) => Try();
    private void Window_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter && !OpenButton.IsFocused) Try(); }

    private async void Try()
    {
        if (_busy || _done) return;
        _busy = true;
        OpenButton.IsEnabled = false;
        MessageText.Text = "";
        string secret = SecretBox.Password, code = CodeBox.Text;
        bool byCode = _code;
        try
        {
            if (_wrong >= 3) await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, 2 * (_wrong - 2)))); // Raden aan het toetsenbord wordt steeds trager.
            var (vault, problem) = await Task.Run(() =>
            {
                if (byCode) return (Vault.OpenWithCode(_file, code), "Deze herstelcode klopt niet.");
                var usb = NeedsUsb ? UsbKeys.Find(_slot.UsbId).Key : null;
                if (NeedsUsb && usb is null) return (null, "De USB-sleutel zit niet in deze pc.");
                var device = _slot.Device == DeviceKind.None ? null : DeviceKey.Read(_slot.Device, _slot.DeviceData);
                if (_slot.Device != DeviceKind.None && device is null) return (null, "Deze pc herkent zijn eigen sleutel niet meer, bijvoorbeeld na een nieuw moederbord of een herinstallatie van Windows. Gebruik je herstelcode.");
                return (Vault.Open(_file, new VaultInput(secret, usb, device)), _slot.Lock.HasFlag(LockKind.Pin) ? "Deze pin klopt niet." : _slot.Lock.HasFlag(LockKind.Password) ? "Dit wachtwoord klopt niet." : "Deze USB-sleutel past niet. Gebruik je herstelcode.");
            });
            if (vault is null) { _wrong++; MessageText.Text = problem; SecretBox.Clear(); return; }
            (Result, ByCode, _done) = (vault, byCode, true);
            Close();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException) { MessageText.Text = $"De kluis is niet te lezen: {ex.Message}"; }
        finally { _busy = false; OpenButton.IsEnabled = true; Input(); }
    }
}

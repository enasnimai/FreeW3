using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Threading;

namespace TransparentBrowser;

// Slot en versleuteling.
public partial class MainWindow
{
    internal static string VaultFile => Path.Combine(DataFolder, "kluis.json");
    private readonly DispatcherTimer _lockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _locked;
    private string _usbPath = "";

    private bool UsbLock => Secrets.Vault?.Slot.Lock.HasFlag(LockKind.Usb) == true;

    private void StartLock()
    {
        Log.Seal = Secrets.Vault is null ? null : line => Convert.ToBase64String(Secrets.Vault.Protect(System.Text.Encoding.UTF8.GetBytes(line)));
        LockButton.Visibility = Secrets.Vault is null ? Visibility.Collapsed : Visibility.Visible;
        _lockTimer.Tick -= WatchLock;
        if (Secrets.Vault is null) { _lockTimer.Stop(); return; }
        _lockTimer.Tick += WatchLock;
        _usbPath = UsbLock ? UsbKeys.Find(Secrets.Vault.Slot.UsbId).Path : "";
        _lockTimer.Start();
    }

    private void WatchLock(object? sender, EventArgs e)
    {
        if (_locked || _leaving || Secrets.Vault is null) return;
        if (UsbLock && _settings.LockOnUsbRemoval && _usbPath.Length > 0 && !File.Exists(_usbPath)) { LockNow(); return; }
        if (_settings.LockAfterMinutes > 0 && IdleTime() > TimeSpan.FromMinutes(_settings.LockAfterMinutes)) LockNow();
    }

    private void Lock_Click(object sender, RoutedEventArgs e) => LockNow();

    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);

    /// <summary>Alles uit beeld en stil. De pagina's blijven geladen; pas bij het sluiten gaat ook het profiel versleuteld naar schijf.</summary>
    private void LockNow()
    {
        if (InVpnWindow) { _ = TellAsync(new("lock")); return; } // Het slot is van het hoofdvenster, en dat verbergt ook dit venster.
        if (_locked || Secrets.Vault is null) return;
        TellVpnWindows("lock");
        var show = HideAll();
        bool closing = false;
        try
        {
            while (true)
            {
                var screen = new LockWindow(VaultFile, running: true, Secrets.Vault.Slot);
                screen.ShowDialog();
                if (screen.Result is not null) { if (screen.WantsSwitch) Dispatcher.InvokeAsync(ChangeLock); break; }
                // Weggeklikt zonder te openen: FreeW3 sluiten mag wel.
                var lost = AllTabs.Any(t => t.Unsaved && !t.IsClosed) || _active.Count > 0 || _vpnWindows.Count > 0 ? "\n\nThere are unsaved changes or running downloads. You will lose them." : "";
                if (MessageBox.Show("FreeW3 stays locked. Do you want to close FreeW3 completely?" + lost, "FreeW3 is locked", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) continue;
                closing = true;
                break;
            }
        }
        finally
        {
            // Bij het sluiten blijft alles op slot en uit beeld: er valt dan ook niets meer te vragen of te annuleren.
            if (closing) Dispatcher.InvokeAsync(Close);
            else
            {
                _usbPath = UsbLock ? UsbKeys.Find(Secrets.Vault!.Slot.UsbId).Path : "";
                show();
                TellVpnWindows("unlock");
            }
        }
        if (closing) return;
        _ = SignedInAsync();
        foreach (var url in _waiting.ToList()) { _waiting.Remove(url); _ = OpenTabAsync(url); }
    }

    private List<IntPtr> _hiddenDialogs = [];

    /// <summary>Een melding die pas opengaat als alles al verborgen is, komt ook niet in beeld.</summary>
    public void HideLate(Window window)
    {
        if (!InVpnWindow || !_locked || window == this) return;
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        _hiddenDialogs.Add(handle);
        ShowWindow(handle, 0);
    }

    /// <summary>Alles uit beeld en stil.</summary>
    /// <returns>Haalt alles terug.</returns>
    private Action HideAll()
    {
        _locked = true;
        LeaveAllFull();
        SaveHistory();
        var windows = Application.Current.Windows.Cast<Window>().Where(w => w.IsVisible).ToList();
        var quiet = Cores.Where(c => !c.IsMuted).ToList();
        foreach (var core in quiet) core.IsMuted = true;
        // Een open vraag of dialoogvenster zou door Hide() stoppen met wachten op een antwoord. Buiten WPF om verborgen, gaat het na het openen gewoon verder.
        var dialogs = _hiddenDialogs = windows.Where(w => w is not (MainWindow or TabWindow) && w != _trafficWindow).Select(w => new System.Windows.Interop.WindowInteropHelper(w).Handle).Where(h => h != IntPtr.Zero).ToList();
        windows.RemoveAll(w => dialogs.Contains(new System.Windows.Interop.WindowInteropHelper(w).Handle));
        foreach (var dialog in dialogs) ShowWindow(dialog, 0);
        foreach (var window in windows) window.Hide();
        return () =>
        {
            foreach (var window in windows) window.Show();
            foreach (var dialog in dialogs) ShowWindow(dialog, 5);
            foreach (var core in quiet) try { core.IsMuted = false; } catch (Exception ex) when (ex is InvalidOperationException or COMException) { }
            _locked = false;
            _hiddenDialogs = [];
            if (dialogs.Count > 0) SetForegroundWindow(dialogs[^1]); else if (!InVpnWindow) Activate();
        };
    }

    /// <summary>Een slot zetten of vervangen.</summary>
    private void ChangeLock()
    {
        var window = new SlotWindow(VaultFile, Secrets.Vault, must: false) { Owner = this };
        if (window.ShowDialog() != true) return;
        ApplyVault(window.Result!);
        StatusText.Text = "The lock is on. From now on everything FreeW3 stores is encrypted.";
    }

    public void AskNewLock() => Dispatcher.InvokeAsync(ChangeLock, DispatcherPriority.ApplicationIdle);

    private void ApplyVault(Vault vault)
    {
        Secrets.Vault = vault;
        (_cloud, _ai) = (null, null);
        try
        {
            _history.Save();
            _settings.Save();
            Secrets.Convert(DataFolder);
            Log.Clear(); // Leesbare logs van vroeger.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { MessageBox.Show(this, $"Not everything has been encrypted yet: {ex.Message}\n\nFreeW3 will try again at the next start.", "Lock", MessageBoxButton.OK, MessageBoxImage.Warning); }
        StartLock();
    }

    private void RemoveLock()
    {
        if (MessageBox.Show(this, "Remove the lock? History, settings and sign-ins will then be on this PC without your password again."
            + (Passwords is { Logins.Count: > 0 } book ? $"\n\nThat also goes for the {book.Logins.Count} saved passwords: any program running under your Windows account can then read them." : "") + (Cloud.Links.Count > 0 ? "\n\nYour connections are disconnected. Your backups stay where they are." : "") + (Ai.Links.Count > 0 ? "\n\nYour AI connections and their keys are erased." : ""), "Remove lock", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            Cloud.Links.Clear();
            Cloud.Save(); // Koppelingen bestaan alleen achter een slot.
            _cloud = null;
            foreach (var link in Ai.Links.ToList()) { AiChoice.Forget(_settings, link.Id); Ai.Links.Remove(link); }
            Ai.Save();
            _ai = null;
            _settings.Save();
            AiChanged();
            Secrets.Convert(DataFolder, open: true);
            var device = Secrets.Vault!.Slot.DeviceData;
            Vault.Delete(VaultFile); // Mislukt dit, dan blijft het slot met zijn sleutel gewoon werken.
            Secrets.Vault = null;
            DeviceKey.Forget(device);
            Log.Clear();
            StatusText.Text = "The lock has been removed.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { StatusText.Text = $"Could not remove the lock: {ex.Message}"; }
        StartLock();
    }

    /// <summary>Bij het sluiten: de motor stoppen en het profiel versleutelen.</summary>
    private async Task SealAsync()
    {
        if (Secrets.Vault is null) return;
        StatusText.Text = "Encrypting…";
        try
        {
            try { await StopBrowserAsync(); } catch (TimeoutException) { }
            CloseRoute();
            await Task.Run(() => Secrets.SealAsync(DataFolder));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or InvalidOperationException or COMException)
        {
            Log.Error(Log.Problem, $"The profile is not encrypted: {ex.Message}");
            MessageBox.Show(this, $"Cookies and sign-ins could not be encrypted: {ex.Message}\n\nStart FreeW3 again and then close it once more.", "FreeW3", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static TimeSpan IdleTime()
    {
        var info = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
        return GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.Time)) : TimeSpan.Zero;
    }

    [StructLayout(LayoutKind.Sequential)] private struct LastInput { public uint Size, Time; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput info);
}

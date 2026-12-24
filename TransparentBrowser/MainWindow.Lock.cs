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

    /// <summary>Alles uit beeld en stil. De pagina's blijven geladen; pas bij het sluiten gaat ook het profiel versleuteld naar schijf.</summary>
    private void LockNow()
    {
        if (_locked || Secrets.Vault is null) return;
        _locked = true;
        SaveHistory();
        var windows = Application.Current.Windows.Cast<Window>().Where(w => w.IsVisible).ToList();
        var quiet = Cores.Where(c => !c.IsMuted).ToList();
        foreach (var core in quiet) core.IsMuted = true;
        foreach (var window in windows) window.Hide();
        try
        {
            while (true)
            {
                var screen = new LockWindow(VaultFile, running: true);
                screen.ShowDialog();
                if (screen.Result is not null) { if (screen.WantsSwitch) Dispatcher.InvokeAsync(ChangeLock); break; }
                // Weggeklikt zonder te openen: FreeW3 sluiten mag wel.
                if (MessageBox.Show("FreeW3 blijft op slot. Wil je FreeW3 helemaal sluiten?", "FreeW3 is op slot", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) continue;
                Dispatcher.InvokeAsync(Close);
                break;
            }
        }
        finally
        {
            foreach (var window in windows) window.Show();
            foreach (var core in quiet) try { core.IsMuted = false; } catch (Exception ex) when (ex is InvalidOperationException or COMException) { }
            _usbPath = UsbLock ? UsbKeys.Find(Secrets.Vault!.Slot.UsbId).Path : "";
            _locked = false;
            Activate();
        }
        foreach (var url in _waiting.ToList()) { _waiting.Remove(url); _ = OpenTabAsync(url); }
    }

    /// <summary>Een slot zetten of vervangen.</summary>
    private void ChangeLock()
    {
        var window = new SlotWindow(VaultFile, Secrets.Vault, must: false) { Owner = this };
        if (window.ShowDialog() != true) return;
        ApplyVault(window.Result!);
        StatusText.Text = "Het slot staat erop. Vanaf nu wordt alles wat FreeW3 bewaart, versleuteld.";
    }

    public void AskNewLock() => Dispatcher.InvokeAsync(ChangeLock, DispatcherPriority.ApplicationIdle);

    private void ApplyVault(Vault vault)
    {
        Secrets.Vault = vault;
        try
        {
            _history.Save();
            _settings.Save();
            Secrets.Convert(DataFolder);
            Log.Clear(); // Leesbare logs van vroeger.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { MessageBox.Show(this, $"Niet alles is al versleuteld: {ex.Message}\n\nFreeW3 probeert het bij de volgende start opnieuw.", "Slot", MessageBoxButton.OK, MessageBoxImage.Warning); }
        StartLock();
    }

    private void RemoveLock()
    {
        if (MessageBox.Show(this, "Het slot eraf halen? Geschiedenis, instellingen en aanmeldingen staan dan weer zonder jouw wachtwoord op deze pc.", "Slot eraf", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            Secrets.Convert(DataFolder, open: true);
            DeviceKey.Forget(Secrets.Vault!.Slot.DeviceData);
            Secrets.Vault = null;
            File.Delete(VaultFile);
            Log.Clear();
            StatusText.Text = "Het slot is eraf.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { StatusText.Text = $"Het slot eraf halen lukte niet: {ex.Message}"; }
        StartLock();
    }

    /// <summary>Bij het sluiten: de motor stoppen en het profiel versleutelen.</summary>
    private async Task SealAsync()
    {
        if (Secrets.Vault is null) return;
        StatusText.Text = "Versleutelen…";
        try
        {
            try { await StopBrowserAsync(); } catch (TimeoutException) { }
            CloseRoute();
            await Task.Run(() => Secrets.SealAsync(DataFolder));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or InvalidOperationException or COMException)
        {
            Log.Error(Log.Problem, $"Het profiel is niet versleuteld: {ex.Message}");
            MessageBox.Show(this, $"Cookies en aanmeldingen konden niet versleuteld worden: {ex.Message}\n\nStart FreeW3 opnieuw en sluit het daarna nog eens.", "FreeW3", MessageBoxButton.OK, MessageBoxImage.Warning);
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

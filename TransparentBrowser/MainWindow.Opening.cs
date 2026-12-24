using System.Diagnostics;
using System.Windows;

namespace TransparentBrowser;

// Links van andere programma's, en het logboek.
public partial class MainWindow
{
    private readonly List<string> _waiting = new(); // Gevraagd voordat de motor klaar was.

    /// <summary>Wordt aangeroepen voor het venster verschijnt: deze pagina komt in plaats van de startpagina.</summary>
    public void OpenFirst(string url) => _waiting.Add(url);

    /// <returns>false als FreeW3 net aan het sluiten is.</returns>
    public bool Receive(string text)
    {
        if (_closing || _leaving) return false;
        if (_locked)
        {
            if (OpenRequest.Address(text) is { } later) _waiting.Add(later);
            return true;
        }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        // Alleen opnieuw gecontroleerde adressen; de afzender kan elk programma van deze gebruiker zijn.
        if (OpenRequest.Address(text) is not { } url) return true;
        if (_environment is null) _waiting.Add(url);
        else _ = OpenTabAsync(url);
        return true;
    }

    private async Task OpenWaitingAsync()
    {
        while (_waiting.Count > 0)
        {
            var url = _waiting[0];
            _waiting.RemoveAt(0);
            await OpenTabAsync(url);
        }
    }

    private void StartLog()
    {
        Log.Folder = System.IO.Path.Combine(DataFolder, "logs");
        Log.Enabled = () => _settings.Logging && !_settings.PrivacyEnabled;
        // Alleen als de MSI het logboek aangemeld heeft. Anders maakt .NET er als beheerder zelf een aan, in het logboek Toepassing.
        using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\EventLog\{Log.Source}\{Log.Source}"))
            if (key is not null) Log.WindowsEvent = WriteWindowsEvent;
        Log.Clear(DateTime.Today.AddDays(-Log.KeepDays));
        Log.Info(Log.Started, $"FreeW3 {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)} gestart op {Environment.OSVersion.VersionString}.");
    }

    private static void WriteWindowsEvent(string text, LogLevel level, int id)
    {
        try { EventLog.WriteEntry(Log.Source, text, (EventLogEntryType)(int)level, id); }
        catch (Exception ex) when (ex is System.Security.SecurityException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            Log.WindowsEvent = null; // Eén keer melden volstaat; het bestand gaat gewoon door.
            Log.FileOnly($"De Logboeken van Windows zijn niet bereikbaar: {ex.GetType().Name}, {ex.Message}");
        }
    }

    private void LogEngine() => _environment!.BrowserProcessExited += (_, args) =>
    {
        if (args.BrowserProcessExitKind != Microsoft.Web.WebView2.Core.CoreWebView2BrowserProcessExitKind.Normal) Log.Error(Log.EngineCrashed, "De browsermotor is onverwacht gestopt.");
    };

    private async Task ShowLogAsync()
    {
        var text = Log.ReadAll(line =>
        {
            try { return Convert.FromBase64String(line) is { } data && Vault.IsSealed(data) ? System.Text.Encoding.UTF8.GetString(Secrets.Unprotect(data)) : line; }
            catch (FormatException) { return line; }
            catch (System.Security.Cryptography.CryptographicException) { return "(versleuteld met een vorige sleutel)"; }
        });
        await OpenTabAsync(DocPage.Add(new OpenDocument("logboek.log", System.Text.Encoding.UTF8.GetBytes(text))));
    }

    public static void OpenLogFolder()
    {
        System.IO.Directory.CreateDirectory(Log.Folder);
        Process.Start(new ProcessStartInfo(Log.Folder) { UseShellExecute = true })?.Dispose();
    }

    /// <summary>De Logboeken van Windows, bij het eigen logboek van FreeW3.</summary>
    public static void OpenEventViewer() =>
        Process.Start(new ProcessStartInfo("eventvwr.exe", $"/c:{Log.Source}") { UseShellExecute = true })?.Dispose();

    public static void ChooseDefaultBrowser() =>
        Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppMachine=FreeW3") { UseShellExecute = true })?.Dispose();
}

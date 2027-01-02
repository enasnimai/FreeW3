using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;

namespace TransparentBrowser;

// Erase ME!, en onthouden welke bestanden FreeW3 downloadde.
public partial class MainWindow
{
    private static string DownloadList => Path.Combine(DataFolder, "downloads.dat");
    private readonly HashSet<string> _downloads = new(StringComparer.OrdinalIgnoreCase);
    private bool _downloadsRead;

    private void FollowDownload(BrowserTab tab, CoreWebView2DownloadStartingEventArgs args)
    {
        var old = TakeOver(args.DownloadOperation.Uri);
        if (old?.Inside ?? _settings.Container) { KeepInside(tab, args, old); return; }
        if (old is not null) args.ResultFilePath = old.Path;
        var download = args.DownloadOperation;
        Track(tab, download, Path.GetFileName(args.ResultFilePath), args.ResultFilePath, (_, _) => { Remember(); ShowDownloadMessage($"{Path.GetFileName(download.ResultFilePath)} is in your download folder.", download.ResultFilePath); _ = Dispatcher.InvokeAsync(() => OfferVpnFileAsync(Path.GetFileName(download.ResultFilePath), () => File.OpenRead(download.ResultFilePath), () => File.Delete(download.ResultFilePath))); return Task.CompletedTask; });

        void Remember()
        {
            if (!Downloads().Add(download.ResultFilePath) || _settings.PrivacyEnabled) return;
            try
            {
                Directory.CreateDirectory(DataFolder);
                Secrets.Write(DownloadList, Secrets.Protect(JsonSerializer.SerializeToUtf8Bytes(_downloads)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { }
        }
    }

    private HashSet<string> Downloads()
    {
        if (_downloadsRead) return _downloads;
        _downloadsRead = true;
        try
        {
            if (File.Exists(DownloadList)) _downloads.UnionWith(JsonSerializer.Deserialize<string[]>(Secrets.Unprotect(File.ReadAllBytes(DownloadList))) ?? []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException) { }
        return _downloads;
    }

    private async Task EraseAsync()
    {
        var files = Downloads().Where(File.Exists).ToList();
        var window = new EraseWindow(files.Count) { Owner = this };
        if (window.ShowDialog() != true) return;
        // Eerst de toestemming van Windows. Weiger je die, dan is er nog niets gewist.
        if (NetworkHelper.IsInstalled)
            try
            {
                using var helper = Eraser.StartMachinePart();
                if (helper is null) { StatusText.Text = "Nothing erased: Windows did not get permission."; return; }
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { StatusText.Text = $"Nothing erased: {ex.Message}"; return; }

        _leaving = true;
        _historyTimer.Stop();
        if (Vault.Exists(VaultFile)) DeviceKey.Forget(Secrets.Vault?.Slot.DeviceData);
        Log.Enabled = () => false;
        IsEnabled = false;
        StatusText.Text = "Erasing everything…";
        await CloseVpnWindowsAsync();
        await FinishExclusiveAsync();
        try { await StopBrowserAsync(); }
        catch (Exception) { } // Ook met een vastgelopen motor moet wissen kunnen.
        _torrentTimer.Stop();
        _torrents?.Dispose();
        CloseRoute();
        _trafficWindow?.Close();
        List<string> chosen = window.WithDownloads ? files : [];
        List<string> left;
        try { left = await Task.Run(() => Eraser.EraseUser(chosen)); }
        catch (Exception ex) { left = [.. Eraser.Folders().Where(Directory.Exists), ex.Message]; } // Nooit stilletjes stoppen: het programma zelf verdwijnt straks wel.
        Hide();
        MessageBox.Show(left.Count == 0
            ? "Your data has been erased. As soon as you click OK, the program itself disappears too. That takes half a minute."
            : $"Almost everything has been erased. This did not work, remove it yourself:\n\n{string.Join("\n", left)}\n\nAs soon as you click OK, the program itself disappears too.",
            "Erase ME!", MessageBoxButton.OK, left.Count == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        Eraser.EraseUser([]); // Wat er tijdens die melding nog bij kwam.
        Environment.Exit(0); // Niet via Sluiten: dat zou de geschiedenis opnieuw bewaren.
    }
}

using System.IO;
using System.Windows;

namespace TransparentBrowser;

public partial class MainWindow
{
    private void MakeBackup(CloudLink? to = null)
    {
        if (OnlyMain("Backup")) return;
        SaveHistory(); // Ook wat net bezocht is.
        _settings.Save();
        var window = new BackupWindow(DataFolder, Files, null, _settings.BackupPlace, Cloud.Links, to, UploadAsync, WorkFolder) { Owner = this };
        if (window.ShowDialog() != true) return;
        _settings.LastBackup = DateTime.Now;
        if (window.Place.Length > 0) _settings.BackupPlace = window.Place;
        _settings.Save();
        StatusText.Text = $"Backup made and verified: {window.Target}";
    }

    private void RestoreBackup()
    {
        if (OnlyMain("Backup")) return;
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Choose backup", Filter = $"FreeW3 backup|*{Backup.Extension}|All files|*.*" };
        if (Directory.Exists(_settings.BackupPlace)) dialog.InitialDirectory = _settings.BackupPlace;
        if (dialog.ShowDialog(this) == true) RestoreFrom(dialog.FileName);
    }

    private async Task UploadAsync(string file, string name, CloudLink link, IProgress<double> progress, CancellationToken stop)
    {
        using var http = CloudHttp(link) ?? throw new IOException("The VPN is on but not connected, so FreeW3 sends nothing.");
        await new CloudClient(http, link, _cloudApps, () => Cloud.Save()).UploadAsync(file, name, progress, stop);
        link.LastBackup = DateTime.Now;
        Cloud.Save();
        foreach (var page in AllTabs.Select(t => t.Inner).OfType<ConnectionsPage>()) page.ShowCards("Backup made, sent and verified.");
    }

    /// <returns>true: FreeW3 sluit en begint opnieuw.</returns>
    private bool RestoreFrom(string file)
    {
        if (new BackupWindow(DataFolder, Files, file) { Owner = this }.ShowDialog() != true) return false;
        MessageBox.Show(this, "The backup is ready. FreeW3 now closes and restarts right away." + (Secrets.Vault is null ? "\n\nThis FreeW3 has no lock. If you want one, set it afterwards in Settings." : ""), "Restore backup", MessageBoxButton.OK, MessageBoxImage.Information);
        App.StartAgain = true;
        Close();
        // Hield een venster met niet-bewaarde wijzigingen het sluiten tegen, dan gebeurt het bij de volgende start.
        Dispatcher.InvokeAsync(async () => { await Task.Delay(60_000); if (IsVisible) App.StartAgain = false; });
        return true;
    }
}

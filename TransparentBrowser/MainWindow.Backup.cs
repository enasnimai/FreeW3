using System.Windows;

namespace TransparentBrowser;

public partial class MainWindow
{
    private void MakeBackup()
    {
        SaveHistory(); // Ook wat net bezocht is.
        _settings.Save();
        var window = new BackupWindow(DataFolder, Files, null) { Owner = this };
        if (window.ShowDialog() != true) return;
        _settings.LastBackup = DateTime.Now;
        _settings.Save();
        StatusText.Text = $"Back-up gemaakt en nagelezen: {window.Target}";
    }

    private void RestoreBackup()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Back-up kiezen", Filter = $"Back-up van FreeW3|*{Backup.Extension}|Alle bestanden|*.*" };
        if (dialog.ShowDialog(this) != true || new BackupWindow(DataFolder, Files, dialog.FileName) { Owner = this }.ShowDialog() != true) return;
        MessageBox.Show(this, "De back-up staat klaar. FreeW3 sluit nu en start meteen opnieuw." + (Secrets.Vault is null ? "\n\nEr staat geen slot op deze FreeW3. Wil je er een, zet het dan daarna bij Instellingen." : ""), "Back-up terugzetten", MessageBoxButton.OK, MessageBoxImage.Information);
        App.StartAgain = true;
        Close();
        // Hield een venster met niet-bewaarde wijzigingen het sluiten tegen, dan gebeurt het bij de volgende start.
        Dispatcher.InvokeAsync(async () => { await Task.Delay(60_000); if (IsVisible) App.StartAgain = false; });
    }
}

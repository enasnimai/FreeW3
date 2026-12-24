using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Threading;

namespace TransparentBrowser;

/// <summary>Een download die nog loopt.</summary>
public sealed class ActiveDownload(string name, Action cancel) : INotifyPropertyChanged
{
    private string _text = "";
    public string Name => name;
    public string Text { get => _text; set { _text = value; PropertyChanged?.Invoke(this, new(nameof(Text))); } }
    public void Cancel() => cancel();
    public event PropertyChangedEventHandler? PropertyChanged;
    public override string ToString() => $"{name}: {Text}";
}

// De container: downloads blijven versleuteld binnen FreeW3 tot je ze exporteert.
public partial class MainWindow
{
    private FileStore? _files;
    private FileStore Files => _files ??= new FileStore(DataFolder);
    private readonly ObservableCollection<ActiveDownload> _active = new();
    private readonly DispatcherTimer _downloadBarTimer = new() { Interval = TimeSpan.FromSeconds(15) };

    /// <summary>Hier staan leesbare kopieën zolang een ander programma ze nodig heeft. Bij het starten en sluiten gaat alles eruit weg.</summary>
    private static string WorkFolder => Path.Combine(DataFolder, "werk");

    private static void EmptyWorkFolder()
    {
        try { if (Directory.Exists(WorkFolder)) Directory.Delete(WorkFolder, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // Nog open in LibreOffice; de volgende keer.
    }

    // ---- Downloaden ----

    private void KeepInside(CoreWebView2DownloadStartingEventArgs args)
    {
        var download = args.DownloadOperation;
        var name = FileKinds.CleanName(Path.GetFileName(args.ResultFilePath));
        var from = Uri.TryCreate(download.Uri, UriKind.Absolute, out var uri) ? uri.Host : "";
        var folder = Path.Combine(WorkFolder, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "download");
        args.ResultFilePath = file;
        args.Handled = true; // Onze eigen lijst in plaats van het venstertje van Edge.
        var active = new ActiveDownload(name, download.Cancel);
        _active.Add(active);
        ShowFileCount();
        StatusText.Text = $"Downloaden: {name}";
        var shown = Stopwatch.StartNew();
        download.BytesReceivedChanged += (_, _) =>
        {
            if (shown.ElapsedMilliseconds < 300) return;
            shown.Restart();
            long total = (long)(download.TotalBytesToReceive ?? 0), have = download.BytesReceived;
            active.Text = total > 0 ? $"{100 * have / total}% van {FileKinds.SizeText(total)}" : FileKinds.SizeText(have);
        };
        download.StateChanged += async (_, _) =>
        {
            if (download.State == CoreWebView2DownloadState.InProgress) return;
            try
            {
                if (download.State == CoreWebView2DownloadState.Completed)
                {
                    active.Text = "versleutelen…";
                    StoredFile stored;
                    await using (var data = File.OpenRead(file)) stored = await Files.AddAsync(data, name, from);
                    ShowDownloaded(stored);
                    // De motor houdt zelf ook een lijst van downloads bij, met de namen leesbaar op schijf.
                    if (AnyCore is { } core) await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.DownloadHistory);
                }
                else StatusText.Text = download.InterruptReason == CoreWebView2DownloadInterruptReason.UserCanceled ? $"Download gestopt: {name}" : $"Downloaden lukte niet: {name} ({Explain(download.InterruptReason)})";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { StatusText.Text = $"Bewaren lukte niet: {name}. {ex.Message}"; }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { } // De motor stopte net.
            finally
            {
                PutAway(file);
                _active.Remove(active);
                ShowFileCount();
            }
        };
    }

    private static string Explain(CoreWebView2DownloadInterruptReason reason) => reason switch
    {
        CoreWebView2DownloadInterruptReason.FileMalicious => "tegengehouden: het bestand is gevaarlijk",
        CoreWebView2DownloadInterruptReason.FileSecurityCheckFailed or CoreWebView2DownloadInterruptReason.FileBlockedByPolicy => "tegengehouden door de beveiliging",
        CoreWebView2DownloadInterruptReason.FileNoSpace => "de schijf is vol",
        _ => reason.ToString()
    };

    private void ShowDownloaded(StoredFile file)
    {
        StatusText.Text = $"Gedownload in FreeW3: {file.Name}";
        DownloadText.Text = $"{file.Name} staat versleuteld in FreeW3.";
        DownloadOpenButton.Tag = file;
        DownloadBar.Visibility = Visibility.Visible;
        _downloadBarTimer.Stop();
        _downloadBarTimer.Start();
    }

    private async void DownloadOpen_Click(object sender, RoutedEventArgs e) { HideDownloadBar(); if (DownloadOpenButton.Tag is StoredFile file) await OpenStoredAsync(file); }
    private async void DownloadFiles_Click(object sender, RoutedEventArgs e) { HideDownloadBar(); await ShowFilesAsync(); }
    private void DownloadClose_Click(object sender, RoutedEventArgs e) => HideDownloadBar();
    private void HideDownloadBar() { _downloadBarTimer.Stop(); DownloadBar.Visibility = Visibility.Collapsed; }
    private async void Files_Click(object sender, RoutedEventArgs e) => await ShowFilesAsync();

    private void ShowFileCount() => FilesBadge.Text = _active.Count > 0 ? _active.Count.ToString() : "";

    private async Task ShowFilesAsync()
    {
        if (AllTabs.FirstOrDefault(t => t.Inner is FilesPage) is { } open) { await ShowTabAsync(open); return; }
        FilesPage page;
        try { page = new FilesPage(Files, _active, _settings, new FileActions(OpenStoredAsync, ExportAsync, ImportAsync, OpenOutsideAsync)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or System.Text.Json.JsonException) { StatusText.Text = $"De bestanden zijn niet te lezen: {ex.Message}"; return; }
        await OpenInnerAsync(page, "Bestanden");
    }

    // ---- Openen ----

    private async Task OpenStoredAsync(StoredFile file)
    {
        try
        {
            if (AllTabs.FirstOrDefault(t => DocPage.Of(t.Core?.Source) is { } d && (d.Stored == file || d.OfficeStored == file)) is { } open) { await ShowTabAsync(open); return; }
            var kind = Recognise(file.Name, () => Files.Open(file));
            if (kind is FileKind.Program or FileKind.Unknown)
            {
                StatusText.Text = kind == FileKind.Program ? $"{file.Name} is een programma. FreeW3 start nooit programma's; je kunt het alleen exporteren."
                    : _settings.WindowsApps ? $"{file.Name} kan FreeW3 niet tonen. Bij Bestanden kun je het openen met een app van Windows, of exporteren." : $"{file.Name} kan FreeW3 niet tonen. Je kunt het exporteren bij Bestanden.";
                await ShowFilesAsync();
                return;
            }
            if (kind == FileKind.Office)
            {
                if (Office.Program is null) { StatusText.Text = $"Voor {file.Name} heeft FreeW3 LibreOffice nodig. Klik op Toevoegen."; await OpenComponentsAsync(); return; }
                if (await OpenTabAsync(null) is { } tab) await OpenOfficeAsync(tab, null, file);
                return;
            }
            var document = new OpenDocument(Files, file) { Kind = kind };
            if (kind == FileKind.Torrent) { using var data = new MemoryStream(); using (var from = document.Open()) from.CopyTo(data); await AddTorrentAsync("", data.ToArray()); return; }
            if (kind == FileKind.Media && NeedsVlc(file.Name)) { await PlayAsync(document); return; }
            await OpenTabAsync(DocPage.Add(document));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { StatusText.Text = $"Openen lukte niet: {ex.Message}"; }
    }

    private async Task OpenFromZipAsync(OpenDocument archive, int number)
    {
        try { await OpenStoredAsync(await ZipFiles.TakeAsync(archive, number, Files)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException) { StatusText.Text = $"Openen uit het archief lukte niet: {ex.Message}"; }
    }

    /// <summary>Het vorige of volgende beeld: in de container, of in dezelfde map op de pc.</summary>
    private async Task OtherPicture(BrowserTab tab, OpenDocument now, int step)
    {
        if (!MayLose([tab])) return;
        try
        {
            if (now.Stored is { } stored)
            {
                var pictures = Files.Files.Where(f => FileKinds.Of(f.Name) == FileKind.Image).OrderBy(f => f.Added).ToList();
                if (pictures.Count > 1) Show(tab, new OpenDocument(Files, pictures[((pictures.IndexOf(stored) + step) % pictures.Count + pictures.Count) % pictures.Count]));
            }
            else if (now.Target is { } path)
            {
                var pictures = Directory.GetFiles(Path.GetDirectoryName(path)!).Where(f => FileKinds.Of(f) == FileKind.Image).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
                int index = pictures.FindIndex(f => f.Equals(path, StringComparison.OrdinalIgnoreCase));
                if (pictures.Count < 2) return;
                var next = pictures[((index + step) % pictures.Count + pictures.Count) % pictures.Count];
                Show(tab, new OpenDocument(Path.GetFileName(next), await File.ReadAllBytesAsync(next)) { Target = next, Folder = Path.GetDirectoryName(next) });
            }
            else return;
            DocPage.Remove(now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = $"Openen lukte niet: {ex.Message}"; }
    }

    // ---- Eruit en erin ----

    private async Task ExportAsync(IReadOnlyList<StoredFile> files)
    {
        if (files.Count == 0) return;
        var risky = files.Where(f => FileKinds.CanRun(f.Name)).Select(f => f.Name).ToList();
        if (risky.Count > 0 && MessageBox.Show(this, $"Dit kan op je pc iets uitvoeren:\n\n{string.Join("\n", risky.Take(8))}\n\nExporteer het alleen als je de bron vertrouwt. Buiten FreeW3 is er geen container meer die je pc beschermt.\n\nToch exporteren?",
                "Exporteren", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            if (files.Count == 1)
            {
                var dialog = new SaveFileDialog { Title = "Exporteren naar je pc", FileName = files[0].Name, Filter = "Alle bestanden|*.*", OverwritePrompt = true };
                if (dialog.ShowDialog(this) != true) return;
                await Files.ExportAsync(files[0], dialog.FileName);
                StatusText.Text = $"Geëxporteerd: {dialog.FileName}. De kopie op je pc is niet versleuteld.";
                return;
            }
            var folder = new OpenFolderDialog { Title = "Exporteren naar deze map" };
            if (folder.ShowDialog(this) != true) return;
            foreach (var file in files)
            {
                var path = Path.Combine(folder.FolderName, file.Name);
                for (int i = 2; File.Exists(path); i++) path = Path.Combine(folder.FolderName, $"{Path.GetFileNameWithoutExtension(file.Name)} ({i}){Path.GetExtension(file.Name)}");
                await Files.ExportAsync(file, path);
            }
            StatusText.Text = $"{files.Count} bestanden geëxporteerd naar {folder.FolderName}. De kopieën op je pc zijn niet versleuteld.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { StatusText.Text = $"Exporteren lukte niet: {ex.Message}"; }
    }

    private async Task ImportAsync(IReadOnlyList<string>? paths)
    {
        if (paths is null)
        {
            var dialog = new OpenFileDialog { Title = "Importeren in FreeW3", Filter = "Alle bestanden|*.*", Multiselect = true };
            if (dialog.ShowDialog(this) != true) return;
            paths = dialog.FileNames;
        }
        int count = 0;
        foreach (var path in paths.Where(File.Exists))
            try
            {
                StatusText.Text = $"Importeren: {Path.GetFileName(path)}";
                await using var data = File.OpenRead(path);
                await Files.AddAsync(data, Path.GetFileName(path), "deze pc");
                count++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = $"Importeren lukte niet: {ex.Message}"; return; }
        StatusText.Text = $"{count} bestanden geïmporteerd. Het origineel staat ook nog op je pc.";
    }

    /// <summary>Een leesbare kopie voor een ander programma, in een eigen map.</summary>
    private async Task<string> TakeOutAsync(StoredFile file)
    {
        var folder = Path.Combine(WorkFolder, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, file.Name);
        await Files.ExportAsync(file, path);
        return path;
    }

    private static void PutAway(string path)
    {
        try { File.Delete(path); Directory.Delete(Path.GetDirectoryName(path)!, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // Bij het sluiten nog eens.
    }

    public const string OutsideRisk = "Dit maakt een gat in de container. Het bestand wordt onversleuteld op je pc gezet en door een ander programma geopend, buiten de bescherming van FreeW3. Een besmet bestand kan dan je pc aantasten. "
        + "Dat programma kan ook sporen bewaren, zoals recente bestanden en tijdelijke kopieën, die Erase ME! niet kan vinden.";

    private async Task OpenOutsideAsync(StoredFile file)
    {
        if (!_settings.WindowsApps) return;
        if (FileKinds.CanRun(file.Name)) { StatusText.Text = $"{file.Name} kan iets uitvoeren. FreeW3 start het nooit; je kunt het alleen exporteren."; return; }
        try
        {
            var path = await TakeOutAsync(file);
            using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            Follow(path, file);
            StatusText.Text = $"{file.Name} staat nu open buiten FreeW3. De leesbare kopie gaat weg als FreeW3 sluit.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception) { StatusText.Text = $"Openen lukte niet: {ex.Message}"; }
    }
}

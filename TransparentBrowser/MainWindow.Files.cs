using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Shell;
using System.Windows.Threading;

namespace TransparentBrowser;

// De container: downloads blijven versleuteld binnen FreeW3 tot je ze exporteert.
public partial class MainWindow
{
    private FileStore? _files;
    private FileStore Files => _files ??= new FileStore(DataFolder);
    private readonly ObservableCollection<ActiveDownload> _active = new();
    private readonly DispatcherTimer _downloadBarTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly DispatcherTimer _activeTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <summary>Hier staan leesbare kopieën zolang een ander programma ze nodig heeft. Bij het starten en sluiten gaat alles eruit weg.</summary>
    private static string WorkFolder => Path.Combine(DataFolder, "werk");

    private static void EmptyWorkFolder()
    {
        try { if (Directory.Exists(WorkFolder)) Directory.Delete(WorkFolder, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // Nog open in LibreOffice; de volgende keer.
        EmptyCheckFolders();
    }

    // ---- Downloaden ----

    /// <summary>Een verbroken download die je hervatte, komt bij de motor als een nieuwe binnen: dan geen tweede regel, maar de oude overnemen.</summary>
    private ActiveDownload? TakeOver(string url)
    {
        var old = _active.FirstOrDefault(a => a.Resuming && a.Source == url);
        old?.Replaced?.Invoke();
        return old;
    }

    private void KeepInside(BrowserTab tab, CoreWebView2DownloadStartingEventArgs args, ActiveDownload? old)
    {
        var name = old?.Name ?? FileKinds.CleanName(Path.GetFileName(args.ResultFilePath));
        var from = Uri.TryCreate(args.DownloadOperation.Uri, UriKind.Absolute, out var uri) ? uri.Host : "";
        // Wat er al binnen is, staat bij een overgenomen download nog op zijn plaats.
        var file = old?.Path ?? Path.Combine(WorkFolder, Guid.NewGuid().ToString("N"), "download");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        args.ResultFilePath = file;
        args.Handled = true; // Onze eigen lijst in plaats van het venstertje van Edge.
        Track(tab, args.DownloadOperation, name, file, async (active, stop) =>
        {
            active.Enter(TransferPhase.Encrypting);
            StoredFile stored;
            await using (var data = File.OpenRead(file))
            {
                long size = data.Length;
                await using var counted = new CountingStream(data, have => Dispatcher.InvokeAsync(() => active.Report(have, size)));
                stored = await Files.AddAsync(counted, name, from, stop);
            }
            ShowDownloaded(stored);
            _ = Dispatcher.InvokeAsync(() => OfferVpnFileAsync(stored.Name, () => Files.Open(stored), () => Files.Remove([stored])));
            // De motor houdt zelf ook een lijst van downloads bij, met de namen leesbaar op schijf.
            if (AnyCore is { } core) await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.DownloadHistory);
        }, () => PutAway(file));
    }

    /// <summary>"Save as" en Ctrl+S op een pagina. Blijven downloads in FreeW3, dan deze ook: als pdf, die je hier meteen kan openen en die nooit leesbaar op schijf komt.</summary>
    private void KeepPage(BrowserTab tab, CoreWebView2 core, CoreWebView2SaveAsUIShowingEventArgs args)
    {
        if (!_settings.Container) return;
        args.Cancel = true;
        bool page = args.ContentMimeType is "" or "text/html" or "application/xhtml+xml";
        Dispatcher.InvokeAsync(() => SavePageAsync(tab, core, page));
    }

    private async Task SavePageAsync(BrowserTab tab, CoreWebView2 core, bool page)
    {
        if (tab.IsClosed) return;
        ActiveDownload? active = null; // In de lijst, zodat sluiten eerst wacht of waarschuwt.
        using var stop = new CancellationTokenSource();
        try
        {
            if (DocPage.Is(core.Source)) { StatusText.Text = "Use the save button of this document itself, above it."; return; }
            var host = Uri.TryCreate(core.Source, UriKind.Absolute, out var uri) && !StartPage.Is(core.Source) ? uri.Host : "FreeW3";
            var title = core.DocumentTitle.Trim();
            var name = FileKinds.CleanName($"{(title.Length is 0 or > 120 ? title.Length == 0 ? host : title[..120].Trim() : title)}.pdf");
            // Een losse foto of een ander bestand blijft wat het is. De engine heeft het al, dus niet nog eens ophalen.
            if (!page) name = FileKinds.CleanName(Uri.UnescapeDataString(uri?.Segments[^1] ?? "file"));
            StatusText.Text = $"Saving: {name}";
            BeginActive(active = new ActiveDownload(name, stop.Cancel) { Owner = tab, Source = core.Source, Inside = true, HoldsPage = true, EngineGone = stop.Cancel, PageGone = stop.Cancel });
            active.Enter(TransferPhase.Busy);
            using var data = new MemoryStream();
            if (page)
            {
                var print = core.Environment.CreatePrintSettings();
                print.ShouldPrintBackgrounds = true;
                using var pdf = await core.PrintToPdfStreamAsync(print).WaitAsync(stop.Token);
                await pdf.CopyToAsync(data, stop.Token);
            }
            else
            {
                await core.CallDevToolsProtocolMethodAsync("Page.enable", "{}").WaitAsync(stop.Token);
                using var tree = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Page.getFrameTree", "{}").WaitAsync(stop.Token));
                var frame = tree.RootElement.GetProperty("frameTree").GetProperty("frame");
                var ask = JsonSerializer.Serialize(new { frameId = frame.GetProperty("id").GetString(), url = frame.GetProperty("url").GetString() });
                using var answer = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Page.getResourceContent", ask).WaitAsync(stop.Token));
                var content = answer.RootElement.GetProperty("content").GetString()!;
                data.Write(answer.RootElement.GetProperty("base64Encoded").GetBoolean() ? Convert.FromBase64String(content) : System.Text.Encoding.UTF8.GetBytes(content));
            }
            active.Enter(TransferPhase.Encrypting);
            data.Position = 0;
            ShowDownloaded(await Files.AddAsync(data, name, host, stop.Token));
        }
        catch (OperationCanceledException) { StatusText.Text = "Saving this page was stopped."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or InvalidOperationException or COMException) { StatusText.Text = $"Could not save this page: {ex.Message}"; }
        finally { if (active is not null) EndActive(active); }
    }

    /// <summary>Volgt een download van de motor tot het einde, en toont die van begin tot einde.</summary>
    /// <param name="completed">Wat er gebeurt als alles binnen is.</param>
    /// <param name="cleanup">Loopt altijd, ook na een fout.</param>
    private void Track(BrowserTab tab, CoreWebView2DownloadOperation download, string name, string path, Func<ActiveDownload, CancellationToken, Task> completed, Action? cleanup = null)
    {
        var stop = new CancellationTokenSource();
        bool over = false;
        static void Engine(Action act) { try { act(); } catch (Exception ex) when (ex is InvalidOperationException or COMException) { } } // De motor stopte net.
        // De motor meldt het niet altijd als een gepauzeerde of afgebroken download gestopt wordt. Daarom hier zelf afronden.
        ActiveDownload active = null!;
        active = new ActiveDownload(name, () => { stop.Cancel(); Engine(download.Cancel); End($"Download stopped: {name}"); }, () => Engine(download.Pause), () => Engine(download.Resume)) { Owner = tab, Source = download.Uri, Path = path, Inside = cleanup is not null };
        active.EngineGone = () => End("A download stopped because the browser engine restarted.");
        active.Replaced = () => { over = true; EndActive(active, dispose: false); stop.Dispose(); }; // Zonder opruimen: het bestand loopt verder.
        BeginActive(active);
        StatusText.Text = $"Downloading: {name}";
        download.BytesReceivedChanged += (_, _) => { if (!over) active.Report(download.BytesReceived, (long)(download.TotalBytesToReceive ?? 0)); };
        download.StateChanged += (_, _) =>
        {
            if (over) return;
            var reason = download.InterruptReason;
            if (download.State == CoreWebView2DownloadState.InProgress) active.Enter(TransferPhase.Busy);
            else if (download.State == CoreWebView2DownloadState.Completed) _ = FinishAsync();
            else if (reason == CoreWebView2DownloadInterruptReason.UserPaused) active.Enter(TransferPhase.Paused);
            else if (reason == CoreWebView2DownloadInterruptReason.UserCanceled) End($"Download stopped: {name}");
            else if (download.CanResume && reason.ToString() is var why && (why.StartsWith("Network") || why.StartsWith("Server"))) { active.Enter(TransferPhase.Lost); StatusText.Text = $"Connection lost: {name}. Press Resume to continue."; ShowActive(); }
            else End($"Could not download: {name} ({Explain(reason)})", failed: true);
        };

        void End(string text, bool failed = false)
        {
            if (over) return;
            over = true;
            StatusText.Text = text;
            if (failed) ShowDownloadMessage(text, null);
            Close();
        }

        async Task FinishAsync()
        {
            over = true;
            try { await completed(active, stop.Token); }
            catch (OperationCanceledException) { StatusText.Text = $"Download stopped: {name}"; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { StatusText.Text = $"Could not save: {name}. {ex.Message}"; ShowDownloadMessage(StatusText.Text, null); }
            catch (Exception ex) when (ex is InvalidOperationException or COMException) { }
            finally { Close(); }
        }

        void Close()
        {
            EndActive(active);
            cleanup?.Invoke();
            stop.Dispose();
        }
    }

    // ---- Wat er loopt ----

    private void BeginActive(ActiveDownload active)
    {
        _active.Add(active);
        ShowActive();
        _activeTimer.Start();
    }

    /// <param name="dispose">false: er komt meteen een vervanger, dus het tabblad moet nog blijven.</param>
    private void EndActive(ActiveDownload active, bool dispose = true)
    {
        _active.Remove(active);
        if (dispose && active.Owner is BrowserTab tab && _lingering.Contains(tab) && _active.All(a => a.Owner != tab)) Dispatcher.InvokeAsync(() => EndLingerAsync(tab));
        if (_active.Count == 0) { _activeTimer.Stop(); ActiveBar.Visibility = Visibility.Collapsed; }
        ShowFileCount();
    }

    // ---- Een gesloten tabblad waar nog een download uit komt ----

    /// <summary>De motor stopt een download als zijn pagina verdwijnt. Daarom blijft die leeg en onzichtbaar bestaan tot de download klaar is.</summary>
    private readonly List<BrowserTab> _lingering = new();

    private bool Linger(BrowserTab tab)
    {
        if (_closing || _leaving || tab is not { View: { } view, Core: { } core } || _active.All(a => a.Owner != tab)) return false;
        if (_lingering.Contains(tab)) return true;
        HostOf(tab).Children.Remove(view);
        tab.Float = null;
        view.Visibility = Visibility.Hidden;
        BrowserHost.Children.Add(view);
        core.IsMuted = true;
        if (_active.All(a => a.Owner != tab || !a.HoldsPage)) core.Navigate("about:blank");
        _lingering.Add(tab);
        return true;
    }

    private async Task EndLingerAsync(BrowserTab tab)
    {
        if (!_lingering.Remove(tab)) return;
        try { await DisposeTabAsync(tab); }
        catch (Exception ex) when (ex is InvalidOperationException or COMException) { }
    }

    /// <summary>Bij het sluiten van FreeW3.</summary>
    private bool MayStopDownloads() => _active.Count == 0 || MessageBox.Show(this, $"{(_active.Count == 1 ? $"{_active[0].Name} is" : $"{_active.Count} downloads are")} not finished yet. Close FreeW3 anyway? What has been downloaded so far is then lost.", "Download running", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void ShowActive() { ActiveBar.Visibility = Visibility.Visible; ShowFileCount(); }
    private void ActiveClose_Click(object sender, RoutedEventArgs e) => ActiveBar.Visibility = Visibility.Collapsed; // Loopt gewoon verder; te zien bij Files.
    private void WatchActive() { foreach (var active in _active) active.Tick(); ShowFileCount(); }

    private static string Explain(CoreWebView2DownloadInterruptReason reason) => reason switch
    {
        CoreWebView2DownloadInterruptReason.FileMalicious => "stopped: the file is dangerous",
        CoreWebView2DownloadInterruptReason.FileSecurityCheckFailed or CoreWebView2DownloadInterruptReason.FileBlockedByPolicy => "stopped by security",
        CoreWebView2DownloadInterruptReason.FileNoSpace => "the disk is full",
        _ => reason.ToString()
    };

    private void ShowDownloaded(StoredFile file)
    {
        StatusText.Text = $"Downloaded into FreeW3: {file.Name}";
        ShowDownloadMessage($"{file.Name} is stored encrypted in FreeW3.", file);
        if (Checkable(file.Name)) DownloadOpenButton.Content = "Check";
        _ = ScanDownloadAsync(file);
    }

    /// <param name="done">Het bestand in de container, het pad op de pc, of null na een fout.</param>
    private void ShowDownloadMessage(string text, object? done)
    {
        DownloadText.Text = text;
        DownloadOpenButton.Tag = done;
        DownloadOpenButton.Content = done is string ? "Show in folder" : "Open";
        DownloadOpenButton.Visibility = done is null ? Visibility.Collapsed : Visibility.Visible;
        DownloadFilesButton.Visibility = done is StoredFile ? Visibility.Visible : Visibility.Collapsed;
        DownloadBar.Visibility = Visibility.Visible;
        _downloadBarTimer.Stop();
        if (done is not null) _downloadBarTimer.Start(); // Een fout blijft staan tot je hem sluit.
    }

    private async void DownloadOpen_Click(object sender, RoutedEventArgs e) { HideDownloadBar(); if (DownloadOpenButton.Tag is StoredFile file) await OpenStoredAsync(file); else if (DownloadOpenButton.Tag is string path) ShowInFolder(path); }

    /// <summary>Alleen aanwijzen in de Verkenner; FreeW3 start nooit zelf een download.</summary>
    private void ShowInFolder(string path)
    {
        if (!File.Exists(path)) { StatusText.Text = $"The file is no longer there: {Path.GetFileName(path)}"; return; }
        try { Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{path}\"") { UseShellExecute = false })?.Dispose(); }
        catch (Win32Exception ex) { StatusText.Text = $"Could not open the folder: {ex.Message}"; }
    }

    private async void DownloadFiles_Click(object sender, RoutedEventArgs e) { HideDownloadBar(); await ShowFilesAsync(); }
    private void DownloadClose_Click(object sender, RoutedEventArgs e) => HideDownloadBar();
    private void HideDownloadBar() { _downloadBarTimer.Stop(); DownloadBar.Visibility = Visibility.Collapsed; }
    private async void Files_Click(object sender, RoutedEventArgs e) => await ShowFilesAsync();

    private void ShowFileCount()
    {
        var part = ActiveDownload.Together(_active);
        FilesBadge.Text = _active.Count == 0 ? "" : part is { } p ? $"{Math.Floor(p):0}%" : _active.Count.ToString();
        FilesButton.ToolTip = _active.Count == 0 ? "Files (Ctrl+J)" : $"Files (Ctrl+J): {(_active.Count == 1 ? $"{_active[0]}" : $"{_active.Count} downloads")}";
        // Ook op de knop in de taakbalk.
        TaskbarItemInfo ??= new();
        TaskbarItemInfo.ProgressState = _active.Count == 0 ? TaskbarItemProgressState.None : _active.All(a => a.Phase is TransferPhase.Paused or TransferPhase.Lost) ? TaskbarItemProgressState.Paused : part is null ? TaskbarItemProgressState.Indeterminate : TaskbarItemProgressState.Normal;
        TaskbarItemInfo.ProgressValue = (part ?? 0) / 100;
    }

    private async Task ShowFilesAsync()
    {
        if (AllTabs.FirstOrDefault(t => t.Inner is FilesPage) is { } open) { await ShowTabAsync(open); return; }
        FilesPage page;
        try { page = new FilesPage(Files, _active, _settings, new FileActions(OpenStoredAsync, ExportAsync, ImportAsync, OpenOutsideAsync)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or System.Text.Json.JsonException) { StatusText.Text = $"The files cannot be read: {ex.Message}"; return; }
        await OpenInnerAsync(page, "Files");
    }

    // ---- Openen ----

    private async Task OpenStoredAsync(StoredFile file)
    {
        try
        {
            if (AllTabs.FirstOrDefault(t => DocPage.Of(t.Core?.Source) is { } d && (d.Stored == file || d.OfficeStored == file)) is { } open) { await ShowTabAsync(open); return; }
            var kind = Recognise(file.Name, () => Files.Open(file));
            if (Checkable(file.Name)) { await CheckProgramAsync(file); return; }
            if (kind is FileKind.Program or FileKind.Unknown)
            {
                await ShowFilesAsync();
                await AskExportAsync(file, kind == FileKind.Program ? $"{file.Name} is a program. FreeW3 never starts programs; you can only export it."
                    : _settings.WindowsApps ? $"FreeW3 cannot open {file.Name}. In Files you can open it with a Windows app." : $"FreeW3 cannot open {file.Name}.");
                return;
            }
            if (kind == FileKind.Office)
            {
                if (Zeta.Program is null && Office.Program is null) { await NeedAsync(Zeta, file.Name, () => OpenStoredAsync(file), file); return; }
                if (await OpenTabAsync(null) is { } tab) await OpenOfficeAsync(tab, null, file);
                return;
            }
            var document = new OpenDocument(Files, file) { Kind = kind };
            if (kind == FileKind.Torrent) { using var data = new MemoryStream(); using (var from = document.Open()) from.CopyTo(data); await AddTorrentAsync("", data.ToArray()); return; }
            if (kind == FileKind.Media && GoesToVlc(file.Name)) { await PlayAsync(document); return; }
            await OpenTabAsync(DocPage.Add(document));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { StatusText.Text = $"Could not open: {ex.Message}"; }
    }

    private async Task OpenFromZipAsync(OpenDocument archive, int number)
    {
        try { await OpenStoredAsync(await ZipFiles.TakeAsync(archive, number, Files)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException) { StatusText.Text = $"Could not open from the archive: {ex.Message}"; }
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = $"Could not open: {ex.Message}"; }
    }

    // ---- Eruit en erin ----

    private async Task ExportAsync(IReadOnlyList<StoredFile> files)
    {
        if (files.Count == 0) return;
        var risky = files.Where(f => FileKinds.CanRun(f.Name)).Select(f => f.Name).ToList();
        if (risky.Count > 0 && MessageBox.Show(this, $"This can run something on your PC:\n\n{string.Join("\n", risky.Take(8))}\n\nOnly export it if you trust the source. Outside FreeW3 there is no container to protect your PC.\n\nExport anyway?",
                "Export", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            if (files.Count == 1)
            {
                var dialog = new SaveFileDialog { Title = "Export to your PC", FileName = files[0].Name, Filter = "All files|*.*", OverwritePrompt = true };
                if (dialog.ShowDialog(this) != true) return;
                await Files.ExportAsync(files[0], dialog.FileName);
                StatusText.Text = $"Exported: {dialog.FileName}. The copy on your PC is not encrypted.";
                return;
            }
            var folder = new OpenFolderDialog { Title = "Export to this folder" };
            if (folder.ShowDialog(this) != true) return;
            foreach (var file in files)
            {
                var path = Path.Combine(folder.FolderName, file.Name);
                for (int i = 2; File.Exists(path); i++) path = Path.Combine(folder.FolderName, $"{Path.GetFileNameWithoutExtension(file.Name)} ({i}){Path.GetExtension(file.Name)}");
                await Files.ExportAsync(file, path);
            }
            StatusText.Text = $"{files.Count} files exported to {folder.FolderName}. The copies on your PC are not encrypted.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { StatusText.Text = $"Could not export: {ex.Message}"; }
    }

    private async Task ImportAsync(IReadOnlyList<string>? paths)
    {
        if (paths is null)
        {
            var dialog = new OpenFileDialog { Title = "Import into FreeW3", Filter = "All files|*.*", Multiselect = true };
            if (dialog.ShowDialog(this) != true) return;
            paths = dialog.FileNames;
        }
        int count = 0;
        foreach (var path in paths.Where(File.Exists))
            try
            {
                StatusText.Text = $"Importing: {Path.GetFileName(path)}";
                await using var data = File.OpenRead(path);
                await Files.AddAsync(data, Path.GetFileName(path), "this PC");
                count++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = $"Could not import: {ex.Message}"; return; }
        StatusText.Text = $"{count} files imported. The original is still on your PC too.";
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
        // Wist een hele map: dat mag alleen met een eigen map in onze werkmap.
        if (Path.GetDirectoryName(Path.GetDirectoryName(path)) is not { } above || !string.Equals(above, WorkFolder, StringComparison.OrdinalIgnoreCase)) return;
        try { File.Delete(path); Directory.Delete(Path.GetDirectoryName(path)!, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // Bij het sluiten nog eens.
    }

    public const string OutsideRisk = "This makes a hole in the container. The file is put on your PC unencrypted and opened by another program, outside FreeW3's protection. An infected file can then harm your PC. "
        + "That program can also leave traces, such as recent files and temporary copies, that Erase ME! cannot find.";

    private async Task OpenOutsideAsync(StoredFile file)
    {
        if (!_settings.WindowsApps) return;
        if (FileKinds.CanRun(file.Name)) { StatusText.Text = $"{file.Name} can run something. FreeW3 never starts it; you can only export it."; return; }
        try
        {
            var path = await TakeOutAsync(file);
            using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            Follow(path, file);
            StatusText.Text = $"{file.Name} is now open outside FreeW3. The readable copy is removed when FreeW3 closes.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception) { StatusText.Text = $"Could not open: {ex.Message}"; }
    }
}

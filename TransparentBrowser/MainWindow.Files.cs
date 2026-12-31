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

    /// <summary>"Save as" op een pagina. Blijven downloads in FreeW3, dan deze ook: ons eigen venster vraagt hoe, en niets komt leesbaar op schijf.</summary>
    private void KeepPage(BrowserTab tab, CoreWebView2 core, CoreWebView2SaveAsUIShowingEventArgs args)
    {
        if (!_settings.Container) return;
        if (tab.MenuOnItem)
        {
            // "Save image as", "Save link as": geen venster van Windows. De motor meldt het daarna als een gewone download, en die houden we al binnen.
            args.SuppressDefaultDialog = true;
            args.SaveAsFilePath = Path.Combine(WorkFolder, Path.GetFileName(args.SaveAsFilePath) is { Length: > 0 } own ? FileKinds.CleanName(own) : "file");
            return;
        }
        args.Cancel = true;
        bool page = args.ContentMimeType is "" or "text/html" or "application/xhtml+xml";
        Dispatcher.InvokeAsync(() => SavePageAsync(tab, core, page));
    }

    private bool _savingPage;

    private async Task SavePageAsync(BrowserTab tab, CoreWebView2 core, bool page)
    {
        if (tab.IsClosed || _savingPage) return;
        if (DocPage.Is(core.Source)) { StatusText.Text = "Use the save button of this document itself, above it."; return; }
        var address = core.Source;
        var host = Uri.TryCreate(address, UriKind.Absolute, out var uri) && !StartPage.Is(address) ? uri.Host : "FreeW3";
        var title = core.DocumentTitle.Trim();
        var name = FileKinds.CleanName(!page ? Uri.UnescapeDataString(uri?.Segments[^1] ?? "file") : title.Length == 0 ? host : title.Length > 120 ? title[..120].Trim() : title);
        var window = new SavePageWindow(name, page, Enum.TryParse<PageFormat>(_settings.SavePageAs, out var last) ? last : PageFormat.Pdf, Save) { Owner = tab.Float is { } apart ? apart : this };
        _savingPage = true;
        try { window.ShowDialog(); }
        finally { _savingPage = false; }
        if (window.Saved is not { } saved) return;
        StatusText.Text = $"Saved in FreeW3: {saved.Name}";
        if (page && _settings.SavePageAs != window.Format.ToString()) { _settings.SavePageAs = window.Format.ToString(); _settings.Save(); }
        if (!page) _ = ScanDownloadAsync(saved);
        if (window.Open) await OpenStoredAsync(saved);
        else if (window.ToFiles) await ShowFilesAsync();

        async Task<(StoredFile, string)> Save(string file, PageFormat format, CancellationToken stop)
        {
            if (tab.IsClosed || core.Source != address) throw new InvalidOperationException("The page has changed in the meantime. Close this and try again.");
            using var ended = CancellationTokenSource.CreateLinkedTokenSource(stop); // Stopt de motor, dan komt er geen antwoord meer.
            var active = new ActiveDownload(file, ended.Cancel) { Owner = tab, Source = address, Inside = true, HoldsPage = true, EngineGone = ended.Cancel, PageGone = ended.Cancel };
            _active.Add(active);
            try
            {
                var (data, note) = await ReadPageAsync(core, format, ended.Token);
                using (data) return (await Files.AddAsync(data, file, host, ended.Token), note);
            }
            finally { EndActive(active); }
        }
    }

    /// <summary>De pagina in het gekozen formaat, enkel in het geheugen.</summary>
    private static async Task<(MemoryStream Data, string Note)> ReadPageAsync(CoreWebView2 core, PageFormat format, CancellationToken stop)
    {
        async Task<JsonDocument> Ask(string method, object ask) => JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync(method, JsonSerializer.Serialize(ask)).WaitAsync(stop));
        string note = "";
        byte[] data;
        switch (format)
        {
            case PageFormat.Pdf:
                var print = core.Environment.CreatePrintSettings();
                print.ShouldPrintBackgrounds = true;
                using (var pdf = await core.PrintToPdfStreamAsync(print).WaitAsync(stop))
                using (var all = new MemoryStream()) { await pdf.CopyToAsync(all, stop); data = all.ToArray(); }
                break;
            case PageFormat.Html:
                using (var answer = await Ask("Page.captureSnapshot", new { format = "mhtml" }))
                {
                    var page = answer.RootElement.GetProperty("data").GetString()!;
                    data = await Task.Run(() => System.Text.Encoding.UTF8.GetBytes(PageArchive.ToHtml(page)), stop);
                }
                break;
            case PageFormat.Picture:
                const int Highest = 16000; // Hoger kan de motor niet in een keer tekenen.
                using (var sizes = await Ask("Page.getLayoutMetrics", new { }))
                {
                    var size = sizes.RootElement.GetProperty("cssContentSize");
                    double width = Math.Clamp(size.GetProperty("width").GetDouble(), 1, Highest), height = Math.Max(1, size.GetProperty("height").GetDouble());
                    if (height > Highest) note = "The page is very long; the picture stops after the first part. Choose pdf for all of it.";
                    using var answer = await Ask("Page.captureScreenshot", new { format = "png", captureBeyondViewport = true, clip = new { x = 0, y = 0, width, height = Math.Min(height, Highest), scale = 1 } });
                    data = answer.RootElement.GetProperty("data").GetBytesFromBase64();
                }
                break;
            case PageFormat.Text:
                var text = JsonSerializer.Deserialize<string>(await core.ExecuteScriptAsync("document.body ? document.body.innerText : ''").WaitAsync(stop)) ?? "";
                data = System.Text.Encoding.UTF8.GetBytes($"{core.DocumentTitle}\n{core.Source}\n\n{text}\n".ReplaceLineEndings("\r\n"));
                break;
            default: // Een losse foto of een ander bestand. De motor heeft het al, dus niet nog eens ophalen.
                using (var _ = await Ask("Page.enable", new { }))
                using (var tree = await Ask("Page.getFrameTree", new { }))
                {
                    var frame = tree.RootElement.GetProperty("frameTree").GetProperty("frame");
                    using var answer = await Ask("Page.getResourceContent", new { frameId = frame.GetProperty("id").GetString(), url = frame.GetProperty("url").GetString() });
                    var content = answer.RootElement.GetProperty("content").GetString()!;
                    data = answer.RootElement.GetProperty("base64Encoded").GetBoolean() ? Convert.FromBase64String(content) : System.Text.Encoding.UTF8.GetBytes(content);
                }
                break;
        }
        return (new MemoryStream(data), note);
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

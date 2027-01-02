using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

// Bestanden openen: pdf bewerken, en Office-bestanden via LibreOffice.
public partial class MainWindow
{
    private OfficeSuite? _officeSuite;
    private OfficeSuite Office => _officeSuite ??= new OfficeSuite(HomeFolder);
    private OfficeTab? _zeta;
    private OfficeTab Zeta => _zeta ??= MakeZeta();
    private static OfficeTab MakeZeta() { var zeta = new OfficeTab(HomeFolder); DocPage.OfficeFile = zeta.Find; return zeta; }
    private readonly Dictionary<string, FileSystemWatcher> _officeFiles = new(StringComparer.OrdinalIgnoreCase);

    private const string FileFilter = "All files|*.*|Pdf|*.pdf|Word, Excel, PowerPoint, OpenDocument|*.doc;*.docx;*.odt;*.rtf;*.xls;*.xlsx;*.ods;*.ppt;*.pptx;*.odp|Images|*.png;*.jpg;*.jpeg;*.gif;*.webp;*.bmp;*.svg;*.heic;*.heif;*.tif;*.tiff;*.dng;*.cr2;*.cr3;*.nef;*.arw;*.orf;*.rw2;*.raf|Archives|*.zip;*.7z;*.rar;*.tar;*.gz;*.tgz;*.bz2;*.xz|3D models|*.stl;*.3mf;*.obj;*.ply;*.glb;*.gcode|Video and music|*.mp4;*.m4v;*.webm;*.mov;*.mkv;*.avi;*.mp3;*.m4a;*.ogg;*.wav;*.flac";

    private async void AskOpenFile()
    {
        var dialog = new OpenFileDialog { Title = "Open file", Filter = FileFilter, Multiselect = true };
        if (dialog.ShowDialog(this) != true) return;
        foreach (var file in dialog.FileNames) await OpenLocalAsync(file);
    }

    /// <summary>Een bestand van de pc openen, met de lezers van FreeW3.</summary>
    private async Task OpenLocalAsync(string path)
    {
        if (OpenRequest.Address(path) is { } url) { await OpenTabAsync(url); return; } // Pdf, Office en webpagina's, ook langs de adresbalk.
        try
        {
            var kind = Recognise(Path.GetFileName(path), () => File.OpenRead(path));
            if (kind is FileKind.Program or FileKind.Unknown) { StatusText.Text = $"FreeW3 cannot show {Path.GetFileName(path)}."; return; }
            if (new FileInfo(path).Length > 1_500_000_000)
            {
                // Te groot voor het geheugen: langs de container, die leest in stukken.
                await using var data = File.OpenRead(path);
                StatusText.Text = $"Putting {Path.GetFileName(path)} into FreeW3…";
                await OpenStoredAsync(await Files.AddAsync(data, Path.GetFileName(path), "this PC"));
                return;
            }
            var document = new OpenDocument(Path.GetFileName(path), await File.ReadAllBytesAsync(path)) { Kind = kind, Target = path, Folder = Path.GetDirectoryName(path) };
            if (kind == FileKind.Torrent) { await AddTorrentAsync("", await File.ReadAllBytesAsync(path)); return; }
            if (kind == FileKind.Media && GoesToVlc(path)) { await PlayAsync(document); return; }
            await OpenTabAsync(DocPage.Add(document));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = $"Could not open: {ex.Message}"; }
    }

    /// <summary>Het soort, en bij twijfel een blik op het begin van het bestand.</summary>
    private static FileKind Recognise(string name, Func<Stream> open)
    {
        var kind = FileKinds.Of(name);
        if (kind != FileKind.Unknown && !name.EndsWith(".ts", StringComparison.OrdinalIgnoreCase)) return kind;
        var start = new byte[4096];
        using var data = open();
        int count = data.ReadAtLeast(start, start.Length, false);
        return DocPage.IsPdf(start[..count]) ? FileKind.Pdf : FileKinds.LooksLikeText(start.AsSpan(0, count)) ? FileKind.Text : kind;
    }

    /// <summary>Een pdf of Office-bestand van de pc gaat naar de eigen lezer in plaats van naar die van Edge.</summary>
    private bool TakesOver(BrowserTab tab, CoreWebView2 core, CoreWebView2NavigationStartingEventArgs args)
    {
        if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri) || !uri.IsFile) return false;
        var kind = FileKinds.Of(uri.LocalPath);
        if (kind is not (FileKind.Pdf or FileKind.Office)) return false;
        args.Cancel = tab.TakenOver = true;
        Dispatcher.InvokeAsync(() => kind == FileKind.Office ? OpenOfficeAsync(tab, uri.LocalPath, null) : OpenPdfAsync(tab, uri.LocalPath));
        return true;
    }

    private async Task OpenPdfAsync(BrowserTab tab, string path)
    {
        try
        {
            var data = await File.ReadAllBytesAsync(path);
            if (!DocPage.IsPdf(data)) throw new InvalidDataException("this is not a pdf");
            Show(tab, new OpenDocument(Path.GetFileName(path), data) { Target = path, Folder = Path.GetDirectoryName(path) });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { StatusText.Text = $"Could not open: {ex.Message}"; tab.Title = Path.GetFileName(path); }
    }

    private void Show(BrowserTab tab, OpenDocument document)
    {
        var url = DocPage.Add(document);
        if (tab.IsClosed || tab.Core is not { } core) return;
        tab.Title = document.OfficeName ?? document.Name;
        core.Navigate(url);
    }

    private static void ServeDocument(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            var range = e.Request.Headers.Contains("Range") ? e.Request.Headers.GetHeader("Range") : null;
            var (content, status, headers) = DocPage.Get(e.Request.Uri, range);
            if (e.Request.Method == "HEAD") { content?.Dispose(); content = null; }
            e.Response = core.Environment.CreateWebResourceResponse(content, status, status switch { 200 => "OK", 206 => "Partial Content", _ => "Not Found" }, headers);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Security.Cryptography.CryptographicException) { e.Response = core.Environment.CreateWebResourceResponse(null, 500, "Error", ""); }
    }

    // ---- Office ----

    private async Task OpenOfficeAsync(BrowserTab tab, string? path, StoredFile? stored)
    {
        var name = stored?.Name ?? Path.GetFileName(path!);
        tab.Title = name;
        if (Zeta.Program is not null)
        {
            try { Show(tab, stored is not null ? new OpenDocument(Files, stored) : new OpenDocument(name, await File.ReadAllBytesAsync(path!)) { Target = path, Folder = Path.GetDirectoryName(path) }); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = $"Could not open: {ex.Message}"; }
            return;
        }
        if (Office.Program is null)
        {
            await NeedAsync(Zeta, name, async () => { if (stored is not null) await OpenStoredAsync(stored); else if (await OpenTabAsync(null) is { } again) await OpenOfficeAsync(again, path, null); }, stored);
            if (!tab.IsClosed && _tab != tab) await CloseTabAsync(tab);
            return;
        }
        StatusText.Text = $"Converting {name}…";
        string? copy = null;
        try
        {
            // LibreOffice kan niet in de container kijken: het krijgt even een leesbare kopie, die meteen weer weggaat.
            if (stored is not null) copy = await TakeOutAsync(stored);
            var data = await Office.ConvertAsync(copy ?? path!, "pdf", default);
            if (tab.IsClosed) return;
            Show(tab, new OpenDocument(Path.ChangeExtension(name, ".pdf"), data) { Office = path, OfficeStored = stored, Folder = path is null ? null : Path.GetDirectoryName(path) });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or TimeoutException or System.ComponentModel.Win32Exception)
        {
            StatusText.Text = $"Could not open: {ex.Message}";
        }
        finally { if (copy is not null) PutAway(copy); }
    }

    private async void EditOffice(string? path, StoredFile? stored)
    {
        try
        {
            var file = path ?? await TakeOutAsync(stored!);
            Office.Edit(file);
            Follow(file, stored);
            StatusText.Text = stored is null ? "Edit and save in LibreOffice; this tab follows by itself."
                : "Edit and save in LibreOffice; FreeW3 picks up every saved version. While LibreOffice is open, a readable copy is in FreeW3's folder.";
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException) { StatusText.Text = $"Could not start LibreOffice: {ex.Message}"; }
    }

    /// <summary>Na elke keer bewaren vernieuwt het tabblad, en de container krijgt de nieuwe versie.</summary>
    private void Follow(string path, StoredFile? stored)
    {
        if (_officeFiles.ContainsKey(path)) return;
        var watcher = new FileSystemWatcher(Path.GetDirectoryName(path)!, Path.GetFileName(path)) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
        int turn = 0;
        void Changed() => Dispatcher.InvokeAsync(async () =>
        {
            int mine = ++turn;
            await Task.Delay(1500); // LibreOffice schrijft in stappen.
            if (mine != turn || !File.Exists(path)) return;
            try
            {
                if (stored is not null)
                {
                    await using var data = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    if (data.Length == 0) return;
                    await Files.ReplaceAsync(stored, data);
                }
            }
            catch (IOException) { Changed(); return; } // Nog bezig met schrijven.
            foreach (var tab in AllTabs.Where(t => DocPage.Of(t.Core?.Source) is { } d && (stored is null ? string.Equals(d.Office, path, StringComparison.OrdinalIgnoreCase) : d.OfficeStored == stored)).ToList())
                await OpenOfficeAsync(tab, stored is null ? path : null, stored);
        });
        watcher.Changed += (_, _) => Changed();
        watcher.Created += (_, _) => Changed();
        watcher.Renamed += (_, _) => Changed();
        watcher.EnableRaisingEvents = true;
        _officeFiles[path] = watcher;
    }

    private async Task OpenComponentsAsync()
    {
        if (OnlyMain("Components")) return;
        if (AllTabs.FirstOrDefault(t => t.Inner is ComponentsPage { Waiting: null }) is { } open) { await ShowTabAsync(open); return; }
        await OpenInnerAsync(new ComponentsPage([Zeta, Office, Vlc, Tor, .. Isolated.Version is null ? (Component[])[] : [Isolated]], ComponentHttp, ComponentsChanged), "Components");
    }

    private ExtrasWindow? _extras;

    /// <summary>Haalt op wat in het installatieprogramma aangevinkt is, in een klein venster naast de startpagina. Sluit je FreeW3 intussen, dan gaat het de volgende keer verder.</summary>
    private void AddChosen(SetupChoice choice)
    {
        var wanted = choice.Wanted(_settings.ExtrasDone);
        Component[] missing = [.. new Component[] { Zeta, Vlc, Office, Tor }.Where(c => wanted.Contains(c.Name) && c.Program is null)];
        if (missing.Length == 0) { Done(); return; }
        _extras = new ExtrasWindow(missing, ComponentHttp, ComponentsChanged, () => _ = OpenComponentsAsync()) { Owner = this };
        _extras.Closed += (_, _) => _extras = null;
        _extras.Show();
        _ = AddAsync(_extras);

        void Done()
        {
            if (choice.Picked.Length == 0 || choice.Picked == _settings.ExtrasDone) return;
            _settings.ExtrasDone = choice.Picked;
            _settings.Save();
        }
        async Task AddAsync(ExtrasWindow window) { if (await window.AddAsync()) Done(); }
    }

    // ---- Bewaren ----

    /// <summary>De pdf-lezer geeft het nieuwe bestand door. Jij kiest de eerste keer zelf waar het komt.</summary>
    private async void SaveDocument(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var url = new Uri(e.Request.Uri);
        var deferral = e.GetDeferral();
        object answer = new { ok = false, fout = "" };
        try
        {
            if (DocPage.Of(e.Request.Uri) is not { } document || e.Request.Content is not { } content) throw new InvalidDataException("The document is no longer available.");
            using var copy = new MemoryStream();
            content.CopyTo(copy);
            var data = copy.ToArray();
            await System.Windows.Threading.Dispatcher.Yield(); // Een dialoogvenster mag niet in de event zelf open.
            var query = url.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => p.Length > 1 ? Uri.UnescapeDataString(p[1]) : "");
            bool own = query.GetValueOrDefault("eigen") == "1";
            if (query.GetValueOrDefault("uit") == "1")
            {
                // Uit een archief gehaald: versleuteld in Files, en dan open.
                if (document.Kind != FileKind.Zip) throw new InvalidDataException("This is not an archive.");
                var taken = await Files.AddAsync(new MemoryStream(data), query.GetValueOrDefault("naam") ?? "file", "from " + document.Name);
                _ = Dispatcher.InvokeAsync(() => OpenStoredAsync(taken));
                answer = new { ok = true, fout = "" };
            }
            else
            answer = await SaveAsync(document, data, query.GetValueOrDefault("naam") ?? document.Name, own) ? new { ok = true, fout = "" } : answer;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { answer = new { ok = false, fout = $"Could not save: {ex.Message}" }; }
        e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(answer)), 200, "OK", "Content-Type: application/json\r\nCache-Control: no-store");
        deferral.Complete();
    }

    private async Task<bool> SaveAsync(OpenDocument document, byte[] data, string name, bool own)
    {
        name = FileKinds.CleanName(name);
        if (!own && document.Kind == FileKind.Pdf && name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) name = Path.GetFileNameWithoutExtension(name) + "-part.pdf";
        if (document.Paint && own && (document.Stored is not null || _settings.Container && document.Target is null))
        {
            // De eerste keer een nieuw bestand, daarna steeds datzelfde. Het origineel blijft bestaan.
            if (document.Copy is { } copy && Path.GetExtension(copy.File.Name) == Path.GetExtension(name)) await Files.ReplaceAsync(copy.File, new MemoryStream(data));
            else document.Copy = (Files, await Files.AddAsync(new MemoryStream(data), name, document.Name));
            StatusText.Text = $"Saved in FreeW3: {document.LoadedName}. You find it in Files.";
            return true;
        }
        // Wat uit de container komt, blijft erin. Met de container aan geldt dat ook voor wat van het web komt.
        if (document.Stored is { } stored && own)
        {
            await Files.ReplaceAsync(stored, new MemoryStream(data));
            StatusText.Text = $"Saved in FreeW3: {stored.Name}";
            return true;
        }
        if (_settings.Container && document.Target is null)
        {
            var added = await Files.AddAsync(new MemoryStream(data), name, document.Name);
            StatusText.Text = $"Saved in FreeW3: {added.Name}. You find it in Files.";
            return true;
        }
        var target = own && document.Confirmed ? document.Target : null;
        if (target is null)
        {
            bool pdf = name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
            var dialog = new SaveFileDialog { Title = own && pdf ? "Save pdf" : "Save file", OverwritePrompt = true, DefaultExt = Path.GetExtension(name), Filter = pdf ? "Pdf|*.pdf" : "All files|*.*", FileName = name };
            if (Directory.Exists(document.Folder)) dialog.InitialDirectory = document.Folder;
            if (dialog.ShowDialog(this) != true) return false;
            target = dialog.FileName;
        }
        DocPage.Write(target, data);
        StatusText.Text = $"Saved: {target}";
        if (!own) return true;
        document.Replace(data);
        (document.Target, document.Folder, document.Name, document.Confirmed) = (target, Path.GetDirectoryName(target), Path.GetFileName(target), true);
        foreach (var tab in AllTabs) if (DocPage.Of(tab.Core?.Source) == document) tab.Title = document.Name;
        if (DocPage.Of(_tab?.Core?.Source) == document) ShowAddress(_tab!.Core!.Source);
        return true;
    }

    private void OnDocumentMessage(BrowserTab tab, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (!DocPage.Is(args.Source) || args.WebMessageAsJson.Length > 200_000) return;
        try
        {
            using var json = JsonDocument.Parse(args.WebMessageAsJson);
            var root = json.RootElement;
            string Text(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
            int Number(string name) => root.TryGetProperty(name, out var v) && v.TryGetInt32(out int n) ? n : 0;
            if (root.ValueKind != JsonValueKind.Object || DocPage.Of(args.Source) is not { } document) return;
            switch (Text("pdf"))
            {
                case "gewijzigd": tab.Unsaved = root.TryGetProperty("waarde", out var value) && value.ValueKind == JsonValueKind.True; break;
                case "zip": int entry = Number("nummer"); Dispatcher.InvokeAsync(() => OpenFromZipAsync(document, entry)); break;
                case "beeld": int step = Number("stap"); Dispatcher.InvokeAsync(() => OtherPicture(tab, document, step)); break;
                case "lagen": Dispatcher.InvokeAsync(() => OpenLayersAsync(document)); break;
                case "ai":
                    var text = Text("tekst");
                    Dispatcher.InvokeAsync(() => AskAi("file", AiQuestion.BuildFileText(document.Name, text)));
                    break;
                case "vlc": Dispatcher.InvokeAsync(() => PlayAsync(document)); break;
                case "media": Dispatcher.InvokeAsync(() => BrowserCannotPlayAsync(tab, document)); break;
            }
        }
        catch (JsonException) { }
    }

    /// <summary>Dezelfde foto in miniPaint, in een eigen tabblad.</summary>
    private async Task OpenLayersAsync(OpenDocument document)
    {
        if (document.Kind != FileKind.Image || document.Paint) return;
        try
        {
            OpenDocument copy;
            if (document.Stored is { } stored) copy = new OpenDocument(Files, stored) { Paint = true };
            else
            {
                using var data = new MemoryStream();
                using (var from = document.Open()) await from.CopyToAsync(data);
                copy = new OpenDocument(document.Name, data.ToArray()) { Paint = true, Target = document.Target, Folder = document.Folder };
            }
            if (await OpenTabAsync(null) is { } tab) Show(tab, copy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { StatusText.Text = $"Could not open: {ex.Message}"; }
    }

    /// <summary>Heb je VLC, dan neemt die het vanzelf over. Anders staat er een knop.</summary>
    private async Task BrowserCannotPlayAsync(BrowserTab tab, OpenDocument document)
    {
        tab.NeedsVlc = true;
        ShowDocBar();
        StatusText.Text = "The browser does not know this format, or only partly.";
        if (Vlc.Program is null) return;
        await PlayAsync(document);
        if (!tab.IsClosed && _tab != tab) await CloseTabAsync(tab);
    }

    /// <returns>true als er niets te verliezen is, of als je dat goed vindt.</returns>
    private bool MayLose(IEnumerable<BrowserTab> tabs)
    {
        var names = tabs.Where(t => t.Unsaved && !t.IsClosed).Select(t => t.Title).ToList();
        if (names.Count == 0) return true;
        if (_asking) return false; // De vraag staat al open.
        _asking = true;
        try { return MessageBox.Show(this, $"Your changes have not been saved yet:\n\n{string.Join("\n", names)}\n\nContinue anyway? They will be lost.", "Not saved", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes; }
        finally { _asking = false; }
    }

    private bool _asking;

    // ---- Balk boven een pdf of Office-bestand ----

    private void ShowDocBar()
    {
        DocBar.Visibility = Visibility.Collapsed;
        if (_tab is not { Inner: null, Core: { } core } tab) return;
        DocButtons.Children.Clear();
        void Add(string id, string text, Action action)
        {
            var button = new Button { Content = text, Height = 28, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(8, 0, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetAutomationId(button, id);
            button.Click += (_, _) => action();
            DocButtons.Children.Add(button);
        }
        if (DocPage.Of(core.Source) is { OfficeName: { } office } document)
        {
            DocText.Text = $"{office}, converted by LibreOffice for reading.";
            // LibreOffice werkt op een leesbaar bestand; dat hoort niet bij iets uit de container.
            if (document.Office is { } path) Add("DocEdit", "Edit in LibreOffice", () => EditOffice(path, null));
            else DocText.Text += " To edit it in this tab, add ZetaOffice in Components.";
        }
        else if (tab.NeedsVlc && DocPage.Of(core.Source) is { Kind: FileKind.Media } media)
        {
            DocText.Text = "The browser cannot fully play this file.";
            Add("DocEdit", Vlc.Program is null ? "Add VLC" : "Play with VLC", () => _ = PlayAsync(media));
        }
        else if (IsWebUri(core.Source) && !StartPage.Is(core.Source) && tab.Answer?.Get("Content-Type").StartsWith("application/pdf", StringComparison.OrdinalIgnoreCase) == true)
        {
            DocText.Text = "This is a pdf from the web.";
            Add("DocEdit", "Edit", () => _ = EditWebPdfAsync(tab, core));
        }
        else return;
        DocBar.Visibility = Visibility.Visible;
    }

    /// <summary>Haalt de pdf nog eens op vanuit de pagina zelf, dus met dezelfde aanmelding, en opent hem in de eigen lezer.</summary>
    private async Task EditWebPdfAsync(BrowserTab tab, CoreWebView2 core)
    {
        const int Part = 3_000_000;
        StatusText.Text = "Fetching pdf…";
        try
        {
            async Task<JsonElement> Run(string script)
            {
                var result = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new { expression = script, awaitPromise = true, returnByValue = true }));
                using var json = JsonDocument.Parse(result);
                if (json.RootElement.TryGetProperty("exceptionDetails", out _)) throw new InvalidDataException("the site does not give the pdf a second time. Download it and open it with Ctrl+O");
                return json.RootElement.GetProperty("result").GetProperty("value").Clone();
            }
            var size = (await Run("(async()=>{const r=await fetch(location.href,{credentials:'include',cache:'force-cache'});if(!r.ok)throw 0;window.__fw3=new Uint8Array(await r.arrayBuffer());return window.__fw3.length})()")).GetDouble();
            if (size > 300_000_000) throw new InvalidDataException("the pdf is too large");
            var data = new MemoryStream();
            for (long from = 0; from < size; from += Part)
                data.Write(Convert.FromBase64String((await Run(string.Create(CultureInfo.InvariantCulture, $"(()=>{{let s='';const d=window.__fw3.subarray({from},{from + Part});for(let i=0;i<d.length;i+=32768)s+=String.fromCharCode.apply(null,d.subarray(i,i+32768));return btoa(s)}})()"))).GetString()!));
            await Run("(delete window.__fw3,0)");
            if (!DocPage.IsPdf(data.ToArray())) throw new InvalidDataException("the site did not return a pdf");
            var name = Uri.UnescapeDataString(Path.GetFileName(new Uri(core.Source).AbsolutePath));
            if (!name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) name = "document.pdf";
            await OpenTabAsync(DocPage.Add(new OpenDocument(name, data.ToArray())));
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or JsonException or KeyNotFoundException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            StatusText.Text = $"Could not edit: {ex.Message}.";
        }
    }
}

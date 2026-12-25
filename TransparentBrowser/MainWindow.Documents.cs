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
    private OfficeSuite Office => _officeSuite ??= new OfficeSuite(DataFolder);
    private readonly Dictionary<string, FileSystemWatcher> _officeFiles = new(StringComparer.OrdinalIgnoreCase);

    private const string FileFilter = "Alle bestanden|*.*|Pdf|*.pdf|Word, Excel, PowerPoint, OpenDocument|*.doc;*.docx;*.odt;*.rtf;*.xls;*.xlsx;*.ods;*.ppt;*.pptx;*.odp|Beelden|*.png;*.jpg;*.jpeg;*.gif;*.webp;*.bmp;*.svg|Video en muziek|*.mp4;*.m4v;*.webm;*.mov;*.mkv;*.avi;*.mp3;*.m4a;*.ogg;*.wav;*.flac";

    private async void AskOpenFile()
    {
        var dialog = new OpenFileDialog { Title = "Bestand openen", Filter = FileFilter, Multiselect = true };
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
            if (kind is FileKind.Program or FileKind.Unknown) { StatusText.Text = $"{Path.GetFileName(path)} kan FreeW3 niet tonen."; return; }
            if (new FileInfo(path).Length > 1_500_000_000)
            {
                // Te groot voor het geheugen: langs de container, die leest in stukken.
                await using var data = File.OpenRead(path);
                StatusText.Text = $"{Path.GetFileName(path)} in FreeW3 zetten…";
                await OpenStoredAsync(await Files.AddAsync(data, Path.GetFileName(path), "deze pc"));
                return;
            }
            var document = new OpenDocument(Path.GetFileName(path), await File.ReadAllBytesAsync(path)) { Kind = kind, Target = path, Folder = Path.GetDirectoryName(path) };
            if (kind == FileKind.Torrent) { await AddTorrentAsync("", await File.ReadAllBytesAsync(path)); return; }
            if (kind == FileKind.Media && NeedsVlc(path)) { await PlayAsync(document); return; }
            await OpenTabAsync(DocPage.Add(document));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = $"Openen lukte niet: {ex.Message}"; }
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
            if (!DocPage.IsPdf(data)) throw new InvalidDataException("dit is geen pdf");
            Show(tab, new OpenDocument(Path.GetFileName(path), data) { Target = path, Folder = Path.GetDirectoryName(path) });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { StatusText.Text = $"Openen lukte niet: {ex.Message}"; tab.Title = Path.GetFileName(path); }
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
        if (Office.Program is null)
        {
            StatusText.Text = $"Om {name} te openen, heeft FreeW3 LibreOffice nodig. Klik op Toevoegen en open het bestand daarna opnieuw.";
            await OpenComponentsAsync();
            return;
        }
        StatusText.Text = $"{name} omzetten…";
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
            StatusText.Text = $"Openen lukte niet: {ex.Message}";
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
            StatusText.Text = stored is null ? "Bewerk en bewaar in LibreOffice; dit tabblad volgt vanzelf."
                : "Bewerk en bewaar in LibreOffice; FreeW3 neemt elke bewaarde versie over. Zolang LibreOffice open is, staat er een leesbare kopie in de map van FreeW3.";
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException) { StatusText.Text = $"LibreOffice starten lukte niet: {ex.Message}"; }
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
        if (AllTabs.FirstOrDefault(t => t.Inner is ComponentsPage) is { } open) { await ShowTabAsync(open); return; }
        await OpenInnerAsync(new ComponentsPage([Office, Vlc], () => _settings.VpnEnabled && _route is null ? null : VpnRoute.CreateHttpClient(_route), ShowDocBar), "Onderdelen");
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
            if (DocPage.Of(e.Request.Uri) is not { } document || e.Request.Content is not { } content) throw new InvalidDataException("Het document is niet meer beschikbaar.");
            using var copy = new MemoryStream();
            content.CopyTo(copy);
            var data = copy.ToArray();
            await System.Windows.Threading.Dispatcher.Yield(); // Een dialoogvenster mag niet in de event zelf open.
            var query = url.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => p.Length > 1 ? Uri.UnescapeDataString(p[1]) : "");
            bool own = query.GetValueOrDefault("eigen") == "1";
            answer = await SaveAsync(document, data, query.GetValueOrDefault("naam") ?? document.Name, own) ? new { ok = true, fout = "" } : answer;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { answer = new { ok = false, fout = $"Bewaren lukte niet: {ex.Message}" }; }
        e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(answer)), 200, "OK", "Content-Type: application/json\r\nCache-Control: no-store");
        deferral.Complete();
    }

    private async Task<bool> SaveAsync(OpenDocument document, byte[] data, string name, bool own)
    {
        name = FileKinds.CleanName(name);
        if (!own && document.Kind == FileKind.Pdf && name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) name = Path.GetFileNameWithoutExtension(name) + "-deel.pdf";
        // Wat uit de container komt, blijft erin. Met de container aan geldt dat ook voor wat van het web komt.
        if (document.Stored is { } stored && own)
        {
            await Files.ReplaceAsync(stored, new MemoryStream(data));
            StatusText.Text = $"Bewaard in FreeW3: {stored.Name}";
            return true;
        }
        if (_settings.Container && document.Target is null)
        {
            var added = await Files.AddAsync(new MemoryStream(data), name, document.Name);
            StatusText.Text = $"Bewaard in FreeW3: {added.Name}. Je vindt het bij Bestanden.";
            return true;
        }
        var target = own && document.Confirmed ? document.Target : null;
        if (target is null)
        {
            bool pdf = name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
            var dialog = new SaveFileDialog { Title = own && pdf ? "Pdf bewaren" : "Bestand bewaren", OverwritePrompt = true, DefaultExt = Path.GetExtension(name), Filter = pdf ? "Pdf|*.pdf" : "Alle bestanden|*.*", FileName = name };
            if (Directory.Exists(document.Folder)) dialog.InitialDirectory = document.Folder;
            if (dialog.ShowDialog(this) != true) return false;
            target = dialog.FileName;
        }
        DocPage.Write(target, data);
        StatusText.Text = $"Bewaard: {target}";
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
                case "claude":
                    var text = Text("tekst");
                    Dispatcher.InvokeAsync(() => FillClaude($"Leg in gewone taal uit wat dit bestand ({document.Name}) doet. Zeg het duidelijk als er iets gevaarlijks of verdachts in staat.\n\n```\n{text}\n```", null));
                    break;
                case "media": Dispatcher.InvokeAsync(() => { tab.NeedsVlc = true; ShowDocBar(); StatusText.Text = "Dit formaat kent de browser niet of maar half."; }); break;
            }
        }
        catch (JsonException) { }
    }

    /// <returns>true als er niets te verliezen is, of als je dat goed vindt.</returns>
    private bool MayLose(IEnumerable<BrowserTab> tabs)
    {
        var names = tabs.Where(t => t.Unsaved && !t.IsClosed).Select(t => t.Title).ToList();
        if (names.Count == 0) return true;
        if (_asking) return false; // De vraag staat al open.
        _asking = true;
        try { return MessageBox.Show(this, $"Je wijzigingen zijn nog niet bewaard:\n\n{string.Join("\n", names)}\n\nToch doorgaan? Dan zijn ze weg.", "Niet bewaard", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes; }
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
            DocText.Text = $"{office}, om te lezen omgezet door LibreOffice.";
            // LibreOffice werkt op een leesbaar bestand; dat hoort niet bij iets uit de container.
            if (document.Office is { } path) Add("DocEdit", "Bewerken in LibreOffice", () => EditOffice(path, null));
            else DocText.Text += " Bewerken kan niet: dan zou het leesbaar op schijf staan. Exporteer het eerst als je dat wel wilt.";
        }
        else if (tab.NeedsVlc && DocPage.Of(core.Source) is { Kind: FileKind.Media } media)
        {
            DocText.Text = "De browser kan dit bestand niet volledig afspelen.";
            Add("DocEdit", Vlc.Program is null ? "VLC toevoegen" : "Afspelen met VLC", () => _ = PlayAsync(media));
        }
        else if (IsWebUri(core.Source) && !StartPage.Is(core.Source) && tab.Answer?.Get("Content-Type").StartsWith("application/pdf", StringComparison.OrdinalIgnoreCase) == true)
        {
            DocText.Text = "Dit is een pdf van het web.";
            Add("DocEdit", "Bewerken", () => _ = EditWebPdfAsync(tab, core));
        }
        else return;
        DocBar.Visibility = Visibility.Visible;
    }

    /// <summary>Haalt de pdf nog eens op vanuit de pagina zelf, dus met dezelfde aanmelding, en opent hem in de eigen lezer.</summary>
    private async Task EditWebPdfAsync(BrowserTab tab, CoreWebView2 core)
    {
        const int Part = 3_000_000;
        StatusText.Text = "Pdf ophalen…";
        try
        {
            async Task<JsonElement> Run(string script)
            {
                var result = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new { expression = script, awaitPromise = true, returnByValue = true }));
                using var json = JsonDocument.Parse(result);
                if (json.RootElement.TryGetProperty("exceptionDetails", out _)) throw new InvalidDataException("de site geeft de pdf geen tweede keer. Download hem en open hem met Ctrl+O");
                return json.RootElement.GetProperty("result").GetProperty("value").Clone();
            }
            var size = (await Run("(async()=>{const r=await fetch(location.href,{credentials:'include',cache:'force-cache'});if(!r.ok)throw 0;window.__fw3=new Uint8Array(await r.arrayBuffer());return window.__fw3.length})()")).GetDouble();
            if (size > 300_000_000) throw new InvalidDataException("de pdf is te groot");
            var data = new MemoryStream();
            for (long from = 0; from < size; from += Part)
                data.Write(Convert.FromBase64String((await Run(string.Create(CultureInfo.InvariantCulture, $"(()=>{{let s='';const d=window.__fw3.subarray({from},{from + Part});for(let i=0;i<d.length;i+=32768)s+=String.fromCharCode.apply(null,d.subarray(i,i+32768));return btoa(s)}})()"))).GetString()!));
            await Run("(delete window.__fw3,0)");
            if (!DocPage.IsPdf(data.ToArray())) throw new InvalidDataException("de site gaf geen pdf terug");
            var name = Uri.UnescapeDataString(Path.GetFileName(new Uri(core.Source).AbsolutePath));
            if (!name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) name = "document.pdf";
            await OpenTabAsync(DocPage.Add(new OpenDocument(name, data.ToArray())));
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or JsonException or KeyNotFoundException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            StatusText.Text = $"Bewerken lukte niet: {ex.Message}.";
        }
    }
}

using Microsoft.Web.WebView2.Core;
using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;

namespace TransparentBrowser;

public partial class MainWindow : Window
{
    private const int MaxBodyBytes = 1024 * 1024;
    private readonly ObservableCollection<TrafficEntry> _traffic = new();
    /// <summary>De map van FreeW3 zelf. Onderdelen en filterlijsten staan altijd daar, ook voor een VPN-venster.</summary>
    internal static readonly string HomeFolder = FindDataFolder();
    /// <summary>Hier komt wat dit venster bewaart. Voor een VPN-venster is dat een tijdelijke map.</summary>
    internal static readonly string DataFolder = VpnChild.Start is { } window ? Path.Combine(HomeFolder, VpnChild.Folders, window.Folder) : HomeFolder;

    /// <summary>Wie van Transparent Browser komt, houdt zijn map: extensies en aanmeldingen hangen aan die plaats vast.</summary>
    private static string FindDataFolder()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string now = Path.Combine(root, "FreeW3"), old = Path.Combine(root, "TransparentBrowser");
        return !Directory.Exists(now) && File.Exists(Path.Combine(old, "settings.json")) ? old : now;
    }

    private readonly PermissionStore _permissions = new(Path.Combine(DataFolder, "permissions.json"));
    private readonly SemaphoreSlim _promptGate = new(1, 1); // Eén toestemmingsvenster tegelijk.
    private bool _strictMode; // Pro Mode: alles meelezen.
    private bool _stepping;   // Stap voor stap: elk verzoek wacht op jou.
    private bool _closing;
    private bool _leaving; // Bezig met wissen en sluiten: niets meer vragen.
    private ConsentWindow? _consent;
    private BrowserTab? _consentTab;

    public MainWindow()
    {
        Theme.Apply(_settings.Theme);
        InitializeComponent();
        Title = $"FreeW3 Browser beta {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}";
        StartLog();
        try { ScriptLibrary.Shared = new ScriptLibrary(Path.Combine(AppContext.BaseDirectory, "adblock")); }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or KeyNotFoundException or UnauthorizedAccessException) { Log.Error(Log.Problem, $"The scripts of the ad blocker cannot be read: {ex.Message}"); }
        StartTrafficView();
        TabList.ItemsSource = _tabs;
        ShowButtons();
        ShowShortcuts();
        StartHistory();
        StartLock();
        AiChanged();
        EmptyWorkFolder();
        _downloadBarTimer.Tick += (_, _) => HideDownloadBar();
        _activeTimer.Tick += (_, _) => WatchActive();
        ActiveList.ItemsSource = _active;
        StartPage.OwnImage = Path.Combine(HomeFolder, "startpagina", "achtergrond.jpg");
        if (InVpnWindow) StartAsVpnWindow(); else SweepVpnWindows();
        StartSleeping();
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        Closed += (_, _) =>
        {
            _closing = true;
            EndExpertSession();
            _trafficWindow?.Close();
            foreach (var tab in AllTabs.ToList())
            {
                tab.Shut();
                tab.Page?.Stop();
                StopInner(tab);
                tab.View?.Dispose();
            }
            foreach (var tab in _lingering) tab.View?.Dispose();
            SaveHistory();
            _tunnel?.Dispose();
            _torrentTimer.Stop();
            _torrents?.Dispose();
            foreach (var watcher in _officeFiles.Values) watcher.Dispose();
            EmptyWorkFolder();
            Log.Info(Log.Stopped, "FreeW3 closed.");
        };
    }

    private void Consent_Click(object sender, RoutedEventArgs e) => _consent?.BringBack();

    private void GoButton_Click(object sender, RoutedEventArgs e) => Navigate(AddressBox.Text);

    private void ToggleStrictMode_Click(object sender, RoutedEventArgs e) => SetExpert(!_strictMode);

    /// <summary>De browser start zoals je hem achterliet: Basic of Pro.</summary>
    private void ResumeMode()
    {
        _strictMode = _settings.ProMode;
        if (_strictMode) StartExpertSession();
        ShowButtons();
        ShowTraffic();
    }

    /// <summary>Pro begint meelezend: alles gaat door en is in detail te zien. Stap voor stap zet je daarna zelf aan.</summary>
    private void SetExpert(bool on)
    {
        if (!on) SetStepping(false);
        _strictMode = _settings.ProMode = on;
        _settings.Save();
        if (on) StartExpertSession(); else EndExpertSession();
        ShowButtons();
        ShowTraffic();
        FollowPlaces();
        SendStartState();
        StatusText.Text = on
            ? "Pro Mode on: you read everything along, requests go through. Click 'Step by step' to decide on every request yourself."
            : "Basic: requests go through automatically. Ads and remembered blocks stay blocked.";
    }

    private void Step_Click(object sender, RoutedEventArgs e) => SetStepping(!_stepping);

    private void SetStepping(bool on)
    {
        if (_stepping == on) return;
        _stepping = on;
        if (!on) _consent?.Allow(); // Wat nu nog wacht, gaat door.
        ShowButtons();
        SendStartState();
        StatusText.Text = on ? "Step by step: every request waits until you allow, edit or block it." : "Step by step off: requests go through and you read them along.";
    }

    private void AddressBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Navigate(AddressBox.Text);
    }

    /// <summary>Er ging iets onverwachts mis, maar alles staat nog open.</summary>
    public void Stumbled() => StatusText.Text = "Something went wrong and that action stopped. Everything you have open is still here. Save your work; the details are in the log.";

    private static bool IsWebUri(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private async void Core_WebResourceRequested(BrowserTab tab, CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (tab.IsClosed)
        {
            // Een gesloten pagina die alleen nog voor haar download bestaat, mag zelf niets meer ophalen.
            if (_lingering.Contains(tab)) e.Response = core.Environment.CreateWebResourceResponse(null, 403, "Closed", "");
            return;
        }
        if (StartPage.Is(e.Request.Uri))
        {
            if (DocPage.Is(e.Request.Uri) && e.Request.Method == "POST") { SaveDocument(core, e); return; }
            if (DocPage.Is(e.Request.Uri)) { ServeDocument(core, e); return; }
            var (content, headers) = StartPage.Get(e.Request.Uri);
            e.Response = core.Environment.CreateWebResourceResponse(content, content is null ? 404 : 200, content is null ? "Not Found" : "OK", headers);
            return;
        }
        var method = e.Request.Method.ToUpperInvariant();
        var context = e.ResourceContext.ToString();
        var uriText = e.Request.Uri;
        var shownUrl = Redactor.Url(uriText);

        if (!Uri.TryCreate(uriText, UriKind.Absolute, out var uri))
        {
            Block(core, e, "Unrecognised address");
            AddTraffic($"BLOCK    {method,-7} {shownUrl}");
            return;
        }
        if (uri.Scheme is not ("http" or "https" or "ws" or "wss")) return; // Bestanden van een extensie e.d.: geen netwerkverkeer.
        _gate?.Asked(uri.IdnHost);
        var detail = $"type: {context}, page: {(Uri.TryCreate(core.Source, UriKind.Absolute, out var page) ? page.Host : "unknown")}";
        DisguiseRequest(e.Request.Headers);

        string ruleKey = PermissionStore.MakeKey(uri, method);
        bool allowedByUser = _permissions.TryGet(ruleKey, out var rule) && rule;
        if (!allowedByUser && IsAdvertisement(tab, core, e, uriText) is { Block: true } hit)
        {
            if (!Replace(core, e, hit.Redirect, hit.Trusted)) Block(core, e, "Blocked by ad blocker");
            CountBlocked(tab);
            AddTraffic($"ADBLOCK  {method,-7} {shownUrl}", detail, _strictMode ? ReadHeaders(e.Request) : "");
            return;
        }
        if (!allowedByUser && FirewallBlocks(tab, core, e, uri, method, shownUrl, detail)) return;
        if (ApplyWithoutPrompt(tab, core, e, ruleKey, method, shownUrl, detail)) return;

        var deferral = e.GetDeferral();
        bool settled = false;
        void Settle(bool block)
        {
            if (settled) return;
            settled = true;
            try
            {
                if (block) Block(core, e, "Blocked by FreeW3");
                deferral.Complete();
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { } // De motor is al weg.
        }
        void BlockNow() => Settle(block: true);
        tab.Waiting.Add(BlockNow);
        bool gateTaken = false;
        try
        {
            // Na deze await is de eventhandler teruggekeerd; het verzoek wacht op de deferral.
            await System.Windows.Threading.Dispatcher.Yield();
            await _promptGate.WaitAsync();
            gateTaken = true;

            if (tab.IsClosed || _leaving) { Settle(block: true); return; }
            // Een vorig venster kan intussen een regel voor dit adres hebben opgeslagen.
            if (ApplyWithoutPrompt(tab, core, e, ruleKey, method, shownUrl, detail)) return;

            var (bytes, size) = await ReadAndRestoreBodyAsync(e.Request);
            var text = bytes is not null && size <= MaxBodyBytes ? EditableRequest.DecodeText(bytes) : null;
            var original = new EditableRequest(uriText, method, e.Request.Headers.ToList(), text);
            var dialog = new ConsentWindow(new RequestPreview
            {
                Url = shownUrl,
                Context = context,
                Headers = ReadHeaders(e.Request),
                Body = text is null ? $"[not plain text or too large to show: {size:N0} bytes]"
                    : text.Length == 0 ? "(no request body)" : Redactor.Body(text),
                BodyNote = text is null ? "Note: you do not see what is in this request, for example a file." : ""
            }, original, AiFor("traffic") is null ? null : AskAboutRequests) { Owner = this };
            // Niet modaal: tabbladen en knoppen blijven bruikbaar terwijl dit ene verzoek wacht.
            (_consent, _consentTab) = (dialog, tab);
            ConsentButton.Visibility = Visibility.Visible;
            bool allowed;
            try { allowed = await dialog.AskAsync(); }
            finally
            {
                (_consent, _consentTab) = (null, null);
                ConsentButton.Visibility = Visibility.Collapsed;
            }
            if (tab.IsClosed || _leaving) { Settle(block: true); return; }

            if (dialog.StopStepping)
            {
                // De wachtende verzoeken gaan hierna vanzelf door.
                SetStepping(false);
            }
            if (!allowed) Block(core, e, "Blocked by FreeW3");
            else if (dialog.Edited is { } edited)
            {
                ApplyEdit(e.Request, original, edited);
                shownUrl = Redactor.Url(edited.Url);
                method = edited.Method;
            }
            AddTraffic($"{(!allowed ? "BLOCK" : dialog.Edited is null ? "ALLOW" : "EDITED"),-8} {method,-7} {shownUrl}", detail, ReadHeaders(e.Request));

            if (dialog.RememberChoice)
            {
                try { _permissions.Set(ruleKey, allowed); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    StatusText.Text = $"Choice not saved: {ex.Message}";
                }
            }
        }
        catch (Exception ex)
        {
            // Fail closed for requests requiring approval.
            if (!tab.IsClosed)
            {
                Block(core, e, "Could not inspect request");
                AddTraffic($"INSPECT-ERROR {shownUrl} — {ex.Message}");
            }
        }
        finally
        {
            if (gateTaken) _promptGate.Release();
            tab.Waiting.Remove(BlockNow);
            if (!tab.IsClosed) Settle(block: false); // De keuze staat al in e.Response of in het aangepaste verzoek.
        }
    }

    /// <returns>false als de gebruiker nog moet beslissen.</returns>
    private bool ApplyWithoutPrompt(BrowserTab tab, CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e,
        string ruleKey, string method, string shownUrl, string detail)
    {
        var decision = RequestPolicy.Decide(_permissions, ruleKey, _stepping && !tab.ForTool && !IsAiChat(tab, e.Request.Uri));
        if (decision == RequestDecision.Prompt) return false;

        if (decision == RequestDecision.BlockRemembered) Block(core, e, "Blocked by FreeW3");
        var label = decision switch
        {
            RequestDecision.BlockRemembered => "BLOCK*",
            RequestDecision.AllowRemembered => "ALLOW*",
            _ => "MONITOR"
        };
        AddTraffic($"{label,-8} {method,-7} {shownUrl}", detail, _strictMode ? ReadHeaders(e.Request) : "");
        return true;
    }

    private static void Block(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e, string reason) =>
        e.Response = core.Environment.CreateWebResourceResponse(
            null, 403, reason, "Content-Type: text/plain");

    private static void ApplyEdit(CoreWebView2WebResourceRequest request, EditableRequest original, EditableRequest edited)
    {
        if (edited.Url != original.Url) request.Uri = edited.Url;
        if (edited.Method != original.Method) request.Method = edited.Method;
        foreach (var name in edited.HeadersToRemove(original)) request.Headers.RemoveHeader(name);
        foreach (var header in edited.HeadersToSet(original)) request.Headers.SetHeader(header.Key, header.Value);
        if (edited.Body != original.Body)
            request.Content = edited.Body is { Length: > 0 } body ? new MemoryStream(Encoding.UTF8.GetBytes(body)) : null;
    }

    /// <summary>
    /// Leest de inhoud. WebView2 geeft een stroom die maar één keer gelezen kan worden, dus daarna krijgt het verzoek een exacte kopie terug.
    /// </summary>
    /// <returns>De inhoud, of null als ze te groot is om te tonen; dan blijft ze onaangeroerd.</returns>
    private static async Task<(byte[]? Bytes, long Size)> ReadAndRestoreBodyAsync(CoreWebView2WebResourceRequest request)
    {
        var stream = request.Content;
        if (stream is null) return ([], 0);
        long size = -1;
        try { size = stream.Length; } catch (Exception ex) when (ex is NotSupportedException or NotImplementedException or System.Runtime.InteropServices.COMException) { } // Niet elke stroom weet hoe lang ze is.
        if (size > MaxBodyBytes) return (null, size);
        using (stream)
        {
            var memory = new MemoryStream();
            await stream.CopyToAsync(memory);
            // Zonder extra kopie: een grote upload staat zo hoogstens één keer in het geheugen.
            request.Content = new MemoryStream(memory.GetBuffer(), 0, (int)memory.Length, false);
            return (memory.Length > MaxBodyBytes ? null : memory.ToArray(), memory.Length);
        }
    }

    private static string ReadHeaders(CoreWebView2WebResourceRequest request)
    {
        var lines = new List<string>();
        foreach (var header in request.Headers)
            lines.Add($"{header.Key}: {Redactor.Header(header.Key, header.Value)}");
        return lines.Count == 0 ? "(no visible headers)" : string.Join(Environment.NewLine, lines);
    }

    private void AddTraffic(string line, string detail = "", string headers = "", bool stopped = false)
    {
        if (line.StartsWith("LIST-ERROR ", StringComparison.Ordinal)) Log.Warn(Log.Problem, line[11..]);
        Dispatcher.Invoke(() =>
        {
            var entry = new TrafficEntry(DateTime.Now, line, detail, headers, stopped);
            if (ShowsPlaces && _placeOfHost.TryGetValue(entry.Host, out var place)) entry.Place = place;
            _traffic.Insert(0, entry);
            while (_traffic.Count > (_strictMode ? 2000 : 500)) _traffic.RemoveAt(_traffic.Count - 1);
        });
    }
}

public sealed class RequestPreview
{
    public string Url { get; set; } = "";
    public string Context { get; set; } = "";
    public string Headers { get; set; } = "";
    public string Body { get; set; } = "";
    public string BodyNote { get; set; } = "";
}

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
    internal static readonly string DataFolder = FindDataFolder();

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
        StartLog();
        StartTrafficView();
        TabList.ItemsSource = _tabs;
        ShowButtons();
        ShowShortcuts();
        StartHistory();
        StartLock();
        EmptyWorkFolder();
        _downloadBarTimer.Tick += (_, _) => HideDownloadBar();
        StartPage.OwnImage = Path.Combine(DataFolder, "startpagina", "achtergrond.jpg");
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
            SaveHistory();
            _tunnel?.Dispose();
            _torrentTimer.Stop();
            _torrents?.Dispose();
            foreach (var watcher in _officeFiles.Values) watcher.Dispose();
            EmptyWorkFolder();
            Log.Info(Log.Stopped, "FreeW3 gesloten.");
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
            ? "Pro Mode aan: je leest alles mee, verzoeken gaan door. Klik op 'Stap voor stap' om elk verzoek zelf te beslissen."
            : "Basic: verzoeken gaan vanzelf door. Reclame en onthouden blokkeringen blijven geblokkeerd.";
    }

    private void Step_Click(object sender, RoutedEventArgs e) => SetStepping(!_stepping);

    private void SetStepping(bool on)
    {
        if (_stepping == on) return;
        _stepping = on;
        if (!on) _consent?.Allow(); // Wat nu nog wacht, gaat door.
        ShowButtons();
        SendStartState();
        StatusText.Text = on ? "Stap voor stap: elk verzoek wacht tot je het toestaat, aanpast of blokkeert." : "Stap voor stap uit: verzoeken gaan door en je leest ze mee.";
    }

    private void AddressBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Navigate(AddressBox.Text);
    }

    private static bool IsWebUri(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private async void Core_WebResourceRequested(BrowserTab tab, CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (tab.IsClosed) return;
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
        var detail = $"soort: {context}, pagina: {(Uri.TryCreate(core.Source, UriKind.Absolute, out var page) ? page.Host : "onbekend")}";
        if (_settings.PrivacyEnabled)
        {
            e.Request.Headers.SetHeader("DNT", "1");
            e.Request.Headers.SetHeader("Sec-GPC", "1");
        }

        string ruleKey = PermissionStore.MakeKey(uri, method);
        bool allowedByUser = _permissions.TryGet(ruleKey, out var rule) && rule;
        if (!allowedByUser && IsAdvertisement(tab, core, e, uriText))
        {
            Block(core, e, "Blocked by ad blocker");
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

            var bytes = await ReadAndRestoreBodyAsync(e.Request);
            var text = bytes.Length <= MaxBodyBytes ? EditableRequest.DecodeText(bytes) : null;
            var original = new EditableRequest(uriText, method, e.Request.Headers.ToList(), text);
            var dialog = new ConsentWindow(new RequestPreview
            {
                Url = shownUrl,
                Context = context,
                Headers = ReadHeaders(e.Request),
                Body = text is null ? $"[geen gewone tekst of te groot om te tonen: {bytes.Length:N0} bytes]"
                    : text.Length == 0 ? "(geen request body)" : Redactor.Body(text),
                BodyNote = text is null ? "Let op: je ziet niet wat er in dit verzoek zit, bijvoorbeeld een bestand." : ""
            }, original, AskClaude) { Owner = this };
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
                    StatusText.Text = $"Keuze niet opgeslagen: {ex.Message}";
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
        var decision = RequestPolicy.Decide(_permissions, ruleKey, _stepping && !tab.ForTool && !IsClaudeChat(tab, e.Request.Uri));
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
    private static async Task<byte[]> ReadAndRestoreBodyAsync(CoreWebView2WebResourceRequest request)
    {
        using var stream = request.Content;
        if (stream is null) return [];
        var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        var bytes = memory.ToArray();
        request.Content = new MemoryStream(bytes);
        return bytes;
    }

    private static string ReadHeaders(CoreWebView2WebResourceRequest request)
    {
        var lines = new List<string>();
        foreach (var header in request.Headers)
            lines.Add($"{header.Key}: {Redactor.Header(header.Key, header.Value)}");
        return lines.Count == 0 ? "(geen zichtbare headers)" : string.Join(Environment.NewLine, lines);
    }

    private void AddTraffic(string line, string detail = "", string headers = "")
    {
        if (line.StartsWith("LIJSTFOUT ", StringComparison.Ordinal)) Log.Warn(Log.Problem, line[10..]);
        Dispatcher.Invoke(() =>
        {
            var entry = new TrafficEntry(DateTime.Now, line, detail, headers);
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

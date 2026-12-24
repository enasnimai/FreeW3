using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Threading;

namespace TransparentBrowser;

// Wat er in de geschiedenis komt, en het tabblad om ze te beheren.
public partial class MainWindow
{
    // Windows versleutelt voor deze gebruiker: een ander account of een andere pc kan het bestand niet lezen.
    private readonly HistoryStore _history = new(Path.Combine(DataFolder, "geschiedenis.dat"),
        Secrets.Protect, Secrets.Unprotect);
    private readonly DispatcherTimer _historyTimer = new() { Interval = TimeSpan.FromSeconds(10) };
    private DateTime? _expertSince;
    private bool _expertPrivate;

    private void StartHistory()
    {
        _history.Prune(_settings.HistoryDays, DateTime.Now);
        _historyTimer.Tick += (_, _) => SaveHistory();
        _historyTimer.Start();
    }

    private void SaveHistory()
    {
        try { _history.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { StatusText.Text = $"Geschiedenis niet bewaard: {ex.Message}"; }
    }

    private void RecordPage(BrowserTab tab, CoreWebView2 core)
    {
        if (!_settings.KeepPages || tab.ForTool || tab == _panelTab || !IsWebUri(core.Source) || StartPage.Is(core.Source)) return;
        var url = WithoutLogin(core.Source);
        var title = core.DocumentTitle.Length > 0 ? core.DocumentTitle : url;
        // Vernieuwen of een sprong binnen de pagina is geen nieuw bezoek.
        if (tab.Visit is { } last && WithoutFragment(last.Detail) == WithoutFragment(url)) { _history.Rename(last, title); return; }
        tab.Visit = new HistoryEntry { Time = DateTime.Now, Kind = HistoryKind.Page, Title = title, Detail = url, Private = _settings.PrivacyEnabled };
        _history.Add(tab.Visit);
        RefreshHistory();
    }

    private static string WithoutLogin(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.UserInfo.Length > 0 ? url.Replace(uri.UserInfo + "@", "") : url;

    private void RecordTool(ToolPage page, IReadOnlyDictionary<string, string> inputs, IReadOnlyList<ToolRow> rows)
    {
        var tool = page.Tool;
        if (!_settings.KeepTools || rows.Count == 0 || !ToolAdvice.CanAsk(tool)) return; // Nooit een wachtwoord.
        _history.Add(new HistoryEntry
        {
            Time = DateTime.Now, Kind = HistoryKind.Tool, Title = tool.Name, Tool = tool.Id, Inputs = new(inputs), Columns = tool.Columns,
            Detail = string.Join("  ", tool.Inputs.Where(i => i.Kind != InputKind.Check && inputs.GetValueOrDefault(i.Key, "").Length > 0).Select(i => $"{i.Key}={inputs[i.Key]}")),
            Rows = rows.Take(500).Select(r => Enumerable.Range(0, tool.Columns.Length).Select(i => r[i]).ToArray()).ToList(),
            Private = page.StartedPrivate || _settings.PrivacyEnabled
        });
        RefreshHistory();
    }

    /// <summary>Een Pro-sessie wordt één regel, met alle verzoeken en jouw beslissingen erin. Adressen staan er gemaskeerd in.</summary>
    private void EndExpertSession()
    {
        if (_expertSince is not { } since) return;
        _expertSince = null;
        if (!_settings.KeepExpert) return;
        var lines = _traffic.Where(t => t.Time >= since).Reverse().ToList();
        if (lines.Count == 0) return;
        int Count(string kind) => lines.Count(l => l.Kind == kind);
        _history.Add(new HistoryEntry
        {
            Time = since, Kind = HistoryKind.Expert, Title = "Pro-sessie",
            Detail = $"{lines.Count} verzoeken, {Count("Blocked")} geblokkeerd, {Count("Firewall")} door de firewall, {Count("Ad")} reclame, {Count("Edited")} aangepast, tot {DateTime.Now:HH:mm}",
            Columns = ["Verzoek", "Antwoord", "Details"], Rows = lines.Select(l => new[] { l.Line, l.Below, l.Detail }).ToList(),
            Private = _expertPrivate || _settings.PrivacyEnabled
        });
        RefreshHistory();
    }

    private void StartExpertSession() => (_expertSince, _expertPrivate) = (DateTime.Now, _settings.PrivacyEnabled);

    // ---- Tabblad ----

    private void RefreshHistory() => (AllTabs.FirstOrDefault(t => t.Inner is HistoryPage && (t == _tab || t.Float is not null))?.Inner as HistoryPage)?.ShowList();

    private async void History_Click(object sender, RoutedEventArgs e)
    {
        if (AllTabs.FirstOrDefault(t => t.Inner is HistoryPage) is { } open)
        {
            await ShowTabAsync(open);
            RefreshHistory();
            return;
        }
        await OpenInnerAsync(new HistoryPage(_history, _permissions, _settings, OpenFromHistory, HistoryRemoved), "Geschiedenis");
    }

    private async void OpenFromHistory(HistoryEntry entry)
    {
        if (entry.Kind == HistoryKind.Page) await OpenTabAsync(entry.Detail);
        else if (NetTools.All.FirstOrDefault(t => t.Id == entry.Tool) is { } tool)
            OpenTool(tool, entry.Inputs?.Where(i => tool.Inputs.Any(x => x.Key == i.Key)).ToDictionary(i => i.Key, i => i.Value) ?? new());
    }

    /// <summary>De motor houdt zelf ook een lijst bij; die kan niet per regel gewist worden en gaat dus helemaal leeg.</summary>
    private async void HistoryRemoved(bool pages)
    {
        foreach (var tab in AllTabs) if (tab.Visit is { } visit && !_history.Entries.Contains(visit)) tab.Visit = null;
        if (!pages || AnyCore is not { } core) return;
        try { await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.BrowsingHistory); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { }
    }
}

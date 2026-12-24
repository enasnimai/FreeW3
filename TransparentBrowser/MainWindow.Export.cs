using Microsoft.Win32;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace TransparentBrowser;

// Filteren en exporteren in het Pro-paneel.
public partial class MainWindow
{
    private ICollectionView _trafficView = null!;
    private string _trafficSite = "";

    private void StartTrafficView()
    {
        _trafficView = CollectionViewSource.GetDefaultView(_traffic);
        TrafficList.ItemsSource = _trafficView;
        TrafficKind.ItemsSource = TrafficFilter.Kinds;
        TrafficKind.SelectedIndex = 0;
        if (_trafficView is ICollectionViewLiveShaping live)
        {
            live.LiveFilteringProperties.Add(nameof(TrafficEntry.Below)); // Een fout is pas bekend als het antwoord binnen is.
            live.IsLiveFiltering = true;
        }
        _traffic.CollectionChanged += (_, _) => ShowTrafficCount();
    }

    private void TrafficFilter_Changed(object sender, RoutedEventArgs e) => FilterTraffic();

    private void FilterTraffic()
    {
        if (_trafficView is null) return;
        string search = TrafficSearch.Text.Trim();
        int kind = Math.Max(0, TrafficKind.SelectedIndex);
        _trafficSite = TrafficHere.IsChecked == true ? VisiblePage is { } core && Uri.TryCreate(core.Source, UriKind.Absolute, out var uri) ? Domains.Registrable(uri.Host) : "-" : "";
        var site = _trafficSite;
        _trafficView.Filter = search.Length == 0 && kind == 0 && site.Length == 0 ? null : o => TrafficFilter.Match((TrafficEntry)o, search, kind, site);
        ShowTrafficCount();
    }

    /// <summary>"Alleen deze site" volgt de pagina die je bekijkt.</summary>
    private void FollowTrafficSite()
    {
        if (TrafficHere.IsChecked == true && (VisiblePage is { } core && Uri.TryCreate(core.Source, UriKind.Absolute, out var uri) ? Domains.Registrable(uri.Host) : "-") != _trafficSite) FilterTraffic();
    }

    private void ShowTrafficCount()
    {
        if (!_strictMode) return;
        int shown = TrafficList.Items.Count;
        TrafficCount.Text = _trafficView.Filter is null ? $"{_traffic.Count} verzoeken" : $"{shown} van {_traffic.Count}";
    }

    private void ClearTraffic_Click(object sender, RoutedEventArgs e) => _traffic.Clear();

    // ---- Exporteren ----

    private void ExportTraffic_Click(object sender, RoutedEventArgs e)
    {
        var chosen = TrafficList.SelectedItems.Count > 1 ? TrafficList.SelectedItems.Cast<TrafficEntry>() : TrafficList.Items.Cast<TrafficEntry>();
        var lines = chosen.OrderBy(t => t.Time).ToList();
        if (lines.Count == 0) { StatusText.Text = "Er zijn geen regels om te exporteren."; return; }
        var what = $"{lines.Count} {(TrafficList.SelectedItems.Count > 1 ? "geselecteerde " : "")}regels";
        var menu = new ContextMenu { PlacementTarget = ExportButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Add(string text, string extension, string filter, Func<string> content, bool mark)
        {
            var item = new MenuItem { Header = $"{what} naar {text}" };
            item.Click += (_, _) => Export("verkeer", extension, filter, content(), mark);
            menu.Items.Add(item);
        }
        Add("CSV (Excel)", "csv", "CSV-bestand|*.csv", () => TrafficFilter.Csv(lines), true);
        Add("JSON", "json", "JSON-bestand|*.json", () => TrafficFilter.Json(lines), false);
        menu.IsOpen = true;
    }

    private void ExportHeaders_Click(object sender, RoutedEventArgs e)
    {
        if (_tab?.Answer is not { } answer) { StatusText.Text = "Er zijn nog geen headers om te exporteren."; return; }
        Export($"headers {HostOfUrl(answer.Url)}", "txt", "Tekstbestand|*.txt", $"{Redactor.Url(answer.Url)}\n{DateTime.Now:yyyy-MM-dd HH:mm}\n\n{HeaderAdvice.Summary(answer, _tab.Security)}\n", false);
    }

    private void ExportDns_Click(object sender, RoutedEventArgs e)
    {
        if (DnsText.Text.Length == 0) { StatusText.Text = "Er zijn nog geen DNS-gegevens om te exporteren."; return; }
        Export($"dns {_dnsHost}", "txt", "Tekstbestand|*.txt", $"{DnsTitle.Text}\n{DateTime.Now:yyyy-MM-dd HH:mm}\n\n{DnsText.Text}\n", false);
    }

    /// <param name="mark">Met BOM; zonder toont Excel é en ë verkeerd.</param>
    private void Export(string name, string extension, string filter, string content, bool mark)
    {
        var dialog = new SaveFileDialog { FileName = $"FreeW3 {name} {DateTime.Now:yyyy-MM-dd HHmm}.{extension}", DefaultExt = extension, Filter = filter, AddExtension = true };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, content.ReplaceLineEndings("\r\n"), new UTF8Encoding(mark));
            StatusText.Text = $"Bewaard: {dialog.FileName}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = $"Bewaren lukte niet: {ex.Message}"; }
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TransparentBrowser;

public sealed record HistoryRow(string When, string What, string Title, string Detail, HistoryEntry? Entry, string? Rule)
{
    public override string ToString() => string.Join("  ", new[] { When, What, Title, Detail }.Where(x => x.Length > 0));
}

/// <summary>Geschiedenis bekijken, doorzoeken, opnieuw openen en verwijderen; ook de onthouden keuzes van de Expertmodus.</summary>
public partial class HistoryPage : UserControl
{
    private static readonly (string Name, HistoryKind? Kind)[] Kinds = [("Alles", null), ("Websites", HistoryKind.Page), ("Tools", HistoryKind.Tool), ("Pro-sessies", HistoryKind.Expert), ("Onthouden keuzes", null)];
    private static readonly (string Name, int Days)[] Terms = [("1 week", 7), ("30 dagen", 30), ("90 dagen", 90), ("1 jaar", 365), ("Altijd", 0)];
    private readonly HistoryStore _history;
    private readonly PermissionStore _permissions;
    private readonly BrowserSettings _settings;
    private readonly Action<HistoryEntry> _open;
    private readonly Action<bool> _removed; // true: er zijn websites bij.
    private readonly bool _ready;

    public HistoryPage(HistoryStore history, PermissionStore permissions, BrowserSettings settings, Action<HistoryEntry> open, Action<bool> removed)
    {
        InitializeComponent();
        (_history, _permissions, _settings, _open, _removed) = (history, permissions, settings, open, removed);
        KindBox.ItemsSource = Kinds.Select(k => k.Name);
        KindBox.SelectedIndex = 0;
        DaysBox.ItemsSource = Terms.Select(t => t.Name);
        DaysBox.SelectedIndex = Math.Max(0, Array.FindIndex(Terms, t => t.Days == settings.HistoryDays));
        (PagesBox.IsChecked, ToolsBox.IsChecked, ExpertBox.IsChecked) = (settings.KeepPages, settings.KeepTools, settings.KeepExpert);
        _ready = true;
        ShowList();
    }

    private bool ShowsRules => KindBox.SelectedIndex == 4;

    public void ShowList()
    {
        if (!_ready) return;
        ModeText.Text = ShowsRules ? "Verzoeken waarvoor je bij Stap voor stap 'Onthoud mijn keuze' aanvinkte. Verwijder je een keuze, dan vraagt Stap voor stap het opnieuw. Deze keuzes blijven ook in de privémodus bewaard."
            : _settings.PrivacyEnabled ? "Privacy staat aan: wat je nu doet, staat hier alleen tot je de browser sluit en komt niet op je schijf."
            : "De geschiedenis staat versleuteld op deze pc en is alleen leesbaar met jouw Windows-account.";
        var search = SearchBox.Text.Trim();
        var rows = ShowsRules
            ? _permissions.All.Select(r => Rule(r.Key, r.Value)).Where(r => search.Length == 0 || r.Detail.Contains(search, StringComparison.OrdinalIgnoreCase)).OrderBy(r => r.Detail).ToList()
            : _history.Find(Kinds[KindBox.SelectedIndex].Kind, search, DateTime.MinValue).Take(5000).Select(e => new HistoryRow($"{e.Time:dd/MM/yyyy HH:mm}",
                e.Kind switch { HistoryKind.Page => "Website", HistoryKind.Tool => "Tool", _ => "Pro" }, e.Title, e.Detail, e, null)).ToList();
        List.ItemsSource = rows;
        StateText.Text = rows.Count == 1 ? "1 regel" : $"{rows.Count} regels";
        List_SelectionChanged(this, null!);
    }

    private static HistoryRow Rule(string key, bool allowed)
    {
        var parts = key.Split('|');
        var query = parts.Length > 2 && parts[2] != PermissionStore.NoQuery ? "  (met een bepaalde querystring)" : "";
        return new("", "Keuze", allowed ? "Altijd toestaan" : "Altijd blokkeren", $"{(parts.Length > 1 ? parts[1] : "")} {parts[0].Replace(":443/", "/").Replace(":80/", "/")}{query}", null, key);
    }

    private List<HistoryRow> Selected => List.SelectedItems.Cast<HistoryRow>().ToList();

    private void Filter_Changed(object sender, EventArgs e) => ShowList();

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var selected = Selected;
        RemoveButton.IsEnabled = selected.Count > 0;
        OpenButton.IsEnabled = selected is [{ Entry.Kind: HistoryKind.Page or HistoryKind.Tool }];
        ClearButton.IsEnabled = List.Items.Count > 0;
        var entry = selected.Count == 1 ? selected[0].Entry : null;
        DetailBox.Visibility = entry?.Rows is null ? Visibility.Collapsed : Visibility.Visible;
        DetailBox.Text = entry?.Rows is null ? "" : string.Join(Environment.NewLine, entry.Rows.Select(r => string.Join("   ", r)).Prepend($"{entry.Title}, {entry.Time:dd/MM/yyyy HH:mm}   {entry.Detail}"));
    }

    private void List_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Open_Click(sender, e);

    private void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete) Remove_Click(sender, e);
        if (e.Key == Key.Enter) Open_Click(sender, e);
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (OpenButton.IsEnabled && Selected is [{ Entry: { } entry }]) _open(entry);
    }

    private void Remove_Click(object sender, RoutedEventArgs e) => Remove(Selected);

    private void Remove(List<HistoryRow> rows)
    {
        if (rows.Count == 0) return;
        try
        {
            if (rows[0].Rule is not null) _permissions.Remove(rows.Select(r => r.Rule!));
            else
            {
                _history.Remove(rows.Select(r => r.Entry!).ToList());
                _history.Save();
                _removed(rows.Any(r => r.Entry!.Kind == HistoryKind.Page));
            }
            ShowList();
            StateText.Text = rows.Count == 1 ? "1 regel verwijderd." : $"{rows.Count} regels verwijderd.";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { StateText.Text = $"Verwijderen lukte niet: {ex.Message}"; }
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        var what = KindBox.SelectedIndex == 0 ? "de hele geschiedenis" : Kinds[KindBox.SelectedIndex].Name.ToLowerInvariant();
        if (ShowsRules) { Confirm("alle onthouden keuzes", _permissions.All.Select(r => Rule(r.Key, r.Value)).ToList()); return; }
        var menu = new ContextMenu { PlacementTarget = ClearButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var (name, since) in ((string, DateTime)[])[("Laatste uur", DateTime.Now.AddHours(-1)), ("Vandaag", DateTime.Today), ("Laatste 7 dagen", DateTime.Now.AddDays(-7)), ("Alles", DateTime.MinValue)])
        {
            var item = new MenuItem { Header = $"{name}: {what}" };
            item.Click += (_, _) => Confirm($"{what} ({name.ToLowerInvariant()})", _history.Find(Kinds[KindBox.SelectedIndex].Kind, "", since).Select(x => new HistoryRow("", "", "", "", x, null)).ToList());
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void Confirm(string what, List<HistoryRow> rows)
    {
        if (rows.Count == 0) { StateText.Text = "Er is niets om te wissen."; return; }
        if (MessageBox.Show(Window.GetWindow(this)!, $"{char.ToUpper(what[0])}{what[1..]} wissen? Het gaat om {rows.Count} {(rows.Count == 1 ? "regel" : "regels")}. Dit kan niet ongedaan gemaakt worden.",
                "Geschiedenis wissen", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes) Remove(rows);
    }

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        (_settings.KeepPages, _settings.KeepTools, _settings.KeepExpert) = (PagesBox.IsChecked == true, ToolsBox.IsChecked == true, ExpertBox.IsChecked == true);
        _settings.HistoryDays = Terms[DaysBox.SelectedIndex].Days;
        _settings.Save();
        _history.Prune(_settings.HistoryDays, DateTime.Now);
        ShowList();
    }
}

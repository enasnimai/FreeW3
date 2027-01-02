using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TransparentBrowser;

/// <summary>Een regel in de lijst. Een eigen object, want dezelfde favoriet kan twee keer voorkomen.</summary>
public sealed class FavoriteRow(Favorite favorite, string state = "", string vpn = "")
{
    public string Vpn => vpn;
    public string State => state;
    public Favorite Favorite => favorite;
    public string Title => favorite.Title;
    public string Folder => favorite.Folder;
    public string Url => favorite.Url;
    public override string ToString() => string.Join("  ", new[] { Title, Folder, vpn.Length > 0 ? $"VPN: {vpn}" : "", State, Url }.Where(x => x.Length > 0));
}

/// <summary>Favorieten hernoemen, in mappen zetten, ordenen, verwijderen en uitwisselen met andere browsers.</summary>
public partial class FavoritesPage : UserControl
{
    private readonly BrowserSettings _settings;
    private readonly Action<Favorite> _open;
    private readonly Func<IReadOnlyList<VpnEntry>> _vpns;
    private readonly Action _changed;
    private readonly FavoriteTools _tools;
    private readonly Stack<(List<Favorite> All, Dictionary<string, string> Vpns)> _undo = new();
    private bool _loading;

    /// <param name="changed">Na elke wijziging: opslaan en de balk en ster bijwerken.</param>
    public FavoritesPage(BrowserSettings settings, Action<Favorite> open, Action changed, FavoriteTools tools, Func<IReadOnlyList<VpnEntry>> vpns)
    {
        InitializeComponent();
        (_settings, _open, _changed, _tools, _vpns) = (settings, open, changed, tools, vpns);
        IsVisibleChanged += (_, _) => { if (IsVisible) ShowList(); };
        ShowList();
    }

    public void ShowList(IReadOnlyCollection<Favorite>? select = null)
    {
        _loading = true;
        BarBox.IsChecked = _settings.ShowFavoritesBar;
        var chosen = select ?? Selected;
        var search = SearchBox.Text.Trim();
        bool Match(string text) => text.Contains(search, StringComparison.CurrentCultureIgnoreCase);
        // Per map bij elkaar; binnen een map jouw volgorde.
        var rows = _settings.Favorites.Where(f => search.Length == 0 || Match(f.Title) || Match(f.Url) || Match(f.Folder)).OrderBy(f => f.Folder, StringComparer.CurrentCultureIgnoreCase).Select(f => new FavoriteRow(f, _checked?.GetValueOrDefault(f.Url)?.Text ?? "", NameOf(VpnBook.For(f, _settings.FolderVpns)))).ToList();
        CheckColumn.Width = _checked is null ? 0 : 230;
        List.ItemsSource = rows;
        foreach (var row in rows.Where(r => chosen.Contains(r.Favorite))) List.SelectedItems.Add(row);
        if (List.SelectedItem is { } first) List.ScrollIntoView(first);
        FolderBox.ItemsSource = FavoriteBook.Folders(_settings.Favorites);
        _loading = false;
        ShowEditor();
    }

    public void Edit(Favorite favorite)
    {
        SearchBox.Clear();
        ShowList([favorite]);
        TitleBox.Focus();
        TitleBox.SelectAll();
    }

    private List<Favorite> Selected => List.SelectedItems.Cast<FavoriteRow>().Select(r => r.Favorite).ToList();

    private void ShowEditor()
    {
        var chosen = Selected;
        bool searching = SearchBox.Text.Trim().Length > 0;
        OpenButton.IsEnabled = RemoveButton.IsEnabled = chosen.Count > 0;
        UpButton.IsEnabled = DownButton.IsEnabled = chosen.Count > 0 && !searching;
        DoublesButton.IsEnabled = CheckButton.IsEnabled = _busy is null && _settings.Favorites.Count > 0;
        SyncButton.IsEnabled = _busy is null;
        SortButton.IsEnabled = ExportButton.IsEnabled = _settings.Favorites.Count > 0;
        UndoButton.IsEnabled = _undo.Count > 0;
        TitleBox.IsEnabled = UrlBox.IsEnabled = chosen.Count < 2;
        EditTitle.Text = chosen.Count switch { 0 => "New favorite", 1 => "Change", _ => $"Move {chosen.Count} favorites to a folder" };
        (TitleBox.Text, UrlBox.Text) = chosen is [var one] ? (one.Title, one.Url) : ("", "");
        // Elke VPN die je kan kiezen, en wat er nu staat als die intussen weg is.
        var ids = chosen.Select(f => VpnBook.For(f, _settings.FolderVpns)).Distinct().ToList();
        List<VpnChoice> choices = [new("", "Normal window"), .. _vpns().Select(v => new VpnChoice(v.Id, v.Name))];
        foreach (var gone in ids.Where(i => choices.All(c => c.Id != i))) choices.Add(new(gone, Gone));
        VpnBox.ItemsSource = choices;
        VpnBox.SelectedItem = ids.Count switch { 0 => choices[0], 1 => choices.First(c => c.Id == ids[0]), _ => null }; // Verschillend: leeg laten verandert niets.
        VpnBox.Visibility = WholeFolderBox.Visibility = choices.Count > 1 || _settings.FolderVpns.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        WholeFolderBox.IsChecked = _wasWhole = ids is [{ Length: > 0 }] && chosen.Select(f => f.Folder).Distinct().ToList() is [{ Length: > 0 } shared] && _settings.FolderVpns.ContainsKey(shared);
        _wholeFolder = _wasWhole ? chosen[0].Folder : "";
        FolderBox.Text = chosen.Select(f => f.Folder).Distinct().ToList() is [var folder] ? folder : "";
        if (StateText.Text.Length == 0) StateText.Text = _settings.Favorites.Count == 1 ? "1 favorite" : $"{_settings.Favorites.Count} favorites";
    }

    private const string Gone = "Removed VPN";
    private sealed record VpnChoice(string Id, string Name) { public override string ToString() => Name; }
    private bool _wasWhole;
    private string _wholeFolder = "";
    private string NameOf(string id) => id.Length == 0 ? "" : _vpns().FirstOrDefault(v => v.Id == id)?.Name ?? Gone;

    /// <summary>Zet de gekozen VPN op de map als je dat vroeg, en geeft terug hoe elke favoriet in die map komt.</summary>
    private Func<Favorite, Favorite> Place(string folder)
    {
        var want = (VpnBox.SelectedItem as VpnChoice)?.Id;
        bool ticked = WholeFolderBox.IsChecked == true;
        // Wat iedereen nu heeft, voor de regel van de map verandert.
        var before = Selected.Distinct().ToDictionary(f => f, f => VpnBook.For(f, _settings.FolderVpns));
        if (_wasWhole && !ticked) _settings.FolderVpns.Remove(_wholeFolder);
        // Naar een andere map verplaatst en het vinkje stond er al: dan geldt dat voor de oude map.
        bool whole = want is not null && ticked && folder.Length > 0 && (!_wasWhole || folder == _wholeFolder);
        if (whole && want!.Length > 0) _settings.FolderVpns[folder] = want;
        else if (whole) _settings.FolderVpns.Remove(folder);
        return f => whole ? f with { Folder = folder, Vpn = "" } : VpnBook.Placed(f, folder, _settings.FolderVpns, want ?? before.GetValueOrDefault(f));
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (!_loading) ShowEditor(); }
    private void Search_Changed(object sender, TextChangedEventArgs e) => ShowList();
    private void List_MouseDoubleClick(object sender, MouseButtonEventArgs e) { if (OnRow(e)) Open_Click(sender, e); }
    private bool OnRow(MouseButtonEventArgs e) => e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(List, source) is not null; // Niet op een kolomtitel.

    private void List_KeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool alt = Keyboard.Modifiers == ModifierKeys.Alt;
        Action<object, RoutedEventArgs>? action = key switch
        {
            Key.Delete => Remove_Click, Key.Enter => Open_Click, Key.Up when alt => Up_Click, Key.Down when alt => Down_Click, _ => null
        };
        if (action is null) return;
        e.Handled = true;
        action(sender, e);
    }

    /// <summary>Elke wijziging kan ongedaan gemaakt worden zolang dit tabblad open staat.</summary>
    private void Change(string state, Func<IReadOnlyCollection<Favorite>?> action)
    {
        _undo.Push(([.. _settings.Favorites], new(_settings.FolderVpns)));
        var select = action();
        _changed();
        StateText.Text = state;
        ShowList(select);
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        foreach (var favorite in Selected.Take(15)) _open(favorite);
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        var chosen = Selected;
        if (chosen.Count > 0) Change(chosen.Count == 1 ? $"'{chosen[0].Title}' was removed." : $"{chosen.Count} favorites removed.", () => { _settings.Favorites.RemoveAll(chosen.Contains); return []; });
    }

    private void Up_Click(object sender, RoutedEventArgs e) => Move(-1);
    private void Down_Click(object sender, RoutedEventArgs e) => Move(1);

    private void Move(int step)
    {
        var chosen = Selected;
        if (chosen.Count > 0 && UpButton.IsEnabled) Change("Order changed.", () => { FavoriteBook.Move(_settings.Favorites, chosen, step); return chosen; });
    }

    private void Sort_Click(object sender, RoutedEventArgs e) => Change("Sorted by name within each folder.", () =>
    {
        var sorted = _settings.Favorites.OrderBy(f => f.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        _settings.Favorites.Clear();
        _settings.Favorites.AddRange(sorted);
        return null;
    });

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (!_undo.TryPop(out var before)) return;
        _settings.Favorites.Clear();
        _settings.Favorites.AddRange(before.All);
        _settings.FolderVpns = before.Vpns;
        _changed();
        StateText.Text = "Last change undone.";
        ShowList();
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        List.SelectedItems.Clear();
        ShowEditor();
        TitleBox.Focus();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var chosen = Selected;
        var folder = FavoriteBook.CleanFolder(FolderBox.Text);
        if (chosen.Count > 1)
        {
            Change($"{chosen.Count} favorites saved{(folder.Length > 0 ? $" in {folder}" : " without a folder")}.", () => { var place = Place(folder); return Replace(f => chosen.Contains(f), place); });
            return;
        }
        if (FavoriteBook.CleanUrl(UrlBox.Text) is not { } url) { StateText.Text = "That address is not valid. Use for example www.example.com."; return; }
        var wanted = (VpnBox.SelectedItem as VpnChoice)?.Id;
        var made = new Favorite(TitleBox.Text.Trim() is { Length: > 0 } title ? title : new Uri(url).Host, url, folder);
        if (chosen is [var old]) Change($"'{made.Title}' was saved.", () => { var at = Place(folder)(old); made = made with { Vpn = at.Vpn }; return Replace(f => f == old, _ => made); });
        else Change($"'{made.Title}' was added.", () => { made = Place(folder)(made); _settings.Favorites.Add(made); return [made]; });
        if (wanted == "" && VpnBook.For(made, _settings.FolderVpns) is { Length: > 0 } still) StateText.Text += $" It still opens with {NameOf(still)}, because its folder does.";
    }

    private List<Favorite> Replace(Func<Favorite, bool> which, Func<Favorite, Favorite> by)
    {
        var changed = new List<Favorite>();
        for (int i = 0; i < _settings.Favorites.Count; i++)
            if (which(_settings.Favorites[i])) changed.Add(_settings.Favorites[i] = by(_settings.Favorites[i]));
        return changed;
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Bookmarks file|*.html;*.htm" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            var known = _settings.Favorites.Select(f => f.Url).ToHashSet();
            var found = FavoriteBook.FromHtml(File.ReadAllText(dialog.FileName));
            var added = found.Where(f => known.Add(f.Url)).ToList();
            if (added.Count == 0) { StateText.Text = found.Count == 0 ? "There are no favorites in this file." : "You already had all favorites from this file."; return; }
            Change($"{added.Count} favorites added{(found.Count > added.Count ? $", {found.Count - added.Count} you already had" : "")}.", () => { _settings.Favorites.AddRange(added); return []; });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StateText.Text = $"Could not import: {ex.Message}"; }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { FileName = $"FreeW3 favorites {DateTime.Now:yyyy-MM-dd}.html", DefaultExt = "html", Filter = "Bookmarks file|*.html" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, FavoriteBook.ToHtml(_settings.Favorites), new UTF8Encoding(false));
            StateText.Text = $"Saved: {dialog.FileName}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StateText.Text = $"Could not save: {ex.Message}"; }
    }

    private void Bar_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || _settings.ShowFavoritesBar == (BarBox.IsChecked == true)) return;
        _settings.ShowFavoritesBar = BarBox.IsChecked == true;
        _changed();
    }
}

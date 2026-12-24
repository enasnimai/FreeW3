using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TransparentBrowser;

/// <summary>Een regel in de lijst. Een eigen object, want dezelfde favoriet kan twee keer voorkomen.</summary>
public sealed class FavoriteRow(Favorite favorite)
{
    public Favorite Favorite => favorite;
    public string Title => favorite.Title;
    public string Folder => favorite.Folder;
    public string Url => favorite.Url;
    public override string ToString() => string.Join("  ", new[] { Title, Folder, Url }.Where(x => x.Length > 0));
}

/// <summary>Favorieten hernoemen, in mappen zetten, ordenen, verwijderen en uitwisselen met andere browsers.</summary>
public partial class FavoritesPage : UserControl
{
    private readonly BrowserSettings _settings;
    private readonly Action<string> _open;
    private readonly Action _changed;
    private readonly Stack<List<Favorite>> _undo = new();
    private bool _loading;

    /// <param name="changed">Na elke wijziging: opslaan en de balk en ster bijwerken.</param>
    public FavoritesPage(BrowserSettings settings, Action<string> open, Action changed)
    {
        InitializeComponent();
        (_settings, _open, _changed) = (settings, open, changed);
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
        var rows = _settings.Favorites.Where(f => search.Length == 0 || Match(f.Title) || Match(f.Url) || Match(f.Folder)).OrderBy(f => f.Folder, StringComparer.CurrentCultureIgnoreCase).Select(f => new FavoriteRow(f)).ToList();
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
        SortButton.IsEnabled = ExportButton.IsEnabled = _settings.Favorites.Count > 0;
        UndoButton.IsEnabled = _undo.Count > 0;
        TitleBox.IsEnabled = UrlBox.IsEnabled = chosen.Count < 2;
        EditTitle.Text = chosen.Count switch { 0 => "Nieuwe favoriet", 1 => "Wijzigen", _ => $"{chosen.Count} favorieten naar een map verplaatsen" };
        (TitleBox.Text, UrlBox.Text) = chosen is [var one] ? (one.Title, one.Url) : ("", "");
        FolderBox.Text = chosen.Select(f => f.Folder).Distinct().ToList() is [var folder] ? folder : "";
        if (StateText.Text.Length == 0) StateText.Text = _settings.Favorites.Count == 1 ? "1 favoriet" : $"{_settings.Favorites.Count} favorieten";
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (!_loading) ShowEditor(); }
    private void Search_Changed(object sender, TextChangedEventArgs e) => ShowList();
    private void List_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Open_Click(sender, e);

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
        _undo.Push([.. _settings.Favorites]);
        var select = action();
        _changed();
        StateText.Text = state;
        ShowList(select);
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        foreach (var favorite in Selected.Take(15)) _open(favorite.Url);
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        var chosen = Selected;
        if (chosen.Count > 0) Change(chosen.Count == 1 ? $"'{chosen[0].Title}' is verwijderd." : $"{chosen.Count} favorieten verwijderd.", () => { _settings.Favorites.RemoveAll(chosen.Contains); return []; });
    }

    private void Up_Click(object sender, RoutedEventArgs e) => Move(-1);
    private void Down_Click(object sender, RoutedEventArgs e) => Move(1);

    private void Move(int step)
    {
        var chosen = Selected;
        if (chosen.Count > 0 && UpButton.IsEnabled) Change("Volgorde aangepast.", () => { FavoriteBook.Move(_settings.Favorites, chosen, step); return chosen; });
    }

    private void Sort_Click(object sender, RoutedEventArgs e) => Change("Gesorteerd op naam binnen elke map.", () =>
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
        _settings.Favorites.AddRange(before);
        _changed();
        StateText.Text = "Laatste wijziging ongedaan gemaakt.";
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
            Change($"{chosen.Count} favorieten verplaatst{(folder.Length > 0 ? $" naar {folder}" : " uit hun map")}.", () => Replace(f => chosen.Contains(f), f => f with { Folder = folder }));
            return;
        }
        if (FavoriteBook.CleanUrl(UrlBox.Text) is not { } url) { StateText.Text = "Dat adres klopt niet. Gebruik bijvoorbeeld www.voorbeeld.be."; return; }
        var made = new Favorite(TitleBox.Text.Trim() is { Length: > 0 } title ? title : new Uri(url).Host, url, folder);
        if (chosen is [var old]) Change($"'{made.Title}' is opgeslagen.", () => Replace(f => f == old, _ => made));
        else Change($"'{made.Title}' is toegevoegd.", () => { _settings.Favorites.Add(made); return [made]; });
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
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Bladwijzerbestand|*.html;*.htm" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            var known = _settings.Favorites.Select(f => f.Url).ToHashSet();
            var found = FavoriteBook.FromHtml(File.ReadAllText(dialog.FileName));
            var added = found.Where(f => known.Add(f.Url)).ToList();
            if (added.Count == 0) { StateText.Text = found.Count == 0 ? "In dit bestand staan geen favorieten." : "Alle favorieten uit dit bestand had je al."; return; }
            Change($"{added.Count} favorieten toegevoegd{(found.Count > added.Count ? $", {found.Count - added.Count} had je al" : "")}.", () => { _settings.Favorites.AddRange(added); return []; });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StateText.Text = $"Inlezen lukte niet: {ex.Message}"; }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { FileName = $"FreeW3 favorieten {DateTime.Now:yyyy-MM-dd}.html", DefaultExt = "html", Filter = "Bladwijzerbestand|*.html" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, FavoriteBook.ToHtml(_settings.Favorites), new UTF8Encoding(false));
            StateText.Text = $"Bewaard: {dialog.FileName}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StateText.Text = $"Bewaren lukte niet: {ex.Message}"; }
    }

    private void Bar_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || _settings.ShowFavoritesBar == (BarBox.IsChecked == true)) return;
        _settings.ShowFavoritesBar = BarBox.IsChecked == true;
        _changed();
    }
}

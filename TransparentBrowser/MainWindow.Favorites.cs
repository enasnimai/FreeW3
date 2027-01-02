using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace TransparentBrowser;

// De ster, het menu, de favorietenbalk en het tabblad om favorieten te beheren.
public partial class MainWindow
{
    private void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (_browser?.CoreWebView2 is not { } core || !IsWebUri(core.Source) || StartPage.Is(core.Source)) return;
        if (InVpnWindow)
        {
            _ = TellAsync(new("favorite") { Name = core.DocumentTitle, Url = core.Source });
            StatusText.Text = "Added to the favorites in your main window. It opens with this VPN from now on.";
            return;
        }
        bool removed = _settings.Favorites.RemoveAll(f => f.Url == core.Source) > 0;
        if (!removed) _settings.Favorites.Add(new Favorite(core.DocumentTitle is { Length: > 0 } title ? title : core.Source, core.Source));
        FavoritesChanged();
        StatusText.Text = removed ? "Removed from your favorites." : "Added to your favorites. Change the name or folder in Manage favorites.";
    }

    private void FavoritesChanged()
    {
        _settings.Save();
        ShowNavigation();
        ShowFavoritesBar();
        foreach (var page in AllTabs.Select(t => t.Inner).OfType<FavoritesPage>()) if (page.IsVisible && !page.IsKeyboardFocusWithin) page.ShowList();
    }

    /// <summary>Een TextBlock, want in een gewone kop zou _ als sneltoets gelezen worden.</summary>
    private static TextBlock PlainText(string text, double width) => new() { Text = text, MaxWidth = width, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };

    private void FillFavorites(ItemsControl menu, string folder)
    {
        foreach (var sub in FavoriteBook.SubFolders(_settings.Favorites, folder))
        {
            var item = new MenuItem { Header = PlainText(FavoriteBook.FolderName(sub), 420), Icon = Glyph("\uE8B7") };
            FillFavorites(item, sub);
            menu.Items.Add(item);
        }
        foreach (var favorite in _settings.Favorites.Where(f => f.Folder == folder)) menu.Items.Add(FavoriteItem(favorite));
    }

    private MenuItem FavoriteItem(Favorite favorite)
    {
        var item = new MenuItem { Header = PlainText(favorite.Title, 420), ToolTip = Redactor.Url(favorite.Url) + WithVpn(favorite) };
        System.Windows.Automation.AutomationProperties.SetName(item, favorite.Title);
        item.Click += (_, _) => OpenFavorite(favorite, Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
        return item;
    }

    private string WithVpn(Favorite favorite) => VpnBook.For(favorite, _settings.FolderVpns) is not { Length: > 0 } id ? "" : $"\nOpens in the window with {Vpns?.Find(id)?.Name ?? "a VPN that is no longer here"}";

    private static TextBlock Glyph(string text)
    {
        var icon = new TextBlock { Text = text, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        return icon;
    }

    private async void OpenFavorite(Favorite favorite, bool newTab)
    {
        if (VpnBook.For(favorite, _settings.FolderVpns) is { Length: > 0 } vpn) await OpenInVpnAsync(vpn, favorite.Url);
        else if (newTab) await OpenTabAsync(favorite.Url);
        else Navigate(favorite.Url);
    }

    private void Favorites_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = FavoritesButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, MaxHeight = Math.Max(300, ActualHeight - 140), FontFamily = SystemFonts.MessageFontFamily, FontSize = 14 };
        var manage = new MenuItem { Header = "Manage favorites", InputGestureText = "Ctrl+Shift+O" };
        manage.Click += (_, _) => ManageFavorites();
        var bar = new MenuItem { Header = "Show favorites bar", InputGestureText = "Ctrl+Shift+B", IsChecked = _settings.ShowFavoritesBar };
        bar.Click += (_, _) => ToggleFavoritesBar();
        menu.Items.Add(manage);
        menu.Items.Add(bar);
        menu.Items.Add(new Separator());
        if (_settings.Favorites.Count == 0) menu.Items.Add(new MenuItem { Header = "No favorites yet. Click the star to save this page.", IsEnabled = false });
        else FillFavorites(menu, "");
        menu.IsOpen = true;
    }

    private async void ManageFavorites(Favorite? edit = null)
    {
        if (OnlyMain("Manage favorites")) return;
        var open = AllTabs.FirstOrDefault(t => t.Inner is FavoritesPage);
        var page = open?.Inner as FavoritesPage ?? new FavoritesPage(_settings, favorite => OpenFavorite(favorite, newTab: true), FavoritesChanged, FavoriteHelp(), () => Vpns?.Items ?? []);
        if (open is not null) await ShowTabAsync(open);
        else await OpenInnerAsync(page, "Favorites");
        if (edit is not null) page.Edit(edit);
    }

    private static string SyncFile => Path.Combine(DataFolder, "bladwijzers.dat");

    private FavoriteTools FavoriteHelp() => new(() => CloudHttp(Cloud.Links.FirstOrDefault(l => l.Kind == CloudKind.WebDav)), () => { if (_settings.VpnEnabled && _route is null) return null; var http = VpnRoute.CreateHttpClient(_route, redirect: false); http.Timeout = Timeout.InfiniteTimeSpan; return http; },
        () => _settings.PrivacyEnabled ? null : Cloud.Links.FirstOrDefault(l => l.Kind == CloudKind.WebDav), () => _ = ShowConnectionsAsync("Connect your Nextcloud here first. After that you can sync your favorites."), SyncFile,
        async (name, html) => { using var data = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(html)); await Files.AddAsync(data, name, "Favorites"); });

    // ---- Balk ----

    private void ToggleFavoritesBar()
    {
        _settings.ShowFavoritesBar = !_settings.ShowFavoritesBar;
        FavoritesChanged();
    }

    private void ShowFavoritesBar()
    {
        FavoritesArea.Visibility = _settings.ShowFavoritesBar ? Visibility.Visible : Visibility.Collapsed;
        FavoritesBar.Children.Clear();
        if (!_settings.ShowFavoritesBar) return;
        foreach (var folder in FavoriteBook.SubFolders(_settings.Favorites, ""))
        {
            var button = BarButton(FavoriteBook.FolderName(folder), "\uE8B7", folder);
            button.Click += (_, _) =>
            {
                var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                FillFavorites(menu, folder);
                menu.IsOpen = true;
            };
        }
        foreach (var favorite in _settings.Favorites.Where(f => f.Folder.Length == 0))
        {
            var button = BarButton(favorite.Title, null, Redactor.Url(favorite.Url) + WithVpn(favorite));
            button.Click += (_, _) => OpenFavorite(favorite, Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
            button.PreviewMouseUp += (_, a) => { if (a.ChangedButton == MouseButton.Middle) { a.Handled = true; OpenFavorite(favorite, newTab: true); } };
            var menu = new ContextMenu();
            void Add(string text, Action action) { var item = new MenuItem { Header = text }; item.Click += (_, _) => action(); menu.Items.Add(item); }
            Add("Open in new tab", () => OpenFavorite(favorite, newTab: true));
            Add("Change", () => ManageFavorites(favorite));
            Add("Remove", () => { _settings.Favorites.Remove(favorite); FavoritesChanged(); StatusText.Text = $"'{favorite.Title}' was removed from your favorites."; });
            menu.Items.Add(new Separator());
            Add("Manage favorites", () => ManageFavorites());
            Add("Hide bar", ToggleFavoritesBar);
            button.ContextMenu = menu;
        }
        FavoritesEmpty.Visibility = FavoritesBar.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        FitFavoritesBar();
    }

    private Button BarButton(string text, string? glyph, string tip)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        if (glyph is not null) { var icon = Glyph(glyph); icon.Margin = new Thickness(0, 0, 6, 0); content.Children.Add(icon); }
        content.Children.Add(PlainText(text, 150));
        var button = new Button { Content = content, ToolTip = tip, Height = 28, Padding = new Thickness(9, 0, 9, 0), Margin = new Thickness(0, 0, 4, 0), Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0) };
        System.Windows.Automation.AutomationProperties.SetName(button, text);
        FavoritesBar.Children.Add(button);
        return button;
    }

    private void FavoritesBar_SizeChanged(object sender, SizeChangedEventArgs e) => FitFavoritesBar();

    /// <summary>Wat niet op één regel past, valt weg uit de balk en staat onder de knop ».</summary>
    private void FitFavoritesBar() => Dispatcher.InvokeAsync(() =>
    {
        foreach (UIElement child in FavoritesBar.Children) child.Visibility = Visibility.Visible;
        FavoritesBar.UpdateLayout();
        bool more = false;
        foreach (FrameworkElement child in FavoritesBar.Children)
        {
            bool fits = child.TranslatePoint(new Point(), FavoritesBar).Y < 5;
            // Hidden en niet Collapsed: anders schuift de volgende op en is de meting weer fout.
            if (!fits) { child.Visibility = Visibility.Hidden; more = true; }
        }
        FavoritesMore.Visibility = more ? Visibility.Visible : Visibility.Hidden;
    }, DispatcherPriority.Loaded);

    private void FavoritesMore_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = FavoritesMore, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, MaxHeight = Math.Max(300, ActualHeight - 160) };
        var folders = FavoriteBook.SubFolders(_settings.Favorites, "");
        var loose = _settings.Favorites.Where(f => f.Folder.Length == 0).ToList();
        for (int i = 0; i < FavoritesBar.Children.Count; i++)
        {
            if (FavoritesBar.Children[i].Visibility == Visibility.Visible) continue;
            if (i >= folders.Count) { menu.Items.Add(FavoriteItem(loose[i - folders.Count])); continue; }
            var item = new MenuItem { Header = PlainText(FavoriteBook.FolderName(folders[i]), 420), Icon = Glyph("\uE8B7") };
            FillFavorites(item, folders[i]);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }
}

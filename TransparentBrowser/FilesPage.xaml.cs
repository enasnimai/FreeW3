using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TransparentBrowser;

public sealed record FileActions(Func<StoredFile, Task> Open, Func<IReadOnlyList<StoredFile>, Task> Export, Func<IReadOnlyList<string>?, Task> Import, Func<StoredFile, Task> Outside);

/// <summary>Het tabblad Bestanden: wat er in de container zit.</summary>
public partial class FilesPage : UserControl
{
    private readonly FileStore _store;
    private readonly BrowserSettings _settings;
    private readonly FileActions _do;

    public FilesPage(FileStore store, ObservableCollection<ActiveDownload> active, BrowserSettings settings, FileActions actions)
    {
        InitializeComponent();
        (_store, _settings, _do) = (store, settings, actions);
        ActiveList.ItemsSource = active;
        void Refresh() => Dispatcher.InvokeAsync(Fill);
        Loaded += (_, _) => { _store.Changed -= Refresh; _store.Changed += Refresh; Fill(); };
        IsVisibleChanged += (_, _) => { if (IsVisible) Fill(); };
        Unloaded += (_, _) => _store.Changed -= Refresh;
    }

    private List<StoredFile> Chosen => List.SelectedItems.Cast<StoredFile>().ToList();

    private void Fill()
    {
        NoteText.Text = (_settings.Container ? "Downloads komen hier terecht, elk apart versleuteld. Op je pc staan ze pas na Exporteren." : "De container staat uit: downloads gaan gewoon naar je map Downloads. Hier staat wat je zelf importeerde of vroeger downloadde.")
            + (Secrets.Vault is null ? " Zonder slot kan iedereen die met jouw Windows-account werkt, FreeW3 openen." : "");
        var kept = Chosen.Select(f => f.Id).ToHashSet();
        var words = SearchBox.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var shown = _store.Files.Where(f => words.All(w => f.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase) || f.From.Contains(w, StringComparison.CurrentCultureIgnoreCase))).OrderByDescending(f => f.Added).ToList();
        List.ItemsSource = shown;
        foreach (var file in shown.Where(f => kept.Contains(f.Id))) List.SelectedItems.Add(file);
        StateText.Text = $"{shown.Count} van {_store.Files.Count} bestanden, samen {FileKinds.SizeText(_store.Files.Sum(f => f.Size))}.";
        ShowButtons();
    }

    private void ShowButtons()
    {
        int count = List.SelectedItems.Count;
        OpenButton.IsEnabled = RenameButton.IsEnabled = count == 1;
        ExportButton.IsEnabled = RemoveButton.IsEnabled = count > 0;
        OutsideButton.Visibility = _settings.WindowsApps ? Visibility.Visible : Visibility.Collapsed;
        OutsideButton.IsEnabled = count == 1 && !FileKinds.CanRun(Chosen[0].Name);
        if (count != 1) RenamePanel.Visibility = Visibility.Collapsed;
    }

    private void Selection_Changed(object sender, SelectionChangedEventArgs e) => ShowButtons();
    private void Search_Changed(object sender, TextChangedEventArgs e) { if (_store is not null) Fill(); }
    private async void Open_Click(object sender, RoutedEventArgs e) { if (Chosen is [var file]) await _do.Open(file); }
    private async void Export_Click(object sender, RoutedEventArgs e) => await _do.Export(Chosen);
    private async void Import_Click(object sender, RoutedEventArgs e) => await _do.Import(null);
    private async void Outside_Click(object sender, RoutedEventArgs e) { if (Chosen is [var file]) await _do.Outside(file); }
    private void Cancel_Click(object sender, RoutedEventArgs e) => ((ActiveDownload)((FrameworkElement)sender).DataContext).Cancel();

    private async void List_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is StoredFile file) await _do.Open(file);
    }

    private async void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Chosen is [var file]) { e.Handled = true; await _do.Open(file); }
        else if (e.Key == Key.Delete) Remove_Click(sender, e);
        else if (e.Key == Key.F2) Rename_Click(sender, e);
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (Chosen is not [var file]) return;
        NameBox.Text = file.Name;
        RenamePanel.Visibility = Visibility.Visible;
        NameBox.Focus();
        NameBox.Select(0, Path.GetFileNameWithoutExtension(file.Name).Length);
    }

    private void Name_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) RenameSave_Click(sender, e); }

    private void RenameSave_Click(object sender, RoutedEventArgs e)
    {
        if (Chosen is [var file] && NameBox.Text.Trim().Length > 0) _store.Rename(file, NameBox.Text);
        RenamePanel.Visibility = Visibility.Collapsed;
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        var files = Chosen;
        if (files.Count == 0) return;
        if (MessageBox.Show(Window.GetWindow(this)!, $"{(files.Count == 1 ? files[0].Name : $"{files.Count} bestanden")} verwijderen? Dit kan niet ongedaan gemaakt worden.", "Verwijderen", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
            _store.Remove(files);
    }

    private void Page_DragOver(object sender, DragEventArgs e) { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; }
    private async void Page_Drop(object sender, DragEventArgs e) { if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) await _do.Import(paths); }
}

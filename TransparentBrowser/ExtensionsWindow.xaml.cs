using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

public partial class ExtensionsWindow : Window
{
    private readonly MainWindow _browser;

    public ExtensionsWindow(MainWindow browser)
    {
        InitializeComponent();
        _browser = browser;
        Owner = browser;
        ShowList();
    }

    private void ShowList()
    {
        PrivateBox.IsChecked = _browser.ExtensionsInPrivate;
        if (_browser.ExtensionsIdle && MessageText.Text.Length == 0) MessageText.Text = "Privacy staat aan: extensies zijn nu niet actief.";
        List.Children.Clear();
        foreach (var extension in _browser.InstalledExtensions)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 6) };
            void AddButton(string text, Func<Task> action)
            {
                var button = new Button { Content = text, Margin = new Thickness(6, 0, 0, 0) };
                DockPanel.SetDock(button, Dock.Right);
                button.Click += async (_, _) => await RunAsync(action);
                row.Children.Add(button);
            }
            AddButton("Verwijderen", () => _browser.RemoveExtensionAsync(extension));
            if (extension.Page is not null && extension.Enabled) AddButton("Openen", () => { _browser.OpenExtension(extension); Close(); return Task.CompletedTask; });
            AddButton(extension.Enabled ? "Uitzetten" : "Aanzetten", () => _browser.EnableExtensionAsync(extension, !extension.Enabled));
            row.Children.Add(new TextBlock { Text = extension.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = extension.Enabled ? 1 : 0.55 });
            List.Children.Add(row);
        }
        if (List.Children.Count == 0) List.Children.Add(new TextBlock { Text = "Nog geen extensies geïnstalleerd." });
    }

    private async Task RunAsync(Func<Task> action)
    {
        IsEnabled = false;
        MessageText.Text = "Bezig…";
        try { await action(); MessageText.Text = _browser.ExtensionMessage; }
        catch (Exception ex) { MessageText.Text = ex.Message; }
        IsEnabled = true;
        ShowList();
    }

    private async void Install_Click(object sender, RoutedEventArgs e) => await RunAsync(() => _browser.InstallFromStoreAsync(LinkBox.Text, this));

    private async void Private_Click(object sender, RoutedEventArgs e) => await RunAsync(() => _browser.SetExtensionsInPrivateAsync(PrivateBox.IsChecked == true));

    private void Store_Click(object sender, RoutedEventArgs e)
    {
        _browser.OpenStore();
        Close();
    }

    private void FromBrowser_Click(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        var profile = EdgeImport.FindProfile(EdgeImport.UserData((string)button.Tag));
        var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var (folder, info) in profile is null ? [] : EdgeImport.Extensions(profile))
        {
            var item = new MenuItem { Header = new TextBlock { Text = info.Name } };
            item.Click += async (_, _) => await RunAsync(() => _browser.InstallFromFolderAsync(folder, this));
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = $"Geen extensies gevonden in {button.Tag}", IsEnabled = false });
        menu.IsOpen = true;
    }

    private async void Folder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Map met manifest.json" };
        if (dialog.ShowDialog(this) == true) await RunAsync(() => _browser.InstallFromFolderAsync(dialog.FolderName, this));
    }
}

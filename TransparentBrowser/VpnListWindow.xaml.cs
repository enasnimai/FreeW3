using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TransparentBrowser;

/// <summary>De VPN's waarmee je een eigen venster opent.</summary>
public partial class VpnListWindow : Window
{
    private readonly VpnBook _book;
    private readonly BrowserSettings _settings;
    private readonly Func<string, bool> _isOpen;

    public VpnEntry? Chosen { get; private set; }

    public VpnListWindow(VpnBook book, BrowserSettings settings, Func<string, bool> isOpen)
    {
        InitializeComponent();
        (_book, _settings, _isOpen) = (book, settings, isOpen);
        for (int i = 1; i <= 10; i++) MostBox.Items.Add(i);
        MostBox.SelectedItem = Math.Clamp(settings.VpnWindowsMost, 1, 10);
        ShowList(book.Items.FirstOrDefault()?.Id);
    }

    private VpnEntry? Selected => List.SelectedItem as VpnEntry;

    private void ShowList(string? select)
    {
        List.ItemsSource = _book.Items.ToList();
        List.SelectedItem = _book.Items.FirstOrDefault(v => v.Id == select) ?? _book.Items.FirstOrDefault();
        List_Changed(this, null);
    }

    private void List_Changed(object sender, SelectionChangedEventArgs? e)
    {
        OpenButton.IsEnabled = RemoveButton.IsEnabled = RenameButton.IsEnabled = NameBox.IsEnabled = Selected is not null;
        NameBox.Text = Selected?.Name ?? "";
    }

    private void List_DoubleClick(object sender, MouseButtonEventArgs e) { if (e.OriginalSource is DependencyObject from && ItemsControl.ContainerFromElement(List, from) is not null) Open_Click(sender, e); }
    private void Open_Click(object sender, RoutedEventArgs e) { Chosen = Selected; if (Chosen is not null) Close(); }
    private void Most_Changed(object sender, SelectionChangedEventArgs e) { if (MostBox.SelectedItem is int most && most != _settings.VpnWindowsMost) { _settings.VpnWindowsMost = most; _settings.Save(); } }

    private void Try(Action action)
    {
        StateText.Text = "";
        try { action(); }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException or CryptographicException) { StateText.Text = ex.Message; }
    }

    private void File_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "WireGuard configuration (*.conf)|*.conf" };
        if (dialog.ShowDialog(this) != true) return;
        Try(() =>
        {
            if (new FileInfo(dialog.FileName).Length > WireGuardFile.Largest) throw new FormatException("This file is too large for a WireGuard file.");
            ShowList(_book.Add(Path.GetFileNameWithoutExtension(dialog.FileName), File.ReadAllText(dialog.FileName), "").Id);
        });
    }

    private void Proxy_Click(object sender, RoutedEventArgs e) => Try(() =>
    {
        var address = VpnRoute.Parse(ProxyBox.Text);
        ShowList(_book.Add(address.Host, "", address.Address).Id);
        ProxyBox.Clear();
    });

    private void Rename_Click(object sender, RoutedEventArgs e) => Try(() => { if (Selected is { } vpn) { _book.Rename(vpn, NameBox.Text); ShowList(vpn.Id); } });

    private void Remove_Click(object sender, RoutedEventArgs e) => Try(() =>
    {
        if (Selected is not { } vpn) return;
        if (_isOpen(vpn.Id)) { StateText.Text = "The window with this VPN is still open. Close it first."; return; }
        int used = _settings.Favorites.Count(f => VpnBook.For(f, _settings.FolderVpns) == vpn.Id);
        if (MessageBox.Show(this, $"Remove {vpn.Name}?" + (used > 0 ? $"\n\n{(used == 1 ? "1 favorite opens" : $"{used} favorites open")} with this VPN. Until you choose another one for them, FreeW3 does not open them." : ""), "VPN windows", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _book.Remove(vpn);
        ShowList(null);
    });
}

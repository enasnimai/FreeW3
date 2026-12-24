using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TransparentBrowser;

public sealed record ConfigRow(string Name, string Value, string Default, string Text, bool Changed, ConfigItem Item)
{
    public override string ToString() => $"{Name}  {Value}{(Changed ? "  gewijzigd" : "")}";
}

/// <summary>about:config: elke instelling op naam zoeken, wijzigen en terugzetten.</summary>
public partial class ConfigPage : UserControl
{
    private readonly BrowserSettings _settings;
    private readonly BrowserSettings _defaults = new();
    private readonly Func<ConfigItem, string, string?> _write;
    private readonly Func<Task> _restart;

    /// <param name="write">Wijzigt en past meteen toe; geeft terug wat er mis is, of null.</param>
    public ConfigPage(BrowserSettings settings, Func<ConfigItem, string, string?> write, Func<Task> restart)
    {
        InitializeComponent();
        (_settings, _write, _restart) = (settings, write, restart);
        IsVisibleChanged += (_, _) => { if (IsVisible) { ShowList(); SearchBox.Focus(); } };
        ShowList();
    }

    private ConfigItem? Chosen => (List.SelectedItem as ConfigRow)?.Item;

    public void ShowList()
    {
        var chosen = Chosen;
        var words = SearchBox.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var rows = ConfigBook.Items.Select(i => new ConfigRow(i.Name, i.Read(_settings), i.Read(_defaults), i.Text, !i.Internal && i.Read(_settings) != i.Read(_defaults), i))
            .Where(r => (ChangedBox.IsChecked != true || r.Changed) && words.All(w => $"{r.Name} {r.Text}".Contains(w, StringComparison.OrdinalIgnoreCase))).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
        List.ItemsSource = rows;
        List.SelectedItem = rows.FirstOrDefault(r => r.Item == chosen);
        CountText.Text = $"{rows.Count} van {ConfigBook.Items.Length} instellingen";
        ShowItem();
    }

    private void ShowItem()
    {
        var item = Chosen;
        bool open = item is { Elsewhere: "" }, isSwitch = open && item!.IsSwitch(_settings);
        ItemText.Text = item is null ? "Kies een instelling. Dubbelklik zet true en false om." : $"{item.Name}: {item.Text}{(item.Elsewhere.Length > 0 ? $" Wijzigen doe je bij {item.Elsewhere}." : "")}{(item.Choices.Length > 0 ? $" Mogelijk: {string.Join(", ", item.Choices.Select(c => c.Length == 0 ? "(leeg)" : c))}." : "")}{(item.Restart == ConfigRestart.Engine ? " Werkt na het herstarten van de motor." : "")}";
        ValueBox.Text = open ? item!.Read(_settings) : "";
        ValueBox.Visibility = SetButton.Visibility = open && !isSwitch ? Visibility.Visible : Visibility.Collapsed;
        SwitchButton.Visibility = isSwitch ? Visibility.Visible : Visibility.Collapsed;
        ResetButton.IsEnabled = open && item!.Read(_settings) != item.Read(_defaults);
    }

    private void Put(string value)
    {
        if (Chosen is not { } item) return;
        var problem = _write(item, value);
        StateText.Text = problem ?? (item.IsSwitch(_settings) && item.Read(_settings) != value ? $"{item.Name} wordt omgeschakeld…" : null) ?? $"{item.Name} is nu {(item.Read(_settings) is { Length: > 0 } now ? now : "leeg")}.";
        if (problem is null && item.Restart == ConfigRestart.Engine) RestartButton.Visibility = Visibility.Visible;
        if (problem is null) ShowList();
    }

    private void Flip() { if (Chosen is { Elsewhere: "" } item && item.IsSwitch(_settings)) Put(item.Read(_settings) == "true" ? "false" : "true"); }

    private void Search_Changed(object sender, TextChangedEventArgs e) => ShowList();
    private void Changed_Click(object sender, RoutedEventArgs e) => ShowList();
    private void List_Changed(object sender, SelectionChangedEventArgs e) => ShowItem();
    private void Switch_Click(object sender, RoutedEventArgs e) => Flip();
    private void Set_Click(object sender, RoutedEventArgs e) => Put(ValueBox.Text);
    private void Reset_Click(object sender, RoutedEventArgs e) { if (Chosen is { } item) Put(item.Read(_defaults)); }
    private void Value_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) Put(ValueBox.Text); }

    private void List_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source || ItemsControl.ContainerFromElement(List, source) is null) return;
        if (ValueBox.IsVisible) { ValueBox.Focus(); ValueBox.SelectAll(); } else Flip();
    }

    private void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (ValueBox.IsVisible) { ValueBox.Focus(); ValueBox.SelectAll(); } else Flip();
        e.Handled = true;
    }

    private async void Restart_Click(object sender, RoutedEventArgs e)
    {
        RestartButton.Visibility = Visibility.Collapsed;
        StateText.Text = "De motor herstart…";
        await _restart();
        StateText.Text = "De motor is herstart.";
    }
}

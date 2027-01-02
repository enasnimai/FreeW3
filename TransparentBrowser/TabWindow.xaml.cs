using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace TransparentBrowser;

/// <summary>Een tabblad dat uit de browser gesleept is. Motor, adblocker, VPN en privacy blijven die van het hoofdvenster.</summary>
public partial class TabWindow : Window
{
    private readonly Action<TabWindow> _dock;
    private readonly Action<TabWindow, string> _navigate;

    public BrowserTab Tab { get; private set; }

    /// <summary>Volledig scherm voor dit losse venster.</summary>
    public FullScreen Full => _full ??= new FullScreen(this, on => TopArea.Visibility = on ? Visibility.Collapsed : Visibility.Visible);
    private FullScreen? _full;

    /// <summary>Sluiten zonder het tabblad te sluiten: het gaat terug naar het hoofdvenster.</summary>
    public bool Docking { get; set; }

    public TabWindow(BrowserTab tab, Action<TabWindow> dock, Action<TabWindow, string> navigate)
    {
        InitializeComponent();
        (_dock, _navigate, Tab) = (dock, navigate, tab);
        Attach(tab);
    }

    /// <summary>Het venster wordt aan zijn titelbalk versleept: true tijdens het slepen, false bij het loslaten.</summary>
    public event Action<TabWindow, bool>? Dragged;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        bool moving = false;
        ((HwndSource)PresentationSource.FromVisual(this)!).AddHook((IntPtr _, int message, IntPtr _, IntPtr _, ref bool _) =>
        {
            const int Moving = 0x0216, ExitSizeMove = 0x0232;
            if (message == Moving) { moving = true; Dragged?.Invoke(this, true); }
            else if (message == ExitSizeMove && moving)
            {
                moving = false;
                Dispatcher.InvokeAsync(() => Dragged?.Invoke(this, false)); // Pas als Windows klaar is met verplaatsen.
            }
            return IntPtr.Zero;
        });
    }

    /// <summary>Na een herstart van de motor komt hetzelfde adres in een nieuw tabblad terug.</summary>
    public void Attach(BrowserTab tab)
    {
        Tab.PropertyChanged -= Tab_Changed;
        Tab = tab;
        tab.Float = this;
        tab.PropertyChanged += Tab_Changed;
        Refresh();
    }

    private void Tab_Changed(object? sender, PropertyChangedEventArgs e) => Refresh();

    public void Refresh()
    {
        Title = $"{Tab.Title} — FreeW3";
        Navigation.Visibility = Tab.Inner is null ? Visibility.Visible : Visibility.Collapsed;
        var core = Tab.Core;
        BackButton.IsEnabled = core?.CanGoBack == true;
        ForwardButton.IsEnabled = core?.CanGoForward == true;
        if (AddressBox.IsKeyboardFocused) return; // Niet overschrijven terwijl je typt.
        var url = core?.Source is { } source && source != "about:blank" ? source : Tab.StartUrl ?? "";
        AddressBox.Text = StartPage.Shown(url);
    }

    private void Back_Click(object sender, RoutedEventArgs e) => Tab.Core?.GoBack();
    private void Forward_Click(object sender, RoutedEventArgs e) => Tab.Core?.GoForward();
    private void Reload_Click(object sender, RoutedEventArgs e) => Tab.Core?.Reload();
    private void Dock_Click(object sender, RoutedEventArgs e) => _dock(this);

    private void Address_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        var text = AddressBox.Text;
        if (Tab.View is { } view) view.Focus(); // Daarna mag het echte adres weer in het vak komen.
        _navigate(this, text);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Application.Current.MainWindow is MainWindow main && (main.FullKey(Tab, e) || main.PrintKey(Tab, e))) return;
        if (Keyboard.Modifiers != ModifierKeys.Control || Tab.Inner is SshPage terminal && terminal.Takes(e.OriginalSource)) return;
        if (e.Key == Key.W) { e.Handled = true; Close(); }
        if (e.Key == Key.L && Tab.Inner is null) { e.Handled = true; AddressBox.Focus(); AddressBox.SelectAll(); }
    }
}

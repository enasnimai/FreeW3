using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TransparentBrowser;

// Tabbladen slepen: binnen de balk verplaatsen, erbuiten loslaten maakt er een eigen venster van.
public partial class MainWindow
{
    private const string TabFormat = "TransparentBrowser.Tab";
    private Point? _tabPressed;
    private FrameworkElement? _pressedHeader;
    private bool _tabDropped;

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
    private struct NativePoint { public int X, Y; }

    /// <summary>Alle tabbladen, ook die in een eigen venster.</summary>
    private IEnumerable<BrowserTab> AllTabs => _tabs.Concat(_floats.Select(f => f.Tab)).Concat(_panelTab is null ? [] : [_panelTab]);
    private readonly List<TabWindow> _floats = new();

    private Panel HostOf(BrowserTab tab) => tab == _panelTab ? AiHost : tab.Float?.Host ?? (Panel)BrowserHost;

    private static bool InButton(object source)
    {
        for (var o = source as DependencyObject; o is Visual; o = VisualTreeHelper.GetParent(o)) if (o is Button) return true;
        return false;
    }

    private void Tab_LeftDown(object sender, MouseButtonEventArgs e)
    {
        _tabPressed = null;
        if (InButton(e.OriginalSource) || sender is not FrameworkElement { DataContext: BrowserTab tab } header) return;
        // Een lijstregel die geen toetsenbordfocus mag krijgen, kiest WPF niet zelf bij een klik.
        TabList.SelectedItem = tab;
        (_tabPressed, _pressedHeader) = (e.GetPosition(this), header);
        header.CaptureMouse(); // Ook een snelle ruk naar buiten blijft zo te volgen.
    }

    private void Tab_LeftUp(object sender, MouseButtonEventArgs e)
    {
        _tabPressed = null;
        ((FrameworkElement)sender).ReleaseMouseCapture();
    }

    private void Tab_MouseMove(object sender, MouseEventArgs e)
    {
        if (_tabPressed is not { } start || _pressedHeader is not { } header || e.LeftButton != MouseButtonState.Pressed) return;
        var moved = e.GetPosition(this) - start;
        if (Math.Abs(moved.X) < 6 && Math.Abs(moved.Y) < 6) return;
        _tabPressed = null;
        if (header.DataContext is not BrowserTab tab) return;
        bool cancelled = false;
        void Watch(object s, QueryContinueDragEventArgs a) => cancelled |= a.EscapePressed;
        void Cursor(object s, GiveFeedbackEventArgs a)
        {
            // Buiten de balk is loslaten net de bedoeling: geen verbodsteken.
            a.UseDefaultCursors = false;
            Mouse.SetCursor(Cursors.Hand);
            a.Handled = true;
        }
        header.QueryContinueDrag += Watch;
        header.GiveFeedback += Cursor;
        _tabDropped = false;
        Mouse.Capture(null);
        try { DragDrop.DoDragDrop(header, new DataObject(TabFormat, tab), DragDropEffects.Move); }
        finally
        {
            header.QueryContinueDrag -= Watch;
            header.GiveFeedback -= Cursor;
        }
        if (_tabDropped || cancelled || tab.IsClosed || !_tabs.Contains(tab)) return;
        GetCursorPos(out var at);
        var point = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice.Transform(new Point(at.X, at.Y)) ?? new Point(at.X, at.Y);
        Dispatcher.InvokeAsync(() => Detach(tab, point));
    }

    private void TabBar_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(TabFormat)) return;
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
    }

    private void TabBar_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(TabFormat) is not BrowserTab tab || !_tabs.Contains(tab)) return;
        e.Handled = true;
        _tabDropped = true;
        int from = _tabs.IndexOf(tab), to = _tabs.Count - 1;
        for (int i = 0; i < _tabs.Count; i++)
            if (TabList.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement item && e.GetPosition(item).X < item.ActualWidth) { to = i; break; }
        if (to != from) _tabs.Move(from, to);
    }

    // ---- Los en terug ----

    private async void Detach(BrowserTab tab, Point at)
    {
        if (_tabs.Count == 1)
        {
            StatusText.Text = "This is the only tab. Open a second one first to detach this one.";
            return;
        }
        try
        {
            int index = _tabs.IndexOf(tab);
            bool active = tab == _tab;
            _tabs.Remove(tab);
            if (active) await ShowTabAsync(_tabs[Math.Min(index, _tabs.Count - 1)]);
            var window = new TabWindow(tab, w => Dock(w), (w, text) => Go(w.Tab, text)) { Left = at.X - 120, Top = at.Y - 20 };
            _floats.Add(window);
            window.Dragged += Float_Dragged;
            ShowDockAll();
            window.Closing += (_, _) => FloatClosed(window); // Voor het sluiten: daarna is de pagina al weg.
            foreach (var part in new FrameworkElement?[] { tab.View, tab.Inner }.OfType<FrameworkElement>())
            {
                BrowserHost.Children.Remove(part);
                window.Host.Children.Add(part);
                part.Visibility = Visibility.Visible;
            }
            window.Show();
            window.Activate();
            SizeTabs();
            await LoadFloatAsync(window);
        }
        catch (Exception ex) { StatusText.Text = $"Could not detach: {ex.Message}"; }
    }

    private async Task LoadFloatAsync(TabWindow window)
    {
        var tab = window.Tab;
        if (tab.Inner is not null || _environment is null) return;
        await (tab.Ready ??= CreateViewAsync(tab));
        window.Refresh();
    }

    // ---- Een los venster terug op de balk slepen ----

    /// <returns>De plaats tussen de tabbladen onder de muis, of null als die niet boven de balk staat.</returns>
    private int? TabPlace()
    {
        if (WindowState == WindowState.Minimized || !GetCursorPos(out var at)) return null;
        var bar = TabBar.PointFromScreen(new Point(at.X, at.Y));
        if (bar.X < 0 || bar.Y < -34 || bar.X > TabBar.ActualWidth || bar.Y > TabBar.ActualHeight + 8) return null; // De eigen titelbalk telt mee.
        for (int i = 0; i < _tabs.Count; i++)
            if (TabList.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement item && item.PointFromScreen(new Point(at.X, at.Y)).X < item.ActualWidth / 2) return i;
        return _tabs.Count;
    }

    private void Float_Dragged(TabWindow window, bool moving)
    {
        var place = TabPlace();
        if (moving && place is not null) TabBar.SetResourceReference(System.Windows.Controls.Panel.BackgroundProperty, "AccentFillColorTertiaryBrush");
        else TabBar.Background = Brushes.Transparent;
        if (!moving && place is { } index && _floats.Contains(window)) Dock(window, index);
    }

    private void ShowDockAll() => DockAllButton.Visibility = _floats.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    private void DockAll_Click(object sender, RoutedEventArgs e) { foreach (var window in _floats.ToList()) Dock(window); }

    private async void Dock(TabWindow window, int? place = null)
    {
        var tab = window.Tab;
        if (window.Full.On) LeaveFull(tab); // Voor het verhuizen: de speler hoort bij dat venster.
        window.Docking = true;
        foreach (var part in new FrameworkElement?[] { tab.View, tab.Inner }.OfType<FrameworkElement>())
        {
            window.Host.Children.Remove(part);
            BrowserHost.Children.Add(part);
        }
        _floats.Remove(window);
        tab.Float = null;
        _tabs.Insert(Math.Clamp(place ?? _tabs.Count, 0, _tabs.Count), tab);
        ShowDockAll();
        window.Close();
        Activate();
        try { await ShowTabAsync(tab); }
        catch (Exception ex) { StatusText.Text = $"Could not show the tab: {ex.Message}"; }
    }

    private async void FloatClosed(TabWindow window)
    {
        if (window.Docking || _closing) return;
        _floats.Remove(window);
        ShowDockAll();
        RememberClosed(window.Tab);
        try { await DisposeTabAsync(window.Tab); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { }
    }
}

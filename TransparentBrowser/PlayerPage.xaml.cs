using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace TransparentBrowser;

/// <summary>Een video in een tabblad, afgespeeld door VLC in een apart proces.</summary>
public partial class PlayerPage : UserControl
{
    private readonly VideoHost _host = new();
    private VlcPlayer? _player;
    private bool _dragging, _filling;
    private string _state = "";

    private readonly PlayerActions _actions;
    private readonly string _folder, _name;
    private readonly bool _sound; // Muziek: geen beeld.
    private bool _muted;

    public StoredFile? File { get; }

    public PlayerPage(string folder, Stream media, string name, StoredFile? file, PlayerActions actions)
    {
        InitializeComponent();
        (File, _folder, _name, _actions) = (file, folder, name, actions);
        _sound = Path.GetExtension(name).ToLowerInvariant() is ".mp3" or ".m4a" or ".aac" or ".ogg" or ".oga" or ".opus" or ".wav" or ".flac" or ".wma" or ".mka";
        BuildAdvanced();
        Screen.Child = _host;
        MessageText.Text = "Loading…";
        _watch.Tick += (_, _) => Watch();
        Loaded += (_, _) => Focus();
        _host.Clicked += twice => Click(twice);
        _host.Ready += window =>
        {
            if (_player is not null) return;
            _player = new VlcPlayer(folder, window, media);
            _player.Changed += state => Dispatcher.InvokeAsync(() => Show(state));
            _player.Pictured += picture => Dispatcher.InvokeAsync(() => SavePictureAsync(picture));
            _player.Exited += () => Dispatcher.InvokeAsync(() => { (_state, MessageText.Text) = ("fout", "VLC stopped. Close this tab and open the file again."); _host.Visibility = Visibility.Collapsed; });
            SendVolume();
        };
    }

    // ---- Volledig scherm ----

    public event Action? FullScreenAsked;
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private bool _full;
    private CursorPoint _mouse;
    private DateTime _moved;

    /// <summary>De bediening gaat boven op het beeld, en verdwijnt als de muis stilstaat.</summary>
    public void ShowFull(bool on)
    {
        if (on == _full) return;
        _full = on;
        Dress(on);
        FullButton.Content = on ? "\uE73F" : "\uE740";
        FullButton.ToolTip = on ? "Exit full screen (Esc)" : "Full screen (F)";
        AutomationProperties.SetName(FullButton, on ? "Exit full screen" : "Full screen");
        if (on)
        {
            Layout.Children.Remove(ControlBar);
            FullPopup.Child = ControlBar;
            GetCursorPos(out _mouse);
            _moved = DateTime.UtcNow;
            _watch.Start();
        }
        else
        {
            _watch.Stop();
            FullPopup.IsOpen = false;
            FullPopup.Child = null;
            ControlBar.Width = double.NaN;
            Layout.Children.Insert(0, ControlBar);
            _host.HideMouse = false;
            Cursor = null;
        }
        Dispatcher.InvokeAsync(() => Focus(), DispatcherPriority.Input);
    }

    private void Watch()
    {
        // Boven het beeld van VLC komen er geen muisberichten binnen; de plaats van de muis is wel altijd te vragen.
        if (GetCursorPos(out var now) && (Math.Abs(now.X - _mouse.X) > 2 || Math.Abs(now.Y - _mouse.Y) > 2)) (_mouse, _moved) = (now, DateTime.UtcNow);
        bool busy = ControlBar.IsMouseOver || _dragging || ListOpen || AdvancedButton.IsChecked == true && ControlBar.IsKeyboardFocusWithin;
        bool show = (busy || DateTime.UtcNow - _moved < TimeSpan.FromSeconds(3)) && Window.GetWindow(this)?.IsActive == true;
        if (show)
        {
            ControlBar.Width = Layout.ActualWidth;
            ControlBar.Measure(new Size(Layout.ActualWidth, double.PositiveInfinity));
            FullPopup.VerticalOffset = Layout.ActualHeight - ControlBar.DesiredSize.Height;
        }
        FullPopup.IsOpen = show;
        _host.HideMouse = !show && Window.GetWindow(this)?.IsActive == true;
        Cursor = _host.HideMouse ? Cursors.None : null;
    }

    /// <summary>In volledig scherm is de bediening donker: een witte balk stoort tijdens een film.</summary>
    private void Dress(bool dark)
    {
        ControlBar.Resources.MergedDictionaries.Clear();
        if (dark && !SystemParameters.HighContrast) ControlBar.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Dark.xaml") });
    }

    private bool ListOpen => new[] { AudioBox, SubtitleBox, SpeedBox, AspectBox, CropBox, _soundBox }.Any(b => b?.IsDropDownOpen == true);

    private void Full_Click(object sender, RoutedEventArgs e) => FullScreenAsked?.Invoke();
    private void Screen_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => Click(e.ClickCount == 2);

    private void Click(bool twice)
    {
        Window.GetWindow(this)?.Activate();
        Focus();
        if (twice) Dispatcher.InvokeAsync(() => FullScreenAsked?.Invoke());
    }

    private void Page_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (ListOpen) return;
        if (AdvancedKey(e)) { e.Handled = true; return; }
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.Key == Key.F && !e.IsRepeat || e.Key == Key.Escape && _full) { e.Handled = true; FullScreenAsked?.Invoke(); }
        else if (e.Key == Key.Space && !e.IsRepeat) { e.Handled = true; Play_Click(sender, e); }
    }

    public void Stop() { _closed.Cancel(); _watch.Stop(); FullPopup.IsOpen = false; _player?.Dispose(); _host.Dispose(); }

    private void Show(VlcState state)
    {
        if (state.State != _state)
        {
            _state = state.State;
            PlayButton.Content = _state is "speelt" or "laden" ? "\uE769" : "\uE768";
            ExportButton.Visibility = _state == "fout" && _actions.Export is not null ? Visibility.Visible : Visibility.Collapsed;
            MessageText.Text = _state switch { "laden" => _sound ? "" : "Loading…", "fout" => _actions.Export is null ? "VLC cannot play this file." : "VLC cannot play this file.\n\nYou can export it to your PC and open it with another program, at your own risk. Outside FreeW3 it is not encrypted or protected.", _ => _sound ? _name : "" };
            if (_state == "fout") _host.Visibility = Visibility.Collapsed;
        }
        (_time, _length) = (state.Time, state.Length);
        if (_picture != (state.Width, state.Height) || _picture.Width == 0) { _picture = (state.Width, state.Height); Fit(); }
        _filling = true;
        TimeSlider.Maximum = Math.Max(1, state.Length);
        if (!_dragging) TimeSlider.Value = state.State == "klaar" ? state.Length : state.Time;
        TimeText.Text = $"{Clock(_dragging ? (long)TimeSlider.Value : (long)TimeSlider.Value)} / {Clock(state.Length)}";
        Fill(AudioBox, state.Audio, state.AudioNow);
        Fill(SubtitleBox, _lines is null ? state.Subtitles : [.. state.Subtitles.DefaultIfEmpty(new(-1, "Off")), new(OwnLines, _lines)], _lines is not null && _ownLines ? OwnLines : state.SubtitleNow);
        _filling = false;
    }

    private static void Fill(ComboBox box, List<VlcTrack> tracks, int now)
    {
        box.Visibility = tracks.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (box.ItemsSource is not List<VlcTrack> old || !old.SequenceEqual(tracks)) (box.ItemsSource, box.DisplayMemberPath) = (tracks, nameof(VlcTrack.Name));
        if (!box.IsDropDownOpen) box.SelectedItem = tracks.FirstOrDefault(t => t.Id == now);
    }

    private static string Clock(long ms) { var t = TimeSpan.FromMilliseconds(ms); return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss"); }

    private void Play_Click(object sender, RoutedEventArgs e) => _player?.Send(_state is "speelt" or "laden" ? "pause" : "play");
    private void Volume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => SendVolume();
    private void SendVolume() => _player?.Send($"volume {(_muted ? 0 : (int)VolumeSlider.Value)}");
    private void Audio_Changed(object sender, SelectionChangedEventArgs e) { if (!_filling && AudioBox.SelectedItem is VlcTrack track) _player?.Send($"audio {track.Id}"); }
    private void Subtitle_Changed(object sender, SelectionChangedEventArgs e) { if (!_filling && SubtitleBox.SelectedItem is VlcTrack track) ChooseLines(track.Id); }

    private const int OwnLines = -1000; // Het eigen bestand, naast de ondertitels in de film zelf.
    private bool _ownLines;
    private void ChooseLines(int id)
    {
        _ownLines = id == OwnLines;
        _player?.Send($"own {(_ownLines ? 1 : 0)}");
        _player?.Send($"subtitle {(_ownLines ? -1 : id)}");
    }
    private void Time_Down(object sender, MouseButtonEventArgs e) => _dragging = true;
    private void Time_Up(object sender, MouseButtonEventArgs e) { _dragging = false; _player?.Send($"time {(long)TimeSlider.Value}"); }
    private void Time_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) { if (!_filling && !_dragging) _player?.Send($"time {(long)e.NewValue}"); }

    [StructLayout(LayoutKind.Sequential)] private struct CursorPoint { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out CursorPoint at);

    /// <summary>Een leeg zwart venster waarin het andere proces tekent.</summary>
    private sealed class VideoHost : HwndHost
    {
        public event Action<nint>? Ready;

        protected override HandleRef BuildWindowCore(HandleRef parent)
        {
            const uint Child = 0x40000000, Visible = 0x10000000, ClipChildren = 0x02000000, Black = 4;
            var window = CreateWindowEx(0, "static", "", Child | Visible | ClipChildren | Black, 0, 0, 100, 100, parent.Handle, 0, 0, 0);
            Dispatcher.InvokeAsync(() => Ready?.Invoke(window));
            return new HandleRef(this, window);
        }

        public event Action<bool>? Clicked; // true: dubbelklik.
        public bool HideMouse { get; set; }

        /// <summary>Het venster van VLC neemt geen muis aan, dus alles komt hier terecht. WPF merkt daar niets van.</summary>
        protected override nint WndProc(nint window, int message, nint first, nint second, ref bool handled)
        {
            const int SetCursorMessage = 0x20, HitTest = 0x84, Down = 0x201, Double = 0x203;
            switch (message)
            {
                case HitTest: handled = true; return 1; // Gewoon binnen het venster; anders laat Windows de muis erdoor vallen.
                case SetCursorMessage: handled = true; SetCursor(HideMouse ? 0 : LoadCursor(0, 32512)); return 1;
                case Down or Double: handled = true; Clicked?.Invoke(message == Double); return 0;
            }
            return base.WndProc(window, message, first, second, ref handled);
        }

        [DllImport("user32.dll")] private static extern nint SetCursor(nint cursor);
        [DllImport("user32.dll", EntryPoint = "LoadCursorW")] private static extern nint LoadCursor(nint instance, nint name);

        protected override void DestroyWindowCore(HandleRef window) => DestroyWindow(window.Handle);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowEx(uint extra, string type, string name, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint data);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    }
}

using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace TransparentBrowser;

/// <summary>Een video in een tabblad, afgespeeld door VLC in een apart proces.</summary>
public partial class PlayerPage : UserControl
{
    private readonly VideoHost _host = new();
    private VlcPlayer? _player;
    private bool _dragging, _filling;
    private string _state = "";

    public StoredFile? File { get; }

    public PlayerPage(string folder, Stream media, StoredFile? file)
    {
        InitializeComponent();
        File = file;
        Screen.Child = _host;
        MessageText.Text = "Laden…";
        _host.Ready += window =>
        {
            if (_player is not null) return;
            _player = new VlcPlayer(folder, window, media);
            _player.Changed += state => Dispatcher.InvokeAsync(() => Show(state));
            _player.Exited += () => Dispatcher.InvokeAsync(() => { (_state, MessageText.Text) = ("fout", "VLC is gestopt. Sluit dit tabblad en open het bestand opnieuw."); _host.Visibility = Visibility.Collapsed; });
            _player.Send("volume 80");
        };
    }

    public void Stop() { _player?.Dispose(); _host.Dispose(); }

    private void Show(VlcState state)
    {
        if (state.State != _state)
        {
            _state = state.State;
            PlayButton.Content = _state is "speelt" or "laden" ? "\uE769" : "\uE768";
            MessageText.Text = _state switch { "laden" => "Laden…", "fout" => "VLC kan dit bestand niet afspelen.", _ => "" };
            if (_state == "fout") _host.Visibility = Visibility.Collapsed;
        }
        _filling = true;
        TimeSlider.Maximum = Math.Max(1, state.Length);
        if (!_dragging) TimeSlider.Value = state.State == "klaar" ? state.Length : state.Time;
        TimeText.Text = $"{Clock(_dragging ? (long)TimeSlider.Value : (long)TimeSlider.Value)} / {Clock(state.Length)}";
        Fill(AudioBox, state.Audio, state.AudioNow);
        Fill(SubtitleBox, state.Subtitles, state.SubtitleNow);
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
    private void Volume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => _player?.Send($"volume {(int)e.NewValue}");
    private void Audio_Changed(object sender, SelectionChangedEventArgs e) { if (!_filling && AudioBox.SelectedItem is VlcTrack track) _player?.Send($"audio {track.Id}"); }
    private void Subtitle_Changed(object sender, SelectionChangedEventArgs e) { if (!_filling && SubtitleBox.SelectedItem is VlcTrack track) _player?.Send($"subtitle {track.Id}"); }
    private void Time_Down(object sender, MouseButtonEventArgs e) => _dragging = true;
    private void Time_Up(object sender, MouseButtonEventArgs e) { _dragging = false; _player?.Send($"time {(long)TimeSlider.Value}"); }
    private void Time_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) { if (!_filling && !_dragging) _player?.Send($"time {(long)e.NewValue}"); }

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

        protected override void DestroyWindowCore(HandleRef window) => DestroyWindow(window.Handle);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowEx(uint extra, string type, string name, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint data);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    }
}

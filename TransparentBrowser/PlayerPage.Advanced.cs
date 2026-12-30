using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TransparentBrowser;

/// <summary>Wat de speler van FreeW3 nodig heeft.</summary>
/// <param name="Again">Een tweede lezer van dezelfde film, om een stuk te bewaren; null als dat niet kan.</param>
/// <param name="Save">Bewaart versleuteld in Files en geeft de naam terug. Komt er niets binnen, dan blijft er niets staan.</param>
/// <param name="PickLines">Een ondertitelbestand kiezen.</param>
public sealed record PlayerActions(Func<Stream>? Again, Func<Stream, string, Task<StoredFile?>> Save, Action<StoredFile> Discard, Func<(string Name, byte[] Data)?> PickLines, Action<string> Say, Func<Task>? Export);

// De knoppen onder Advanced.
public partial class PlayerPage
{
    private static readonly string[] Shapes = ["Normal", "16:9", "4:3", "16:10", "235:100", "1:1"];
    private static readonly string[] Speeds = ["0.25×", "0.5×", "0.75×", "1×", "1.25×", "1.5×", "2×", "3×", "4×"];
    private static readonly string[] Bands = ["60", "170", "310", "600", "1k", "3k", "6k", "12k", "14k", "16k"];
    private static readonly (string Name, int[] Levels)[] Sounds =
    [
        ("Normal", [0, 0, 0, 0, 0, 0, 0, 0, 0, 0]), ("More bass", [8, 7, 5, 2, 0, 0, 0, 0, 0, 0]), ("More treble", [0, 0, 0, 0, 0, 2, 4, 6, 7, 7]),
        ("Voices", [-4, -3, 0, 4, 6, 6, 4, 1, -1, -2]), ("Night", [-6, -4, -1, 2, 4, 4, 2, 0, -3, -4]), ("Music", [5, 3, 0, -1, -1, 0, 2, 4, 5, 5])
    ];
    private readonly List<Slider> _light = [], _bands = [];
    private ComboBox? _soundBox;
    private int _audioLate, _textLate;
    private long _time, _length, _repeatFrom = -1, _recordFrom = -1;
    private bool _repeating, _resetting;
    private int _saving;
    private (int Width, int Height) _picture;
    private string? _lines; // De naam van het eigen ondertitelbestand.
    private readonly CancellationTokenSource _closed = new();

    private void BuildAdvanced()
    {
        (SpeedBox.ItemsSource, SpeedBox.SelectedIndex) = (Speeds, 3);
        (AspectBox.ItemsSource, AspectBox.SelectedIndex) = (Shapes.Select(Label).ToList(), 0);
        (CropBox.ItemsSource, CropBox.SelectedIndex) = (Shapes.Select(Label).ToList(), 0);
        if (_actions.Again is null) { RecordButton.IsEnabled = false; ToolTipService.SetShowOnDisabled(RecordButton, true); RecordButton.ToolTip = "Recording works when the whole file is in Files."; }
        if (_sound) foreach (var element in new FrameworkElement[] { PictureButton, FrameButton, AspectBox, CropBox, LinesButton }) element.IsEnabled = false;

        static string Label(string shape) => shape == "235:100" ? "Cinema 2.35:1" : shape;
        Slider Tune(string name, double from, double to, double value, double width, Orientation way)
        {
            var slider = new Slider { Minimum = from, Maximum = to, Value = value, SmallChange = 1, LargeChange = 5, Orientation = way, AutoToolTipPlacement = System.Windows.Controls.Primitives.AutoToolTipPlacement.TopLeft };
            if (way == Orientation.Horizontal) slider.Width = width; else slider.Height = width;
            AutomationProperties.SetName(slider, name);
            slider.ValueChanged += (_, _) => { if (!_resetting) SendTune(); };
            return slider;
        }
        var image = new StackPanel { Margin = new Thickness(0, 0, 26, 0) };
        foreach (var name in (string[])["Brightness", "Contrast", "Colour", "Gamma"])
        {
            var slider = Tune(name, name == "Gamma" ? 20 : 0, 200, 100, 170, Orientation.Horizontal);
            _light.Add(slider);
            image.Children.Add(new DockPanel { Children = { new TextBlock { Text = name, Width = 82, VerticalAlignment = VerticalAlignment.Center }, slider } });
        }
        image.IsEnabled = !_sound;
        var bands = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var band in Bands)
        {
            var slider = Tune($"Equalizer {band} Hz", -20, 20, 0, 96, Orientation.Vertical);
            slider.HorizontalAlignment = HorizontalAlignment.Center;
            _bands.Add(slider);
            bands.Children.Add(new StackPanel { Width = 38, Children = { slider, new TextBlock { Text = band, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center } } });
        }
        _soundBox = new ComboBox { ItemsSource = Sounds.Select(s => s.Name).ToList(), SelectedIndex = 0, Width = 130, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 12, 0) };
        AutomationProperties.SetName(_soundBox, "Equalizer");
        AutomationProperties.SetAutomationId(_soundBox, "EqualizerBox");
        _soundBox.SelectionChanged += (_, _) =>
        {
            if (_resetting || _soundBox.SelectedIndex < 0) return;
            Quietly(() => { for (int i = 0; i < 10; i++) _bands[i].Value = Sounds[_soundBox.SelectedIndex].Levels[i]; });
            SendTune();
        };
        TunePanel.Children.Add(image);
        TunePanel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = "Equalizer", Margin = new Thickness(0, 6, 8, 0) }, _soundBox, bands } });
    }

    private void Quietly(Action change) { _resetting = true; try { change(); } finally { _resetting = false; } }

    private void SendTune()
    {
        string Numbers(IEnumerable<Slider> sliders) => string.Join(' ', sliders.Select(s => ((int)s.Value).ToString(CultureInfo.InvariantCulture)));
        if (!_sound) _player?.Send("light " + Numbers(_light));
        // De voorversterking gaat omlaag met de hoogste band, anders kraakt het.
        _player?.Send(_bands.All(b => (int)b.Value == 0) ? "equalizer" : $"equalizer {-Math.Max(0, (int)_bands.Max(b => b.Value))} {Numbers(_bands)}");
    }

    private void Advanced_Toggled(object sender, RoutedEventArgs e) { AdvancedPanel.Visibility = AdvancedButton.IsChecked == true ? Visibility.Visible : Visibility.Collapsed; if (_full) Watch(); }
    private void Tune_Toggled(object sender, RoutedEventArgs e) => TunePanel.Visibility = TuneCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    private void Frame_Click(object sender, RoutedEventArgs e) => _player?.Send("frame");
    private void Jump_Click(object sender, RoutedEventArgs e) => Jump(int.Parse((string)((Button)sender).Tag, CultureInfo.InvariantCulture));
    private void Jump(int seconds) => _player?.Send($"time {Math.Clamp(_time + seconds * 1000L, 0, Math.Max(0, _length - 500))}");

    private void Speed_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (SpeedBox.SelectedItem is string text) _player?.Send($"rate {(int)(double.Parse(text.TrimEnd('×'), CultureInfo.InvariantCulture) * 100)}");
    }

    private void Shape_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_resetting || AspectBox.SelectedIndex < 0 || CropBox.SelectedIndex < 0) return;
        _player?.Send("aspect " + Shape(AspectBox));
        _player?.Send("crop " + Shape(CropBox));
        Fit();
    }

    private static string Shape(ComboBox box) => box.SelectedIndex <= 0 ? "" : Shapes[box.SelectedIndex];

    // ---- Het venster precies even groot als het beeld ----

    private void Stage_SizeChanged(object sender, SizeChangedEventArgs e) => Fit();

    private void Fit()
    {
        double wide = Stage.ActualWidth, high = Stage.ActualHeight;
        if (wide < 2 || high < 2) return;
        if (_picture.Width == 0)
        {
            // VLC noemt geen maten: dan toch het hele vak, liever dan geen beeld.
            bool all = !_sound && _time > 4000;
            (Screen.Width, Screen.Height) = all ? (wide, high) : (2, 2);
            return;
        }
        double ratio = Ratio(Shape(CropBox)) ?? Ratio(Shape(AspectBox)) ?? (double)_picture.Width / _picture.Height;
        (Screen.Width, Screen.Height) = FitIn(wide, high, ratio);
    }

    /// <summary>De grootste maat met deze verhouding die erin past, in hele punten.</summary>
    public static (double Width, double Height) FitIn(double wide, double high, double ratio) =>
        wide / high > ratio ? (Math.Max(2, Math.Round(high * ratio)), high) : (wide, Math.Max(2, Math.Round(wide / ratio)));

    private static double? Ratio(string shape) => shape.Split(':') is [var a, var b] ? double.Parse(a, CultureInfo.InvariantCulture) / double.Parse(b, CultureInfo.InvariantCulture) : null;

    // ---- Gelijkzetten ----

    private void Late_Click(object sender, RoutedEventArgs e) { var parts = ((string)((Button)sender).Tag).Split(' '); Late(parts[0] == "audio", int.Parse(parts[1], CultureInfo.InvariantCulture)); }

    private void Late(bool audio, int step)
    {
        if (audio) _audioLate = Math.Clamp(_audioLate + step, -60_000, 60_000); else _textLate = Math.Clamp(_textLate + step, -60_000, 60_000);
        ShowLate();
        _player?.Send(audio ? $"audiolate {_audioLate}" : $"textlate {_textLate}");
        _actions.Say(audio ? AudioLateText.Text : TextLateText.Text);
    }

    private void ShowLate()
    {
        static string Sign(int ms) => ms > 0 ? $"+{ms} ms" : $"{ms} ms";
        (AudioLateText.Text, TextLateText.Text) = ($"Sound {Sign(_audioLate)}", $"Subtitles {Sign(_textLate)}");
    }

    // ---- Eigen ondertitels ----

    private void Lines_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_actions.PickLines() is not { } picked) return;
            var lines = Subtitles.Parse(picked.Data);
            if (lines.Count == 0) { _actions.Say($"There are no subtitles in {picked.Name} that FreeW3 can read."); return; }
            var json = JsonSerializer.Serialize(lines);
            if (json.Length > 3_000_000) { _actions.Say($"{picked.Name} is too large for subtitles."); return; }
            _lines = picked.Name;
            _player?.Send("lines " + json);
            ChooseLines(OwnLines);
            _actions.Say($"Subtitles: {picked.Name}, {lines.Count} lines.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { _actions.Say($"Could not read the subtitles: {ex.Message}"); }
    }

    // ---- Herhalen ----

    private void Repeat_Click(object sender, RoutedEventArgs e)
    {
        if (_repeating) { (_repeating, _repeatFrom) = (false, -1); _player?.Send("repeat"); }
        else if (_repeatFrom < 0) _repeatFrom = _time;
        else if (_time - _repeatFrom < 500) { _repeatFrom = -1; _actions.Say("The end must come after the start. Click Repeat again at the start."); }
        else { _repeating = true; _player?.Send($"repeat {_repeatFrom} {_time}"); _actions.Say($"Repeats {Clock(_repeatFrom)} to {Clock(_time)}."); }
        RepeatButton.Content = _repeating ? "Stop repeating" : _repeatFrom >= 0 ? $"Repeat from {Clock(_repeatFrom)} to…" : "Repeat A–B";
    }

    // ---- Opnemen en schermafbeelding ----

    /// <summary>Een stuk van de film gaat onveranderd naar Files: zelfde kwaliteit, en meteen versleuteld.</summary>
    private async void Record_Click(object sender, RoutedEventArgs e)
    {
        if (_recordFrom < 0) { _recordFrom = _time; ShowRecord(); return; }
        long from = _recordFrom, to = _time;
        _recordFrom = -1;
        ShowRecord();
        if (to - from < 500) { _actions.Say("Nothing was saved: the end must come after the start."); return; }
        if (_actions.Again is not { } again) return;
        _saving++;
        var name = $"{Path.GetFileNameWithoutExtension(_name)} {Stamp(from)}-{Stamp(to)}";
        try
        {
            _actions.Say($"Saving {Clock(from)} to {Clock(to)}…");
            StoredFile? file = null;
            // Een ts past bij bijna elke film; een mkv kan ook de rest, zoals AV1 en Opus.
            foreach (var mux in (string[])["ts", "mkv"])
            {
                await using var media = again();
                try { file = await VlcCut.RunAsync(_folder, media, from, to, mux, data => _actions.Save(data, $"{name}.{mux}"), _closed.Token); }
                catch (IOException) when (mux == "ts") { }
                if (file is { Size: > 20_000 }) break;
                if (file is not null) _actions.Discard(file);
                file = null;
            }
            _actions.Say(file is null ? "VLC could not save this part." : $"Saved in Files: {file.Name}. It starts at the nearest full image, so sometimes a little earlier or later.");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception) { _actions.Say($"Could not save this part: {ex.Message}"); }
        finally { _saving--; }
    }

    private void ShowRecord() => RecordButton.Content = _recordFrom < 0 ? "Record" : $"● Save from {Clock(_recordFrom)} to now";

    private void Picture_Click(object sender, RoutedEventArgs e)
    {
        if (_sound || _picture.Width == 0 || !PictureButton.IsEnabled) return;
        PictureButton.IsEnabled = false;
        _pictureTime = _time;
        _actions.Say("Taking the picture…");
        _player?.Send("picture");
    }

    private long _pictureTime;

    private async Task SavePictureAsync(VlcPicture? picture)
    {
        try
        {
            if (picture is null) { _actions.Say("VLC could not take a picture here."); return; }
            var data = await Task.Run(() =>
            {
                var image = BitmapSource.Create(picture.Width, picture.Height, 96, 96, PixelFormats.Bgr32, null, picture.Pixels, picture.Width * 4);
                var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } };
                var png = new MemoryStream();
                encoder.Save(png);
                png.Position = 0;
                return png;
            });
            if (await _actions.Save(data, $"{Path.GetFileNameWithoutExtension(_name)} {Stamp(_pictureTime)}.png") is { } file) _actions.Say($"Saved in Files: {file.Name}, {picture.Width} × {picture.Height}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _actions.Say($"Could not save the picture: {ex.Message}"); }
        finally { PictureButton.IsEnabled = true; }
    }

    private static string Stamp(long ms) => TimeSpan.FromMilliseconds(ms).ToString(@"h\.mm\.ss");

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        Quietly(() =>
        {
            (SpeedBox.SelectedIndex, AspectBox.SelectedIndex, CropBox.SelectedIndex, _soundBox!.SelectedIndex) = (3, 0, 0, 0);
            foreach (var slider in _light) slider.Value = 100;
            foreach (var slider in _bands) slider.Value = 0;
        });
        (_audioLate, _textLate) = (0, 0);
        ShowLate();
        _player?.Send("audiolate 0");
        _player?.Send("textlate 0");
        Shape_Changed(sender, null!);
        SendTune();
    }

    private async void Export_Click(object sender, RoutedEventArgs e) { if (_actions.Export is { } export) await export(); }

    /// <summary>De toetsen van VLC.</summary>
    private bool AdvancedKey(KeyEventArgs e)
    {
        bool shift = Keyboard.Modifiers == ModifierKeys.Shift;
        if (Keyboard.Modifiers != ModifierKeys.None && !shift) return false;
        // Pijltjes horen bij een schuif als je die aan het verzetten bent.
        bool sliding = Keyboard.FocusedElement is Slider slider && slider != TimeSlider && slider != VolumeSlider;
        switch (e.Key)
        {
            case Key.Left when !sliding: Jump(shift ? -3 : -10); return true;
            case Key.Right when !sliding: Jump(shift ? 3 : 10); return true;
            case Key.Up when !sliding: VolumeSlider.Value += 5; return true;
            case Key.Down when !sliding: VolumeSlider.Value -= 5; return true;
            case Key.S when shift: Picture_Click(this, e); return true;
            case Key.M when !shift && !e.IsRepeat: _muted = !_muted; SendVolume(); _actions.Say(_muted ? "Sound off." : "Sound on."); return true;
            case Key.E when !shift && !_sound: _player?.Send("frame"); return true;
            case Key.J when !shift: Late(true, -50); return true;
            case Key.K when !shift: Late(true, 50); return true;
            case Key.G when !shift: Late(false, -50); return true;
            case Key.H when !shift: Late(false, 50); return true;
            case Key.OemOpenBrackets or Key.Subtract: SpeedBox.SelectedIndex = Math.Max(0, SpeedBox.SelectedIndex - 1); return true;
            case Key.OemCloseBrackets or Key.Add: SpeedBox.SelectedIndex = Math.Min(Speeds.Length - 1, SpeedBox.SelectedIndex + 1); return true;
            case Key.OemPlus when !shift: SpeedBox.SelectedIndex = 3; return true;
        }
        return false;
    }
}

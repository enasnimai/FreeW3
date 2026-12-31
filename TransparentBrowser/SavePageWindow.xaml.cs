using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

/// <summary>Vraagt hoe je een pagina wil bewaren, bewaart ze in FreeW3, en biedt daarna aan om ze te openen.</summary>
public partial class SavePageWindow : Window
{
    private readonly Func<string, PageFormat, CancellationToken, Task<(StoredFile File, string Note)>> _save;
    private readonly bool _page;
    private readonly CancellationTokenSource _stop = new();
    private bool _busy;

    public StoredFile? Saved { get; private set; }
    public bool Open { get; private set; }
    public bool ToFiles { get; private set; }
    public PageFormat Format { get; private set; }

    /// <param name="page">Een webpagina; anders een losse foto of een ander bestand, dat blijft wat het is.</param>
    public SavePageWindow(string name, bool page, PageFormat format, Func<string, PageFormat, CancellationToken, Task<(StoredFile, string)>> save)
    {
        InitializeComponent();
        (_save, _page, PageName.Text) = (save, page, name);
        if (!page) (SaveTitle.Text, Title, Formats.Visibility) = ("Save this file in FreeW3", "Save file", Visibility.Collapsed);
        (Buttons.FirstOrDefault(b => (string)b.Tag == format.ToString()) ?? PdfChoice).IsChecked = true;
        Loaded += (_, _) => { PageName.Focus(); PageName.SelectAll(); };
        Closed += (_, _) => _stop.Cancel();
    }

    private IEnumerable<RadioButton> Buttons => Formats.Children.OfType<RadioButton>();

    private void Name_Changed(object sender, TextChangedEventArgs e) => SaveButton.IsEnabled = !_busy && PageName.Text.Trim().Length > 0;

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        Format = _page ? Enum.Parse<PageFormat>((string)Buttons.First(b => b.IsChecked == true).Tag) : PageFormat.Original;
        var name = FileKinds.CleanName(PageName.Text.Trim());
        var end = PageArchive.Extension(Format);
        if (!name.EndsWith(end, StringComparison.OrdinalIgnoreCase)) name = FileKinds.CleanName(name + end);
        Working(true);
        SaveState.Text = "Saving…";
        try
        {
            (Saved, var note) = await _save(name, Format, _stop.Token);
            if (_stop.IsCancellationRequested) return;
            Choices.Visibility = SaveButton.Visibility = Visibility.Collapsed;
            OpenSavedButton.Visibility = ToFilesButton.Visibility = Visibility.Visible;
            (SaveTitle.Text, SaveState.Text, CloseSaveButton.Content) = ("Saved in FreeW3", $"{Saved.Name} is stored encrypted in Files.{(note.Length > 0 ? " " + note : "")}", "Close");
            (SaveButton.IsDefault, OpenSavedButton.IsDefault) = (false, true);
            OpenSavedButton.Focus();
        }
        catch (OperationCanceledException) { SaveState.Text = "Stopped. Nothing was saved."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or InvalidOperationException or COMException or JsonException or FormatException or ArgumentException or KeyNotFoundException) { SaveState.Text = $"Could not save it: {ex.Message}"; }
        finally { Working(false); }
    }

    private void Working(bool busy)
    {
        _busy = busy;
        Busy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        Choices.IsEnabled = !busy;
        SaveButton.IsEnabled = !busy && PageName.Text.Trim().Length > 0;
    }

    private void Open_Click(object sender, RoutedEventArgs e) { Open = true; Close(); }
    private void Files_Click(object sender, RoutedEventArgs e) { ToFiles = true; Close(); }
}

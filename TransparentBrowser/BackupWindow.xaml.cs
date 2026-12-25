using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Windows;

namespace TransparentBrowser;

/// <summary>Een back-up maken of terugzetten.</summary>
public partial class BackupWindow : Window
{
    private readonly string _root;
    private readonly FileStore _store;
    private readonly string? _source; // Terugzetten uit dit bestand.
    private readonly CancellationTokenSource _stop = new();
    private byte[]? _key;
    private bool _busy;

    /// <summary>Gelukt: waar de back-up staat.</summary>
    public string Target { get; private set; } = "";

    /// <param name="source">null: een nieuwe back-up maken.</param>
    public BackupWindow(string root, FileStore store, string? source)
    {
        InitializeComponent();
        (_root, _store, _source) = (root, store, source);
        bool make = source is null;
        Title = HeadText.Text = make ? "Back-up maken" : "Back-up terugzetten";
        IntroText.Text = make
            ? "Instellingen, favorieten, firewallregels, SSH-servers met hun sleutels, de wachtwoordkluis en extensies gaan altijd mee.\n\nNiet in de back-up: cookies en wachtwoorden die de browsermotor bewaart (je meldt je opnieuw aan), je WireGuard-bestand, onvolledige torrents, en LibreOffice en VLC."
            : $"{Path.GetFileName(source)}\n\nJe instellingen, favorieten, regels, geschiedenis, SSH-servers en extensies worden vervangen door die uit de back-up. Bestanden in FreeW3 blijven staan; die uit de back-up komen erbij.";
        FilesBox.Content = $"Bestanden in FreeW3 ({store.Files.Count}, samen {FileKinds.SizeText(store.Files.Sum(f => f.Size))})";
        PasswordLabel.Text = make ? "Wachtwoord voor deze back-up. Zonder dit wachtwoord kan niemand hem nog openen, ook jij niet." : "Wachtwoord van de back-up";
        Options.Visibility = AgainLabel.Visibility = AgainBox.Visibility = make ? Visibility.Visible : Visibility.Collapsed;
        GoButton.Content = make ? "Plaats kiezen…" : "Openen";
        Loaded += (_, _) => PasswordBox.Focus();
        ShowButtons();
    }

    private void Password_Changed(object sender, RoutedEventArgs e)
    {
        if (_source is null && PasswordBox.Password.Length > 0) MessageText.Text = $"Sterkte: {Strength.Of(PasswordBox.Password).Text}";
        ShowButtons();
    }

    private void ShowButtons() => GoButton.IsEnabled = !_busy && (_key is not null || PasswordBox.Password.Length > 0 && (_source is not null || AgainBox.Password.Length > 0));

    private void Busy(bool on)
    {
        _busy = on;
        Bar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        PasswordBox.IsEnabled = AgainBox.IsEnabled = Options.IsEnabled = !on && _key is null;
        CancelButton.Content = on ? "Stoppen" : "Annuleren";
        ShowButtons();
    }

    private async void Go_Click(object sender, RoutedEventArgs e)
    {
        if (_source is null) await MakeAsync();
        else if (_key is null) await OpenAsync();
        else await RestoreAsync();
    }

    private async Task MakeAsync()
    {
        var password = PasswordBox.Password;
        if (Strength.Problem(LockKind.Password, password) is { } problem) { MessageText.Text = problem; return; }
        if (password != AgainBox.Password) { MessageText.Text = "De twee wachtwoorden zijn niet gelijk."; return; }
        var dialog = new Microsoft.Win32.SaveFileDialog { Title = "Waar komt de back-up?", FileName = $"FreeW3-back-up-{DateTime.Now:yyyy-MM-dd}{Backup.Extension}", Filter = $"Back-up van FreeW3|*{Backup.Extension}" };
        if (dialog.ShowDialog(this) != true) return;
        Busy(true);
        MessageText.Text = "Back-up maken en nalezen…";
        var progress = new Progress<double>(v => Bar.Value = v);
        var (history, files) = (HistoryBox.IsChecked == true, FilesBox.IsChecked == true);
        var version = typeof(Backup).Assembly.GetName().Version?.ToString(3) ?? "";
        try
        {
            await Task.Run(() => Backup.MakeAsync(_root, _store, dialog.FileName, password, history, files, version, progress, _stop.Token));
            Target = dialog.FileName;
            _busy = false;
            DialogResult = true;
        }
        catch (Exception ex) when (Known(ex)) { Failed(ex, "Er is geen back-up gemaakt."); }
    }

    private async Task OpenAsync()
    {
        var password = PasswordBox.Password;
        Busy(true);
        Bar.IsIndeterminate = true;
        MessageText.Text = "Openen…";
        try
        {
            var found = await Task.Run(() => Backup.Open(_source!, password));
            if (found is not { } opened) { MessageText.Text = "Dit wachtwoord klopt niet, of het bestand is beschadigd."; return; }
            _key = opened.Key;
            var i = opened.Info;
            FoundText.Text = $"Gemaakt op {i.Made:dd/MM/yyyy HH:mm} met FreeW3 {i.Program}.\n{i.Files} bestanden ({FileKinds.SizeText(i.Bytes)}), {i.Favorites} favorieten, {i.Servers} SSH-servers, {i.Extensions} extensies, {(i.History ? "met" : "zonder")} geschiedenis.";
            FoundText.Visibility = Visibility.Visible;
            GoButton.Content = "Terugzetten";
            MessageText.Text = "Daarna start FreeW3 opnieuw.";
        }
        catch (Exception ex) when (Known(ex)) { MessageText.Text = $"Openen lukte niet: {ex.Message}"; }
        finally { Bar.IsIndeterminate = false; Busy(false); }
    }

    private async Task RestoreAsync()
    {
        Busy(true);
        MessageText.Text = "Nalezen en terugzetten…";
        var progress = new Progress<double>(v => Bar.Value = v);
        try
        {
            await Backup.RestoreAsync(_root, _store, _source!, _key!, progress, _stop.Token);
            _busy = false;
            DialogResult = true;
        }
        catch (Exception ex) when (Known(ex)) { Failed(ex, "Er is niets veranderd."); }
    }

    private void Failed(Exception ex, string result)
    {
        Busy(false);
        if (ex is OperationCanceledException) { DialogResult = false; return; }
        MessageText.Text = $"{ex.Message} {result}{(ex is IOException && _source is null ? " Is er genoeg plaats? Een USB-stick met FAT32 kan geen bestanden van meer dan 4 GB aan." : "")}";
    }

    private static bool Known(Exception ex) => ex is IOException or UnauthorizedAccessException or InvalidDataException or CryptographicException or OperationCanceledException or System.Text.Json.JsonException;

    private void Cancel_Click(object sender, RoutedEventArgs e) { if (_busy) _stop.Cancel(); else Close(); }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_busy) { if (_key is not null) CryptographicOperations.ZeroMemory(_key); return; }
        e.Cancel = true; // Eerst netjes stoppen, dan pas dicht.
        _stop.Cancel();
    }
}

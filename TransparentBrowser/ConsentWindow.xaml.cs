using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

public partial class ConsentWindow : Window
{
    private readonly EditableRequest _original;
    private readonly RequestPreview _preview;

    public bool RememberChoice => RememberBox.IsChecked == true;

    /// <summary>Het aangepaste verzoek, of null als er niets gewijzigd is.</summary>
    public EditableRequest? Edited { get; private set; }

    /// <summary>Dit verzoek toestaan en daarna niets meer vragen.</summary>
    public bool StopStepping { get; private set; }

    private readonly Action<string>? _askAi;

    public ConsentWindow(RequestPreview preview, EditableRequest original, Action<string>? askAi)
    {
        InitializeComponent();
        (_preview, _original, _askAi) = (preview, original, askAi);
        if (askAi is null) AskButton.Visibility = Visibility.Collapsed;
        ContextText.Text = $"METHOD   ({preview.Context})";
        ShowRequest();
    }

    // ---- Antwoord ----

    private readonly TaskCompletionSource<bool> _answer = new();

    /// <summary>Toont het venster zonder de browser te blokkeren. Sluiten zonder keuze is blokkeren.</summary>
    public Task<bool> AskAsync()
    {
        Closed += (_, _) => _answer.TrySetResult(false);
        Show();
        return _answer.Task;
    }

    /// <summary>Laat het originele verzoek door, zonder de aanpassingen die nog openstaan.</summary>
    public void Allow() => Finish(true);

    public void BringBack()
    {
        WindowState = WindowState.Normal;
        Activate();
    }

    private void Finish(bool allowed)
    {
        if (_answer.TrySetResult(allowed)) Close();
    }

    private bool Editing => EditBox.IsChecked == true;

    private void Edit_Changed(object sender, RoutedEventArgs e) => ShowRequest();

    /// <summary>Gewoon: gemaskeerd en vast. Aanpassen: de echte waarden, want een masker mag nooit verstuurd worden.</summary>
    private void ShowRequest()
    {
        UrlBox.Text = Editing ? _original.Url : _preview.Url;
        BodyTitle.Text = Editing ? "REQUEST BODY" : "REQUEST BODY (sensitive values masked)";
        MethodBox.Text = _original.Method;
        HeadersBox.Text = Editing ? _original.HeaderText : _preview.Headers;
        BodyBox.Text = Editing && _original.Body is not null ? _original.Body : _preview.Body;
        NoteText.Text = Editing && _original.Body is null
            ? "The content is not plain text (for example a file) or is too large, and is sent unchanged."
            : _preview.BodyNote;
        foreach (var box in (TextBox[])[UrlBox, MethodBox, HeadersBox, BodyBox])
        {
            box.IsReadOnly = !Editing || (box == BodyBox && _original.Body is null);
            if (box.IsReadOnly) box.ClearValue(BorderBrushProperty);
            else box.SetResourceReference(BorderBrushProperty, "AccentFillColorDefaultBrush");
        }
        // Een onthouden regel zou later het originele verzoek doorlaten, niet jouw aangepaste versie.
        RememberBox.IsEnabled = !Editing;
        if (Editing) RememberBox.IsChecked = false;
        ErrorText.Text = "";
    }

    private void Allow_Click(object sender, RoutedEventArgs e)
    {
        if (Editing)
        {
            try
            {
                var edited = _original.With(UrlBox.Text, MethodBox.Text, HeadersBox.Text, BodyBox.Text);
                if (edited.IsChangedFrom(_original)) Edited = edited;
            }
            catch (FormatException ex)
            {
                ErrorText.Text = ex.Message;
                return;
            }
        }
        Finish(true);
    }

    private void StepsOff_Click(object sender, RoutedEventArgs e)
    {
        StopStepping = true;
        Allow_Click(sender, e);
        if (!_answer.Task.IsCompleted) StopStepping = false; // Eerst de foute aanpassing herstellen.
    }

    // Altijd de gemaskeerde versie, ook tijdens het aanpassen.
    private void Ask_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized; // Je antwoord kan wachten; terug via de knop in de browser of de taakbalk.
        _askAi?.Invoke(
        $"{_original.Method} {_preview.Url}\nType: {_preview.Context}\n\nHeaders:\n{_preview.Headers}\n\nContent:\n{_preview.Body}");
    }

    private void Block_Click(object sender, RoutedEventArgs e) => Finish(false);
}

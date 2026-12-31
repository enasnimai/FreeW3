using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace TransparentBrowser;

/// <summary>Wat de onderdelen voor AI van de browser nodig hebben.</summary>
/// <param name="Allowed">Mag er nu een koppeling bij? Vraagt zo nodig eerst een slot.</param>
public sealed record AiActions(Func<AiBook> Book, BrowserSettings Settings, Func<AiLink, HttpClient?> Http, Func<bool> Allowed, Action Changed, Action<string> Open, Action Choose);

/// <summary>Een gesprek met een AI via een koppeling. Er vertrekt niets voor je zelf op Send drukt.</summary>
public partial class AiChatPage : UserControl
{
    private readonly AiActions _do;
    private readonly List<AiMessage> _talk = [];
    private CancellationTokenSource? _busy;
    private string _place = ""; // Naar welk adres dit gesprek ging.

    public AiChatPage(AiActions actions, string linkId)
    {
        (_do, LinkId) = (actions, linkId);
        InitializeComponent();
        ShowMeter();
        Ask_Changed(this, null!);
    }

    public string LinkId { get; }
    /// <summary>Er is al een antwoord geweest.</summary>
    public bool Started => _talk.Count > 0;
    private AiLink? Link => _do.Book().Find(LinkId);

    public void Stop() => _busy?.Cancel();

    /// <summary>Zet een vraag klaar. Wat je zelf al typte, blijft staan.</summary>
    public void Prepare(string text)
    {
        if (AskBox.Text.Trim().Length > 0)
        {
            try { Clipboard.SetText(text); } catch (System.Runtime.InteropServices.COMException) { }
            AiState.Text = "You were still typing something. The new question is on the clipboard: paste with Ctrl+V.";
            return;
        }
        AskBox.Text = text;
        AiState.Text = "Check the question and press Send.";
        AskBox.Focus();
    }

    /// <summary>Een vraag over iets anders: wat er al stond blijft leesbaar, maar gaat niet meer mee.</summary>
    public void NewSubject()
    {
        if (_busy is not null || _talk.Count == 0) return; // Loopt er nog een vraag, dan hoort de volgende daarbij.
        _talk.Clear();
        var line = new TextBlock { Text = "New subject. What is above is not sent along.", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 4, 0, 12) };
        line.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        Talk.Children.Add(line);
        Scroller.ScrollToEnd();
    }

    private void StartOver()
    {
        _talk.Clear();
        Talk.Children.Clear();
        Talk.Children.Add(EmptyText);
        AskBox.Clear();
        AiState.Text = "";
        ShowMeter();
    }

    private void Again_Click(object sender, RoutedEventArgs e) => StartOver();

    private void ShowMeter()
    {
        if (Link is not { } link) { (WhoText.Text, MeterText.Text) = ("This AI connection is gone", ""); return; }
        AiMeter.Roll(link, DateTime.Now);
        WhoText.Text = $"{link.Name} · {link.Model}";
        MeterText.Text = AiMeter.Text(link);
        double part = AiMeter.Part(link);
        MeterText.SetResourceReference(TextBlock.ForegroundProperty, part >= 1 ? "SystemFillColorCriticalBrush" : part >= 0.8 ? "SystemFillColorCautionBrush" : "TextFillColorSecondaryBrush");
    }

    private void Ask_Changed(object sender, TextChangedEventArgs e) => SendButton.IsEnabled = _busy is not null || AskBox.Text.Trim().Length > 0;

    private void Ask_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
        e.Handled = true;
        if (_busy is null) Send_Click(this, e);
    }

    /// <summary>Een antwoord vangt het muiswiel anders zelf op, en dan schuift het gesprek niet.</summary>
    private void Scroller_Wheel(object sender, MouseWheelEventArgs e)
    {
        Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset - e.Delta);
        e.Handled = true;
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        if (_busy is not null) { Stop(); return; }
        var text = AskBox.Text.Trim();
        if (text.Length == 0) return;
        if (Link is not { } link) { AiState.Text = "This AI connection is no longer there. Choose another one in Settings, AI."; return; }
        if (_place != link.Base) { _talk.Clear(); _place = link.Base; } // Een andere dienst krijgt het vorige gesprek niet.
        List<AiMessage> talk = [.. _talk, new(true, text)];
        long guess = talk.Sum(m => AiMeter.Guess(m.Text));
        AiMeter.Roll(link, DateTime.Now);
        var book = _do.Book();
        if (book.Waiting.Contains(link.Id)) { AiState.Text = $"{link.Name} is still answering another question. Wait for that one, or stop it."; return; }
        if (AiMeter.Refusal(link, guess) is { } no) { AiState.Text = no + " You can change the limit in Settings, AI."; ShowMeter(); return; }
        using var http = _do.Http(link);
        if (http is null) { AiState.Text = "The VPN is on but not connected. Nothing was sent."; return; }

        // Eerst tellen, dan sturen: zo telt een vraag ook mee als FreeW3 intussen stopt.
        link.Questions++;
        try { _do.Book().Save(); }
        catch (Exception ex) when (ConnectionsPage.Known(ex)) { link.Questions--; AiState.Text = $"The counter could not be saved, so nothing was sent: {ex.Message}"; return; }
        book.Waiting.Add(link.Id);
        var asked0 = link.Copy(); // Prijs en dienst van dit moment.
        using var stop = _busy = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        Talk.Children.Remove(EmptyText);
        var asked = Bubble(text, mine: true);
        AskBox.Clear();
        SendButton.Content = "Stop";
        SendButton.IsEnabled = true;
        AgainButton.IsEnabled = false;
        AiState.Text = $"{link.Name} is thinking…";
        ShowMeter();
        Scroller.ScrollToEnd();
        long used = guess, made = 0;
        bool counts = true;
        try
        {
            var answer = await new AiClient(http, link).AskAsync(talk, stop.Token, AiMeter.Room(link, guess));
            (used, made) = (answer.TokensIn, answer.TokensOut);
            _talk.Clear();
            _talk.AddRange([.. talk, new(false, answer.Text)]);
            var shown = Bubble(answer.Text, mine: false);
            AiState.Text = answer.Cut ? "The answer was cut off because it became too long. Ask to go on." : "";
            _ = Dispatcher.InvokeAsync(() => shown.BringIntoView(new Rect(0, 0, 1, Math.Min(shown.ActualHeight, Math.Max(1, Scroller.ViewportHeight)))), System.Windows.Threading.DispatcherPriority.Background);
        }
        catch (AiRefusedException ex) { counts = false; Failed(ex.Message); }
        catch (OperationCanceledException) { Failed("Stopped. The service may still count this question."); }
        catch (HttpRequestException ex)
        {
            // Geen verbinding gekregen: dan is er ook niets aangekomen.
            if (ex.HttpRequestError is HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError or HttpRequestError.SecureConnectionError or HttpRequestError.ProxyTunnelError) counts = false;
            Failed($"No connection with {link.Name}: {ex.Message}");
        }
        catch (Exception ex) when (ConnectionsPage.Known(ex)) { Failed(ex.Message); }
        finally
        {
            _busy = null;
            book.Waiting.Remove(link.Id);
            if (Link is { } now) // Na een ander slot is dit een nieuw exemplaar.
                if (counts) (now.TokensIn, now.TokensOut, now.Euro) = (now.TokensIn + used, now.TokensOut + made, now.Euro + AiMeter.Cost(asked0, used, made));
                else now.Questions = Math.Max(0, now.Questions - 1);
            try { _do.Book().Save(); } catch (Exception ex) when (ConnectionsPage.Known(ex)) { AiState.Text = $"The counter could not be saved: {ex.Message}"; }
            SendButton.Content = "Send";
            AgainButton.IsEnabled = true;
            Ask_Changed(this, null!);
            ShowMeter();
            if (AiMeter.Part(link) is >= 0.8 and < 1 && counts && AiState.Text.Length == 0) AiState.Text = "You have used more than 80% of your limit for this month.";
        }

        // De vraag staat weer in het vak, zodat je ze niet kwijt bent.
        void Failed(string why)
        {
            Talk.Children.Remove(asked);
            if (_talk.Count == 0 && !Talk.Children.Contains(EmptyText)) Talk.Children.Add(EmptyText);
            if (AskBox.Text.Length == 0) AskBox.Text = text;
            AiState.Text = why;
        }
    }

    // ---- Het gesprek tonen ----

    private Border Bubble(string text, bool mine)
    {
        var inside = new StackPanel();
        inside.Children.Add(new TextBlock { Text = mine ? "You" : Link?.Name ?? "AI", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new(0, 0, 0, 4) });
        if (mine)
        {
            var own = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxHeight = 120, TextTrimming = TextTrimming.CharacterEllipsis };
            AutomationProperties.SetAutomationId(own, "AskedText");
            inside.Children.Add(own);
            if (text.Length > 400 || text.Count(c => c == '\n') > 5)
            {
                var more = new Button { Content = "Show all", Margin = new(0, 6, 0, 0) };
                more.Click += (_, _) => { bool all = double.IsInfinity(own.MaxHeight); own.MaxHeight = all ? 120 : double.PositiveInfinity; more.Content = all ? "Show all" : "Show less"; };
                inside.Children.Add(more);
            }
        }
        else
        {
            foreach (var part in AiText.Split(text)) inside.Children.Add(part.Code ? CodeOf(part.Text) : ProseOf(part.Text));
            inside.Children.Add(CopyButton("Copy answer", text));
        }
        var bubble = new Border { Child = inside, Padding = new(12, 8, 12, 10), Margin = new(mine ? 28 : 0, 0, 0, 10), CornerRadius = new(8), BorderThickness = new(1) };
        bubble.SetResourceReference(Border.BorderBrushProperty, "DividerStrokeColorDefaultBrush");
        if (mine) bubble.SetResourceReference(Border.BackgroundProperty, "LayerFillColorDefaultBrush");
        Talk.Children.Add(bubble);
        return bubble;
    }

    private Button CopyButton(string name, string text)
    {
        var button = new Button { Content = name, Margin = new(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        button.Click += (_, _) =>
        {
            try { Clipboard.SetText(text); AiState.Text = "Copied."; }
            catch (System.Runtime.InteropServices.COMException) { AiState.Text = "The clipboard is busy. Try again."; }
        };
        return button;
    }

    private StackPanel CodeOf(string text)
    {
        var box = new TextBox { Text = text, IsReadOnly = true, TextWrapping = TextWrapping.NoWrap, FontFamily = new("Cascadia Mono, Consolas"), FontSize = 12, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top };
        AutomationProperties.SetName(box, "Code");
        AutomationProperties.SetAutomationId(box, "AnswerCode");
        return new StackPanel { Margin = new(0, 4, 0, 8), Children = { box, CopyButton("Copy", text) } };
    }

    /// <summary>Alleen tekst: geen koppelingen en geen beelden, want die kan een antwoord misbruiken om iets naar buiten te sturen.</summary>
    private static RichTextBox ProseOf(string text)
    {
        var page = new FlowDocument { PagePadding = new(0), FontSize = 14 };
        page.SetResourceReference(FlowDocument.FontFamilyProperty, SystemFonts.MessageFontFamilyKey);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0) continue;
            int deep = line.Length - line.TrimStart().Length, head = line.TakeWhile(c => c == '#').Count();
            line = line.TrimStart();
            var paragraph = new Paragraph { Margin = new(Math.Min(deep, 12) * 5, 0, 0, 6) };
            if (head is > 0 and < 7 && line.Length > head && line[head] == ' ') { line = line[(head + 1)..]; (paragraph.FontWeight, paragraph.FontSize, paragraph.Margin) = (FontWeights.SemiBold, head < 3 ? 16 : 14, new(0, 6, 0, 4)); }
            else if (line.StartsWith("- ") || line.StartsWith("* ")) { line = "•  " + line[2..]; paragraph.Margin = new(12 + Math.Min(deep, 12) * 5, 0, 0, 4); paragraph.TextIndent = -12; }
            foreach (var (piece, bold, code) in AiText.Pieces(line))
            {
                var run = new Run(piece);
                if (bold) run.FontWeight = FontWeights.SemiBold;
                if (code) run.FontFamily = new FontFamily("Cascadia Mono, Consolas");
                paragraph.Inlines.Add(run);
            }
            page.Blocks.Add(paragraph);
        }
        var box = new RichTextBox(page) { IsReadOnly = true, BorderThickness = new(0), Background = Brushes.Transparent, Padding = new(0), VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        AutomationProperties.SetName(box, "Answer");
        AutomationProperties.SetAutomationId(box, "AnswerText");
        return box;
    }
}

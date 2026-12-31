using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace TransparentBrowser;

/// <summary>De inhoud van het tabblad van een hulpmiddel: invoer boven, resultaten eronder.</summary>
public partial class ToolPage : UserControl
{
    private readonly Tool _tool;
    private readonly Func<string?> _note;
    private readonly Func<Dictionary<string, string>, CancellationToken, ToolPage, ToolRun> _prepare;
    private readonly Action<Tool, IReadOnlyDictionary<string, string>, IReadOnlyList<ToolRow>, string, bool> _ask;
    private readonly Action<ToolPage, IReadOnlyDictionary<string, string>, IReadOnlyList<ToolRow>> _record;
    private readonly Dictionary<string, Func<string>> _values = new();
    private readonly Dictionary<string, Action<string>> _fill = new();
    private Dictionary<string, string> _used = new(); // Waarmee het zichtbare resultaat gemaakt is.
    private readonly ObservableCollection<ToolRow> _rows = new();
    private readonly List<double?> _points = new();
    private readonly Button _start = new() { MinWidth = 90, Margin = new Thickness(0, 0, 0, 8), VerticalAlignment = VerticalAlignment.Bottom };
    private PasswordBox? _password;
    private CancellationTokenSource? _stop;

    public ToolPage(Tool tool, Func<string?> note, Func<string, string, string> suggest, Func<Dictionary<string, string>, CancellationToken, ToolPage, ToolRun> prepare,
        Action<Tool, IReadOnlyDictionary<string, string>, IReadOnlyList<ToolRow>, string, bool> ask,
        Action<ToolPage, IReadOnlyDictionary<string, string>, IReadOnlyList<ToolRow>> record, Dictionary<string, string>? given)
    {
        InitializeComponent();
        (_tool, _note, _prepare, _ask, _record) = (tool, note, prepare, ask, record);
        System.Windows.Automation.AutomationProperties.SetName(this, tool.Name);
        System.Windows.Automation.AutomationProperties.SetAutomationId(this, $"Page_{tool.Id}");
        if (!ToolAdvice.CanAsk(tool)) AskButton.Visibility = MaskBox.Visibility = Visibility.Collapsed;
        TitleText.Text = tool.Name;
        InfoText.Text = tool.Info;
        ShowNote();
        if (tool.Chart.Length > 0) ChartBox.Visibility = Visibility.Visible;
        foreach (var input in tool.Inputs) AddInput(input, suggest(input.Key, input.Default));
        _start.Click += Start_Click;
        Inputs.Children.Add(_start);
        ShowStart(false);
        if (given is not null) Fill(given);
        var grid = new GridView();
        for (int i = 0; i < tool.Columns.Length; i++)
            grid.Columns.Add(new GridViewColumn { Header = tool.Columns[i], DisplayMemberBinding = new Binding($"[{i}]"), Width = double.NaN });
        Results.View = grid;
        Results.ItemsSource = _rows;
    }

    public Tool Tool => _tool;
    public bool AsksAi { set => AskButton.Visibility = MaskBox.Visibility = value && ToolAdvice.CanAsk(_tool) ? Visibility.Visible : Visibility.Collapsed; }
    public Action? HelpAsked { get; init; }

    /// <summary>Wat je met één resultaat kunt doen, in het rechtermuismenu.</summary>
    public Func<ToolRow, ContextMenu?>? RowMenu { get; init; }

    private void Results_MenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (RowMenu is null) return;
        e.Handled = true;
        if (Results.SelectedItem is not ToolRow row || RowMenu(row) is not { } menu) return;
        menu.PlacementTarget = Results;
        menu.IsOpen = true;
    }
    private void Help_Click(object sender, RoutedEventArgs e) => HelpAsked?.Invoke();

    /// <summary>De privémodus stond aan toen dit begon.</summary>
    public bool StartedPrivate { get; set; }

    /// <summary>Sommige hulpmiddelen tonen meteen iets, maar nooit met een voorstel van een AI erin.</summary>
    public void StartIfReady(bool hasProposal) { if (_tool.RunsAtOnce && !hasProposal) Start_Click(this, new RoutedEventArgs()); }

    public void Stop() => _stop?.Cancel();

    private void ShowNote()
    {
        RouteText.Text = _note() ?? "";
        RouteText.Visibility = RouteText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddInput(ToolInput input, string value)
    {
        FrameworkElement box;
        if (input.Kind == InputKind.Check)
        {
            var check = new CheckBox { Content = input.Label, IsChecked = value == "True", VerticalAlignment = VerticalAlignment.Bottom };
            _values[input.Key] = () => $"{check.IsChecked == true}";
            _fill[input.Key] = v => check.IsChecked = v == "True";
            box = check;
        }
        else if (input.Kind == InputKind.Choice)
        {
            var choice = new ComboBox { ItemsSource = input.Choices, SelectedItem = value, MinWidth = 100 };
            if (choice.SelectedIndex < 0) choice.SelectedIndex = 0;
            _values[input.Key] = () => (string)choice.SelectedItem;
            _fill[input.Key] = v => choice.SelectedItem = v;
            box = choice;
        }
        else if (input.Kind == InputKind.Password)
        {
            _password = new PasswordBox { Width = 280 };
            _values[input.Key] = () => _password.Password;
            box = _password;
        }
        else
        {
            var text = new TextBox { Text = value, Width = input.Key is "port" or "seconds" or "streams" ? 90 : 280 };
            _values[input.Key] = () => text.Text;
            _fill[input.Key] = v => text.Text = v;
            box = text;
        }
        System.Windows.Automation.AutomationProperties.SetName(box, input.Label);
        System.Windows.Automation.AutomationProperties.SetAutomationId(box, $"In_{input.Key}");
        box.KeyDown += (s, e) => { if (e.Key == Key.Enter && _stop is null) Start_Click(s, e); };
        var panel = new StackPanel { Margin = new Thickness(0, 0, 10, 8), VerticalAlignment = VerticalAlignment.Bottom };
        if (input.Kind != InputKind.Check) panel.Children.Add(new TextBlock { Text = input.Label, FontSize = 12, Margin = new Thickness(0, 0, 0, 3) });
        panel.Children.Add(box);
        Inputs.Children.Add(panel);
    }

    /// <summary>Vult een voorstel in. Je kijkt het na en klikt zelf op Starten.</summary>
    public void Fill(Dictionary<string, string> inputs)
    {
        foreach (var (key, value) in inputs) _fill[key](value);
        StateText.Text = _stop is null ? "Filled in. Check it and click Start." : "Filled in. This tool is still running: stop it first and start again.";
    }

    private void Ask_Click(object sender, RoutedEventArgs e)
    {
        if (_rows.Count == 0) { StateText.Text = "There is no result yet. Click Start first."; return; }
        _ask(_tool, _used, _rows.ToList(), StateText.Text, MaskBox.IsChecked == true);
    }

    private void ShowStart(bool running)
    {
        _start.Content = running ? "Stop" : "Start";
        _start.SetResourceReference(StyleProperty, running ? "DefaultButtonStyle" : "AccentButtonStyle");
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_stop is not null) { _stop.Cancel(); return; }
        using var stop = _stop = new CancellationTokenSource();
        ShowNote(); // De VPN kan intussen aan- of uitgezet zijn.
        _rows.Clear();
        _points.Clear();
        DrawChart();
        ShowStart(true);
        StateText.Text = "Working…";
        bool stopped = false;
        try
        {
            var inputs = _values.ToDictionary(v => v.Key, v => v.Value());
            _used = _password is null ? inputs : new();
            await _tool.Run(_prepare(inputs, stop.Token, this));
            if (StateText.Text == "Working…") StateText.Text = "Done.";
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { stopped = true; }
        catch (OperationCanceledException) { StateText.Text = "No answer in time."; }
        catch (Exception ex) { StateText.Text = ex is HttpRequestException ? $"No connection: {ex.Message}" : ex.Message; }
        if (stopped) StateText.Text = "Stopped.";
        _record(this, _used, _rows.ToList());
        _password?.Clear(); // Niet langer bewaren dan nodig.
        _stop = null;
        ShowStart(false);
        FitColumns();
    }

    // ---- Wat een hulpmiddel laat zien; kan van een andere draad komen ----

    public void AddRow(ToolRow row) => OnUi(() =>
    {
        _rows.Add(row);
        row.PropertyChanged += (_, _) => OnUi(FitSoon);
        FitSoon();
    });

    public void RemoveRow(ToolRow row) => OnUi(() => _rows.Remove(row));

    public void Say(string text) => OnUi(() => StateText.Text = text);

    public void AddPoint(double? value) => OnUi(() =>
    {
        _points.Add(value);
        if (_points.Count > 120) _points.RemoveAt(0);
        DrawChart();
    });

    private void OnUi(Action action)
    {
        if (Dispatcher.CheckAccess()) action(); else Dispatcher.InvokeAsync(action);
    }

    private bool _fitting;

    private void FitSoon()
    {
        if (_fitting) return;
        _fitting = true;
        Dispatcher.InvokeAsync(() => { _fitting = false; FitColumns(); }, System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>Maakt kolommen zo breed als hun inhoud; een GridView doet dat zelf maar één keer.</summary>
    private void FitColumns()
    {
        foreach (var column in ((GridView)Results.View).Columns)
        {
            column.Width = column.ActualWidth;
            column.Width = double.NaN;
        }
    }

    private void Chart_SizeChanged(object sender, SizeChangedEventArgs e) => DrawChart();

    private void DrawChart()
    {
        Chart.Children.Clear();
        double max = _points.Max() ?? 0, width = Chart.ActualWidth, height = Chart.ActualHeight;
        ChartMax.Text = max > 0 ? $"{max:N0} {_tool.Chart}" : "";
        if (max <= 0) max = 1;
        double step = width / 60;
        int skip = Math.Max(0, _points.Count - 61);
        Polyline? line = null;
        for (int i = skip; i < _points.Count; i++)
        {
            double x = (i - skip) * step;
            if (_points[i] is not { } value)
            {
                // Geen antwoord: een onderbreking met een rood streepje.
                line = null;
                var gap = new Line { X1 = x, X2 = x, Y1 = 0, Y2 = height, StrokeThickness = 2, Opacity = 0.6 };
                gap.SetResourceReference(Shape.StrokeProperty, "SystemFillColorCriticalBrush");
                Chart.Children.Add(gap);
                continue;
            }
            if (line is null)
            {
                line = new Polyline { StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round };
                line.SetResourceReference(Shape.StrokeProperty, "AccentFillColorDefaultBrush");
                Chart.Children.Add(line);
            }
            line.Points.Add(new Point(x, height - 2 - (height - 16) * value / max));
        }
    }

    // ---- Kopiëren ----

    private void Copy_Click(object sender, RoutedEventArgs e) => Copy(_rows);

    private void Results_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) Copy(_rows.Where(Results.SelectedItems.Contains));
    }

    private void Copy(IEnumerable<ToolRow> rows)
    {
        var lines = rows.Select(r => r.ToTabs()).ToList();
        if (lines.Count == 0) return;
        try { Clipboard.SetText(string.Join(Environment.NewLine, lines.Prepend(string.Join('\t', _tool.Columns)))); }
        catch (System.Runtime.InteropServices.COMException) { StateText.Text = "The clipboard is briefly busy. Try again."; }
    }
}

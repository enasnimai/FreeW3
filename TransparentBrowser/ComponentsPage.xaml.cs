using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace TransparentBrowser;

/// <summary>Een bestand dat op een onderdeel wacht.</summary>
public sealed record WaitingFile(string Name, Func<Task> Open, Func<Task>? Export);

public partial class ComponentsPage : UserControl
{
    private readonly Func<HttpClient?> _http;
    private readonly Action _changed;
    private readonly WaitingFile? _waiting;
    private readonly Dictionary<string, Func<Task<bool>>> _add = [];
    public WaitingFile? Waiting => _waiting;

    /// <param name="http">Een verbinding langs dezelfde weg als de browser, of null als de VPN aan staat maar niet verbonden is.</param>
    public ComponentsPage(IEnumerable<Component> components, Func<HttpClient?> http, Action changed, WaitingFile? waiting = null)
    {
        InitializeComponent();
        (_http, _changed, _waiting) = (http, changed, waiting);
        foreach (var component in components)
        {
            List.Children.Add(Card(component));
            if (waiting is null) continue;
            TitleText.Text = $"{waiting.Name} needs {component.Name}";
            ExplainText.Text = $"Click Add. {component.Name} comes straight from {component.Publisher}, is verified and lives in FreeW3's folder. After that your file opens by itself.";
        }
        if (waiting?.Export is not { } export) return;
        ExportButton.Visibility = Visibility.Visible;
        ExportButton.Click += async (_, _) => await export();
    }

    /// <summary>Voegt ze een voor een toe. False als er iets mislukt is: dan is een nieuwe poging nodig. Zelf stoppen of Windows geen toestemming geven telt als een keuze.</summary>
    public async Task<bool> AddAsync(IReadOnlyList<string> names)
    {
        ExplainText.Text = $"FreeW3 now adds what you chose during installation: {string.Join(", ", names)}. You can keep browsing in another tab. {ExplainText.Text}";
        bool all = true;
        foreach (var name in names) all &= await _add[name]();
        return all;
    }

    private Border Card(Component component)
    {
        var state = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        AutomationProperties.SetAutomationId(state, component.Name + "State");
        var bar = new ProgressBar { Height = 6, Maximum = 1, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        Button Make(string id, string text)
        {
            var button = new Button { Content = text, Margin = new Thickness(0, 10, 8, 0) };
            AutomationProperties.SetAutomationId(button, component.Name + id);
            return button;
        }
        var add = Make("Add", "Add");
        var stop = Make("Stop", "Stop");
        var remove = Make("Remove", "Remove");
        CancellationTokenSource? busy = null;

        void Show(string? text = null)
        {
            var version = component.Version;
            state.Text = text ?? (version is not null ? component.UpdatesItself ? $"Added. {component.Name} keeps itself up to date." : $"Added: version {version}." : component.Program is not null ? $"{component.Name} is already on this PC; FreeW3 uses that one. No need to add it."
                : $"Not added yet ({component.Size}).");
            add.Content = version is null ? "Add" : "Update";
            add.Visibility = component.Offered && busy is null && !(component.UpdatesItself && version is not null) ? Visibility.Visible : Visibility.Collapsed;
            remove.Visibility = busy is null && version is not null ? Visibility.Visible : Visibility.Collapsed;
            stop.Visibility = bar.Visibility = busy is null ? Visibility.Collapsed : Visibility.Visible;
        }

        add.Click += async (_, _) => await AddAsync();
        _add[component.Name] = AddAsync;
        async Task<bool> AddAsync()
        {
            if (busy is not null) return false; // Loopt al: de volgende start kijkt of het gelukt is.
            using var http = _http();
            if (http is null) { Show("The VPN is on but not connected. Nothing is downloaded."); return false; }
            http.Timeout = Timeout.InfiniteTimeSpan;
            using var source = busy = new CancellationTokenSource();
            string? result = null;
            bool failed = false;
            Show("Working…");
            try
            {
                if (component.Version is { } now && now == await component.NewestAsync(http, source.Token)) { result = $"Version {now} is the latest."; return true; }
                await component.InstallAsync(http, new Progress<(string Text, double Part)>(p =>
                {
                    if (busy is null) return;
                    (state.Text, bar.Value, bar.IsIndeterminate) = (p.Text, p.Part, p.Part is 0 or 1);
                }), source.Token);
                Log.Info(Log.Component, $"Component {component.Name} {component.Version} added.");
            }
            catch (OperationCanceledException) { result = "Stopped. Nothing was added."; }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or TimeoutException or Win32Exception)
            {
                result = $"Could not add it: {ex.Message}";
                failed = ex is not Win32Exception { NativeErrorCode: 1223 }; // 1223: toestemming geweigerd.
                Log.Warn(Log.Problem, $"Component {component.Name}: {ex.Message}");
            }
            finally { busy = null; Show(result); _changed(); }
            if (_waiting is { } file && component.Program is not null && result is null) await file.Open();
            return !failed;
        }
        stop.Click += (_, _) => busy?.Cancel();
        remove.Click += (_, _) =>
        {
            try { component.Remove(); Show($"{component.Name} has been removed."); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Show($"Could not remove it; first close all {component.Name} windows."); }
            _changed();
        };
        var card = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(16), Margin = new Thickness(0, 0, 0, 12) };
        card.SetResourceReference(Border.BorderBrushProperty, "DividerStrokeColorDefaultBrush");
        card.SetResourceReference(Border.BackgroundProperty, "LayerFillColorDefaultBrush");
        card.Child = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = component.Name, FontSize = 16, FontWeight = FontWeights.SemiBold }, new TextBlock { Text = $"{component.Text} By {component.Publisher}.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) },
                state, bar, new WrapPanel { Children = { add, stop, remove } }
            }
        };
        Show();
        return card;
    }
}

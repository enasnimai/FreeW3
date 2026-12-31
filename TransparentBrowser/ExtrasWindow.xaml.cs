using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace TransparentBrowser;

/// <summary>
/// Klein venster rechtsonder dat ophaalt wat je in het installatieprogramma aanvinkte, terwijl je al surft.
/// Een eigen venster, want over een webpagina kan WPF niets tekenen.
/// </summary>
public partial class ExtrasWindow : Window
{
    private readonly IReadOnlyList<Component> _components;
    private readonly Func<HttpClient?> _http;
    private readonly Action _changed, _more;
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<Component, (TextBlock State, ProgressBar Bar)> _rows = [];
    private bool _closed;

    public ExtrasWindow(IReadOnlyList<Component> components, Func<HttpClient?> http, Action changed, Action more)
    {
        InitializeComponent();
        (_components, _http, _changed, _more) = (components, http, changed, more);
        foreach (var component in components)
        {
            var state = new TextBlock { Text = "Waiting", FontSize = 12, TextWrapping = TextWrapping.Wrap };
            state.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            AutomationProperties.SetAutomationId(state, component.Name + "Progress");
            var bar = new ProgressBar { Height = 6, Maximum = 1, Margin = new(0, 4, 0, 10) };
            AutomationProperties.SetName(bar, component.Name);
            Rows.Children.Add(new TextBlock { Text = $"{component.Name} ({component.Size})" });
            Rows.Children.Add(state);
            Rows.Children.Add(bar);
            _rows[component] = (state, bar);
        }
        SizeChanged += (_, _) => Place();
        SourceInitialized += (_, _) =>
        {
            Owner.LocationChanged += Follow; Owner.SizeChanged += Follow; Owner.StateChanged += Follow;
            Place();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _stop.Cancel();
            if (Owner is not null) { Owner.LocationChanged -= Follow; Owner.SizeChanged -= Follow; Owner.StateChanged -= Follow; }
        };
    }

    private void Follow(object? sender, EventArgs e) => Place();

    /// <summary>Rechtsonder in het venster van de browser, en altijd op het scherm.</summary>
    private void Place()
    {
        if (Owner is not { WindowState: not WindowState.Minimized } owner || owner.Content is not FrameworkElement { IsLoaded: true } inside || PresentationSource.FromVisual(inside)?.CompositionTarget is not { } target) return;
        var corner = target.TransformFromDevice.Transform(inside.PointToScreen(new(inside.ActualWidth, inside.ActualHeight)));
        var area = SystemParameters.WorkArea;
        // Steekt de browser uit het hoofdscherm, dan blijft dit wel in beeld. Op een tweede scherm volgt het gewoon de browser.
        var start = target.TransformFromDevice.Transform(inside.PointToScreen(new(0, 0)));
        if (area.Contains(new Point(Math.Max(start.X, area.Left), Math.Max(start.Y, area.Top))) && corner.X > area.Left) (corner.X, corner.Y) = (Math.Min(corner.X, area.Right), Math.Min(corner.Y, area.Bottom));
        (Left, Top) = (corner.X - ActualWidth - 18, corner.Y - ActualHeight - 18);
    }

    private void Hide_Click(object sender, RoutedEventArgs e) { if (_done) Close(); else Hide(); }
    private void Stop_Click(object sender, RoutedEventArgs e) => _stop.Cancel();
    private void More_Click(object sender, RoutedEventArgs e) { Close(); _more(); }

    private bool _done;

    /// <returns>false als er iets mislukt is: dan probeert FreeW3 het de volgende keer opnieuw. Zelf stoppen of Windows geen toestemming geven telt als een keuze.</returns>
    public async Task<bool> AddAsync()
    {
        bool all = true, stopped = false;
        var failed = new List<string>();
        foreach (var component in _components)
        {
            var (state, bar) = _rows[component];
            try
            {
                if (component.Program is not null) { Finish("Already there"); continue; } // Intussen zelf toegevoegd.
                HttpClient? http;
                while ((http = _http()) is null) { state.Text = "Waiting for the VPN…"; await Task.Delay(3000, _stop.Token); }
                using (http)
                {
                    http.Timeout = Timeout.InfiniteTimeSpan;
                    bool running = true;
                    try
                    {
                        await component.InstallAsync(http, new Progress<(string Text, double Part)>(p => { if (running) (state.Text, bar.Value, bar.IsIndeterminate) = (p.Text, p.Part, p.Part is 0 or 1); }), _stop.Token);
                    }
                    finally { running = false; }
                }
                Log.Info(Log.Component, $"Component {component.Name} {component.Version} added.");
                Finish("Ready");
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { stopped = true; Finish("Stopped", 0); break; }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or TimeoutException or OperationCanceledException or Win32Exception)
            {
                bool refused = ex is Win32Exception { NativeErrorCode: 1223 }; // Toestemming geweigerd.
                if (!refused) { all = false; failed.Add(component.Name); }
                Finish(refused ? "You did not give Windows permission" : $"Could not add it: {ex.Message}", 0);
                Log.Warn(Log.Problem, $"Component {component.Name}: {ex.Message}");
            }

            void Finish(string text, double value = 1) => (bar.IsIndeterminate, bar.Value, state.Text) = (false, value, text);
        }
        _done = true;
        if (_closed) return false; // FreeW3 sluit: de volgende keer verder.
        _changed();
        StopButton.Visibility = Visibility.Collapsed;
        HideButton.Content = "Close";
        ExtrasTitle.Text = stopped ? "Stopped" : failed.Count > 0 ? "Not everything could be added" : "Your extra programs are ready";
        ExtrasState.Text = stopped ? "You can add them later in the Toolbox, Components." : failed.Count > 0 ? "FreeW3 tries again at the next start. You can also do it now." : "FreeW3 opens the right one by itself when you open a file.";
        MoreButton.Visibility = stopped || failed.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!IsVisible && failed.Count > 0) Show(); // Verborgen, maar dit moet je weten.
        else if (!IsVisible) Close();
        return all;
    }
}

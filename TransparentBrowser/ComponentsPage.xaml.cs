using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace TransparentBrowser;

public partial class ComponentsPage : UserControl
{
    private readonly Func<HttpClient?> _http;
    private readonly Action _changed;

    /// <param name="http">Een verbinding langs dezelfde weg als de browser, of null als de VPN aan staat maar niet verbonden is.</param>
    public ComponentsPage(IEnumerable<Component> components, Func<HttpClient?> http, Action changed)
    {
        InitializeComponent();
        (_http, _changed) = (http, changed);
        foreach (var component in components) List.Children.Add(Card(component));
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
        var add = Make("Add", "Toevoegen");
        var stop = Make("Stop", "Stoppen");
        var remove = Make("Remove", "Verwijderen");
        CancellationTokenSource? busy = null;

        void Show(string? text = null)
        {
            var version = component.Version;
            state.Text = text ?? (version is not null ? $"Toegevoegd: versie {version}." : component.Program is not null ? $"{component.Name} staat al op deze pc; FreeW3 gebruikt die. Toevoegen hoeft niet."
                : $"Nog niet toegevoegd ({component.Size}).");
            add.Content = version is null ? "Toevoegen" : "Bijwerken";
            add.Visibility = busy is null ? Visibility.Visible : Visibility.Collapsed;
            remove.Visibility = busy is null && version is not null ? Visibility.Visible : Visibility.Collapsed;
            stop.Visibility = bar.Visibility = busy is null ? Visibility.Collapsed : Visibility.Visible;
        }

        add.Click += async (_, _) =>
        {
            using var http = _http();
            if (http is null) { Show("De VPN staat aan maar is niet verbonden. Er wordt niets gedownload."); return; }
            http.Timeout = Timeout.InfiniteTimeSpan;
            using var source = busy = new CancellationTokenSource();
            string? result = null;
            Show("Bezig…");
            try
            {
                if (component.Version is { } now && now == await component.NewestAsync(http, source.Token)) { result = $"Versie {now} is de nieuwste."; return; }
                await component.InstallAsync(http, new Progress<(string Text, double Part)>(p =>
                {
                    if (busy is null) return;
                    (state.Text, bar.Value, bar.IsIndeterminate) = (p.Text, p.Part, p.Part is 0 or 1);
                }), source.Token);
                Log.Info(Log.Component, $"Onderdeel {component.Name} {component.Version} toegevoegd.");
            }
            catch (OperationCanceledException) { result = "Gestopt. Er is niets toegevoegd."; }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or TimeoutException or Win32Exception)
            {
                result = $"Toevoegen lukte niet: {ex.Message}";
                Log.Warn(Log.Problem, $"Onderdeel {component.Name}: {ex.Message}");
            }
            finally { busy = null; Show(result); _changed(); }
        };
        stop.Click += (_, _) => busy?.Cancel();
        remove.Click += (_, _) =>
        {
            try { component.Remove(); Show($"{component.Name} is verwijderd."); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Show($"Verwijderen lukte niet; sluit eerst alle vensters van {component.Name}."); }
            _changed();
        };
        var card = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(16), Margin = new Thickness(0, 0, 0, 12) };
        card.SetResourceReference(Border.BorderBrushProperty, "DividerStrokeColorDefaultBrush");
        card.SetResourceReference(Border.BackgroundProperty, "LayerFillColorDefaultBrush");
        card.Child = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = component.Name, FontSize = 16, FontWeight = FontWeights.SemiBold }, new TextBlock { Text = $"{component.Text} Van {component.Publisher}.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) },
                state, bar, new WrapPanel { Children = { add, stop, remove } }
            }
        };
        Show();
        return card;
    }
}

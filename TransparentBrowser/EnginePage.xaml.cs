using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

/// <summary>Met wie de motor praat, en wat daarvan niet mag.</summary>
public partial class EnginePage : UserControl
{
    private sealed record Line(string Host, string What, string State, int Times, string Down, string Up, string Last);

    private readonly BrowserSettings _settings;
    private readonly Func<Gatekeeper?> _gate;
    private readonly Func<string> _state;
    private readonly Action<string> _ask;

    public EnginePage(BrowserSettings settings, Func<Gatekeeper?> gate, Func<string> state, Action<string> ask)
    {
        InitializeComponent();
        LevelBox.ItemsSource = new[] { "Normal", "Strict", "Only what is needed" };
        (_settings, _gate, _state, _ask) = (settings, gate, state, ask);
        IsVisibleChanged += (_, _) => { if (IsVisible) Show(); };
        Show();
    }

    private bool Denied(string host) => EngineServices.Denied(host, _settings.EngineRules);

    public void Show()
    {
        var chosen = (ContactList.SelectedItem as Line)?.Host;
        TelemetryBox.IsChecked = _settings.BlockTelemetry;
        LevelBox.SelectedIndex = (int)_settings.EngineRules.Level;
        LevelText.Text = _settings.EngineRules.Level switch
        {
            EngineLevel.Strict => "Also blocks Microsoft's settings and experiments, and extra files for the engine.",
            EngineLevel.Needed => "Blocks every known service of the engine, except its updates and withdrawn certificates. Extensions no longer update by themselves.",
            _ => "Blocks usage data only, if you tick that."
        } + (_settings.EngineRules.Level == EngineLevel.Normal ? "" : _settings.Edge.SmartScreen ? " SmartScreen stays, because it warns you about dangerous sites; it sends addresses to Microsoft. You can turn it off in Settings." : " SmartScreen is off in Settings, so its servers are blocked too.")
            + " Other servers of Microsoft can also belong to a site such as Outlook, so you choose those yourself in the list.";
        StateText.Text = _state();
        var all = _gate()?.Contacts ?? [];
        // Wat je zelf blokkeerde, blijft zichtbaar, ook als de motor er nu niet om vraagt.
        var lines = all.Where(c => EngineOnlyBox.IsChecked != true || c.ByEngine).Select(c => new Line(c.Host, EngineServices.Of(c.Host)?.Text ?? (c.ByEngine ? "No page asked for this" : "Asked for by a page"),
                Denied(c.Host) ? Blocked(c.Host) : c.Problem.Length > 0 ? "failed" : "allowed", c.Count, Size(c.Down), Size(c.Up), c.Last.ToString("HH:mm:ss")))
            .Concat(_settings.EngineBlocked.Where(h => all.All(c => c.Host != h)).Select(h => new Line(h, EngineServices.Of(h)?.Text ?? "Your choice", "blocked", 0, "", "", ""))).ToList();
        ContactList.ItemsSource = lines;
        ContactList.SelectedItem = lines.FirstOrDefault(l => l.Host == chosen);
        ResetButton.IsEnabled = _settings.EngineBlocked.Count + _settings.EngineAllowed.Count > 0;
        List_Changed(this, null);
    }

    private string Blocked(string host) => EngineServices.Why(host, _settings.EngineRules) == EngineDenial.Level ? "blocked: strictness" : "blocked";

    private void Level_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (LevelBox.SelectedIndex < 0 || LevelBox.SelectedIndex == (int)_settings.EngineRules.Level) return;
        _settings.EngineStrictness = ((EngineLevel)LevelBox.SelectedIndex).ToString();
        Apply();
    }

    private static string Size(long bytes) => bytes < 1024 ? $"{bytes} B" : bytes < 1 << 20 ? $"{bytes / 1024.0:0.#} kB" : $"{bytes / 1048576.0:0.#} MB";

    private void List_Changed(object sender, SelectionChangedEventArgs? e)
    {
        BlockButton.IsEnabled = ContactList.SelectedItem is Line;
        BlockButton.Content = ContactList.SelectedItem is Line line && Denied(line.Host) ? "Allow" : "Block";
    }

    private void Block_Click(object sender, RoutedEventArgs e)
    {
        if (ContactList.SelectedItem is Line { Host: var host } && Toggle(Window.GetWindow(this)!, _settings, _gate(), host)) Show();
    }

    /// <summary>Weigert een server voor de motor, of laat hem weer toe. Onwaar als je je bedenkt.</summary>
    public static bool Toggle(Window owner, BrowserSettings settings, Gatekeeper? gate, string host)
    {
        bool Denied() => EngineServices.Denied(host, settings.EngineRules);
        bool block = !Denied();
        if (block && EngineServices.Of(host) is { Keep: true } service && MessageBox.Show(owner, $"{host}\n{service.Text}.\n\nBlocking this makes browsing less safe. Block it anyway?", "Engine traffic", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return false;
        // Een nieuwe lijst: de poortwachter leest ze op een andere draad.
        settings.EngineBlocked = [.. settings.EngineBlocked.Where(h => h != host), .. block ? new[] { host } : []];
        settings.EngineAllowed = [.. settings.EngineAllowed.Where(h => h != host)];
        if (!block && Denied()) settings.EngineAllowed = [.. settings.EngineAllowed, host];
        settings.Save();
        gate?.Recheck();
        return true;
    }

    public bool AsksAi { set => AskButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }

    private void Apply() { _settings.Save(); _gate()?.Recheck(); Show(); }
    /// <summary>De AI krijgt alleen diensten van de motor zelf. Een andere server kan een site zijn die je bezocht: die gaat pas mee als je hem kiest en dat bevestigt.</summary>
    private void Ask_Click(object sender, RoutedEventArgs e)
    {
        var seen = (_gate()?.Contacts ?? []).Where(c => c.ByEngine).ToList();
        var chosen = (ContactList.SelectedItem as Line)?.Host;
        if (chosen is not null && EngineServices.IsOwn(chosen) && seen.Any(c => c.Host == chosen)) chosen = null; // Gaat al mee.
        if (chosen is not null)
        {
            var answer = MessageBox.Show(Window.GetWindow(this)!, $"You selected {chosen}. This may be a site you visited. Include its name in the question for the AI?", "Ask AI", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.No);
            if (answer == MessageBoxResult.Cancel) return;
            if (answer != MessageBoxResult.Yes) chosen = null;
        }
        var known = seen.Where(c => EngineServices.IsOwn(c.Host)).ToList();
        var lines = known.Select(c => Describe(c.Host, c)).ToList();
        if (chosen is not null) lines.Add(Describe(chosen, _gate()?.Of(chosen)));
        if (lines.Count == 0) { StateText.Text = "The engine has not contacted any known service yet, so there is nothing to ask. Use the browser for a while, or select a server."; return; }
        _ask(AiQuestion.BuildEngineText(lines, seen.Count(c => !EngineServices.IsOwn(c.Host) && c.Host != chosen)));
    }

    private string Describe(string host, EngineContact? c) =>
        $"{host} | {EngineServices.Of(host)?.Text ?? "unknown"} | {(Denied(host) ? "blocked" : "allowed")} | {c?.Count ?? 0} times | received {Size(c?.Down ?? 0)} | sent {Size(c?.Up ?? 0)}";

    private void Reset_Click(object sender, RoutedEventArgs e) { (_settings.EngineBlocked, _settings.EngineAllowed) = ([], []); Apply(); }
    private void Telemetry_Click(object sender, RoutedEventArgs e) { _settings.BlockTelemetry = TelemetryBox.IsChecked == true; Apply(); }
    private void Filter_Click(object sender, RoutedEventArgs e) => Show();
    private void Refresh_Click(object sender, RoutedEventArgs e) => Show();
}

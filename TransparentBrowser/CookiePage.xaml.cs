using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TransparentBrowser;

public sealed record CookieSite(string Site, int Count, string What, string Until, string Rules, bool Tracker)
{
    public override string ToString() => string.Join("  ", new[] { Site, $"{Count}", What, Until, Rules }.Where(x => x.Length > 0));
}

public sealed record CookieRow(string Name, string What, string Until, string Traits, string Value, CookieItem Item)
{
    public override string ToString() => $"{Name}  {What}  {Until}  {Traits}";
}

/// <summary>Wat het tabblad van de browser nodig heeft.</summary>
public sealed record CookieActions(Func<Task<List<CookieItem>>> Load, Func<IReadOnlyCollection<CookieItem>, IReadOnlyCollection<string>, Task> Remove, Func<Task> Restart, Func<string, bool> IsTracker);

/// <summary>Cookies per site bekijken, uitleggen, wissen en beschermen.</summary>
public partial class CookiePage : UserControl
{
    private readonly BrowserSettings _settings;
    private readonly CookieActions _browser;
    private List<CookieItem> _cookies = [];
    private string? _wanted;
    private bool _busy, _loading;

    public CookiePage(BrowserSettings settings, CookieActions browser)
    {
        InitializeComponent();
        (_settings, _browser) = (settings, browser);
        IsVisibleChanged += async (_, _) => { if (IsVisible) await LoadAsync(); };
        ShowButtons();
    }

    /// <summary>Kiest deze site zodra de lijst er staat.</summary>
    public void Select(string site) => _wanted = site;

    public async Task LoadAsync(string? state = null)
    {
        _loading = true;
        BlockBox.IsChecked = _settings.BlockThirdPartyCookies;
        ExitBox.IsChecked = _settings.ClearCookiesOnExit;
        _loading = false;
        ModeText.Text = _settings.PrivacyEnabled
            ? "Privacy staat aan: deze cookies verdwijnen allemaal zodra je de browser sluit, ook die van beschermde sites."
            : "Kleine briefjes die sites op je pc bewaren, bijvoorbeeld om je aangemeld te houden. Klik op een site om ze te bekijken.";
        try
        {
            _cookies = await _browser.Load();
            ShowList();
            StateText.Text = state ?? $"{_cookies.Count} {(_cookies.Count == 1 ? "cookie" : "cookies")} van {(_cookies.Select(c => c.Site).Distinct().Count() is 1 and var one ? $"{one} site" : $"{_cookies.Select(c => c.Site).Distinct().Count()} sites")}";
        }
        catch (Exception ex) { StateText.Text = $"Cookies lezen lukte niet: {ex.Message}"; }
    }

    private void ShowList()
    {
        var chosen = _wanted is { } wanted ? [wanted] : Selected.Select(s => s.Site).ToHashSet();
        var search = SearchBox.Text.Trim();
        bool Match(string text) => text.Contains(search, StringComparison.OrdinalIgnoreCase);
        var now = DateTime.Now;
        var groups = _cookies.GroupBy(c => c.Site).ToDictionary(g => g.Key, g => g.ToList());
        // Een site met een regel blijft zichtbaar, ook zonder cookies; anders kun je de regel niet meer weghalen.
        var sites = groups.Keys.Union(_settings.ProtectedCookieSites).Union(_settings.ThirdPartySites).Union(_wanted is { Length: > 0 } ? [_wanted] : []);
        var rows = sites.Where(s => search.Length == 0 || Match(s) || groups.TryGetValue(s, out var own) && own.Any(c => Match(c.Name))).Order().Select(s =>
        {
            var own = groups.GetValueOrDefault(s, []);
            bool tracker = own.Count > 0 && _browser.IsTracker(s);
            var last = own.Where(c => c.Expires is not null).MaxBy(c => c.Expires) ?? own.FirstOrDefault();
            var rules = new[] { _settings.ProtectedCookieSites.Contains(s) ? "Beschermd" : "", _settings.ThirdPartySites.Contains(s) ? "Derden toegelaten" : "" };
            return new CookieSite(s, own.Count, CookieAdvice.Summary(own, tracker), last?.Until(now) ?? "", string.Join(", ", rules.Where(r => r.Length > 0)), tracker);
        }).ToList();
        Sites.ItemsSource = rows;
        foreach (var row in rows.Where(r => chosen.Contains(r.Site))) Sites.SelectedItems.Add(row);
        if (Sites.SelectedItem is { } first) Sites.ScrollIntoView(first);
        _wanted = null;
        ShowDetails();
    }

    private List<CookieSite> Selected => Sites.SelectedItems.Cast<CookieSite>().ToList();

    private void ShowButtons()
    {
        var selected = Selected;
        RemoveButton.IsEnabled = !_busy && selected.Any(s => s.Count > 0);
        ProtectButton.IsEnabled = !_busy && selected.Count > 0;
        ThirdButton.IsEnabled = !_busy && selected.Count > 0 && _settings.BlockThirdPartyCookies;
        ClearButton.IsEnabled = !_busy && _cookies.Count > 0;
        BlockBox.IsEnabled = !_busy;
        ProtectButton.Content = selected.Count > 0 && selected.All(s => _settings.ProtectedCookieSites.Contains(s.Site)) ? "Niet meer beschermen" : "Beschermen";
        ThirdButton.Content = selected.Count > 0 && selected.All(s => _settings.ThirdPartySites.Contains(s.Site)) ? "Derden blokkeren" : "Derden toestaan";
        RemoveOneButton.IsEnabled = !_busy && Items.SelectedItems.Count > 0;
    }

    private void ShowDetails()
    {
        var site = Selected is [{ Count: > 0 } one] ? one.Site : null;
        DetailPanel.Visibility = site is null ? Visibility.Collapsed : Visibility.Visible;
        DetailTitle.Text = site ?? "";
        var now = DateTime.Now;
        Items.ItemsSource = _cookies.Where(c => c.Site == site).OrderBy(c => c.Name).Select(c => new CookieRow(c.Name, CookieAdvice.Explain(c.Name).Text, c.Until(now), c.Traits(),
            ValuesBox.IsChecked == true ? c.Value : $"verborgen ({c.Value.Length} tekens)", c)).ToList();
        ShowButtons();
    }

    private void Search_Changed(object sender, TextChangedEventArgs e) => ShowList();
    private void Sites_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowDetails();
    private void Items_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowButtons();
    private void Values_Click(object sender, RoutedEventArgs e) => ShowDetails();
    private void Sites_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Delete && RemoveButton.IsEnabled) Remove_Click(sender, e); }
    private void Items_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Delete && RemoveOneButton.IsEnabled) RemoveOne_Click(sender, e); }
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    // ---- Wissen ----

    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        var sites = Selected.Where(s => s.Count > 0).Select(s => s.Site).ToList();
        if (sites.Where(_settings.ProtectedCookieSites.Contains).ToList() is { Count: > 0 } kept && !Ask($"{string.Join(", ", kept)} is beschermd. Toch wissen? Je wordt er afgemeld.")) return;
        await RemoveAsync(sites);
    }

    private async void RemoveOne_Click(object sender, RoutedEventArgs e) => await DoAsync(async () =>
    {
        var items = Items.SelectedItems.Cast<CookieRow>().Select(r => r.Item).ToList();
        await _browser.Remove(items, []);
        return Count(items.Count);
    });

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = ClearButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var all = _cookies.Select(c => c.Site).Distinct().ToList();
        void Add(string text, List<string> sites)
        {
            var item = new MenuItem { Header = $"{text} ({sites.Count})", IsEnabled = sites.Count > 0 };
            item.Click += async (_, _) =>
            {
                if (Ask($"De cookies en opgeslagen gegevens van {sites.Count} {(sites.Count == 1 ? "site" : "sites")} wissen? Je wordt daar afgemeld. Dit kan niet ongedaan gemaakt worden.")) await RemoveAsync(sites);
            };
            menu.Items.Add(item);
        }
        Add("Alle sites behalve de beschermde", all.Except(_settings.ProtectedCookieSites).ToList());
        Add("Alleen sites op de adblocklijst", all.Except(_settings.ProtectedCookieSites).Where(_browser.IsTracker).ToList());
        Add("Alle sites, ook de beschermde", all);
        menu.IsOpen = true;
    }

    private bool Ask(string question) =>
        MessageBox.Show(Window.GetWindow(this)!, question, "Cookies wissen", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

    private static string Count(int count) => $"{count} {(count == 1 ? "cookie" : "cookies")} gewist. Een open pagina kan nieuwe maken.";

    private Task RemoveAsync(IReadOnlyCollection<string> sites) => DoAsync(async () =>
    {
        var items = _cookies.Where(c => sites.Contains(c.Site)).ToList();
        await _browser.Remove(items, sites);
        return Count(items.Count);
    });

    private async Task DoAsync(Func<Task<string>> action)
    {
        if (_busy) return;
        _busy = true;
        ShowButtons();
        string result;
        try { result = await action(); }
        catch (Exception ex) { result = $"Dat lukte niet: {ex.Message}"; }
        _busy = false;
        await LoadAsync(result);
        ShowButtons();
    }

    // ---- Regels ----

    /// <summary>Staat elke gekozen site er al in, dan gaan ze eruit; anders komen ze er allemaal bij.</summary>
    private bool Toggle(List<string> list)
    {
        var sites = Selected.Select(s => s.Site).ToList();
        bool add = !sites.All(list.Contains);
        list.RemoveAll(sites.Contains);
        if (add) list.AddRange(sites);
        _settings.Save();
        return add;
    }

    private void Protect_Click(object sender, RoutedEventArgs e)
    {
        bool on = Toggle(_settings.ProtectedCookieSites);
        ShowList();
        StateText.Text = on ? "Beschermd: blijft staan bij 'Alles wissen' en bij het sluiten." : "Niet meer beschermd.";
    }

    private async void Third_Click(object sender, RoutedEventArgs e) => await DoAsync(async () =>
    {
        bool on = Toggle(_settings.ThirdPartySites);
        await _browser.Restart();
        return on ? "Cookies van derden zijn hier nu toegelaten." : "Cookies van derden zijn hier weer geblokkeerd.";
    });

    private async void Block_Click(object sender, RoutedEventArgs e)
    {
        if (!_loading) await DoAsync(SwitchThirdPartyAsync);
    }

    private async Task<string> SwitchThirdPartyAsync()
    {
        _settings.BlockThirdPartyCookies = BlockBox.IsChecked == true;
        _settings.Save();
        await _browser.Restart();
        return _settings.BlockThirdPartyCookies ? "Cookies van derden worden geblokkeerd." : "Cookies van derden zijn overal toegelaten.";
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.ClearCookiesOnExit = ExitBox.IsChecked == true;
        _settings.Save();
        StateText.Text = !_settings.ClearCookiesOnExit ? "Cookies blijven staan na het sluiten."
            : _settings.ProtectedCookieSites.Count == 0 ? "Let op: nog geen enkele site is beschermd. Je wordt bij het sluiten overal afgemeld."
            : $"Bij het sluiten blijven alleen {string.Join(", ", _settings.ProtectedCookieSites)} staan.";
    }
}

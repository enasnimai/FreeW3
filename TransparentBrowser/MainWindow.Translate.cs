using Microsoft.Web.WebView2.Core;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

/// <summary>Een pagina die vertaald wordt of is.</summary>
public sealed class PageTranslation(string site, string from, string to, OnlineTranslator? online)
{
    public string Site => site;
    public string From => from;
    public string To => to;
    /// <summary>null: op deze pc.</summary>
    public OnlineTranslator? Online => online;
    public CancellationTokenSource Stop { get; } = new();
    public int Context { get; set; }
    /// <summary>De pagina waarvoor je ja zei. Sommige sites wisselen van pagina zonder nieuwe te laden.</summary>
    public string Page { get; init; } = "";
    public bool Left(string address) => online is not null && FavoriteCare.Key(address) != Page;
    public string Text { get; set; } = "Translating…";
    public bool Shown { get; set; }
}

// Pagina's vertalen: standaard op deze pc, en alleen op vraag via een dienst op het internet.
public partial class MainWindow
{
    private static string OnlineFile => Path.Combine(DataFolder, "vertaaldienst.dat");
    private static readonly string PageScript = Path.Combine(AppContext.BaseDirectory, "translate", "pagina.js");
    private readonly HashSet<string> _mayGoOnline = []; // Site en dienst waarvoor je deze keer ja zei. Komt niet op schijf.
    private LanguageKit? _languages;
    private TranslateEngine? _translator;
    private CancellationTokenSource? _addingLanguage;
    private bool _fillingTranslate;
    private LanguageKit Languages => _languages ??= new LanguageKit(DataFolder);
    private TranslateEngine Translator => _translator ??= new TranslateEngine(BrowserHost, Languages);

    private sealed record LanguageItem(string Code) { public override string ToString() => LanguageCatalog.NameOf(Code); }
    private sealed record WithItem(OnlineTranslator? Service) { public override string ToString() => Service?.Name ?? "On this PC"; }

    private static bool Translatable(string? url) => IsWebUri(url ?? "") && !StartPage.Is(url) && !DocPage.Is(url);

    private void OfferTranslation(BrowserTab tab, CoreWebView2 core, CoreWebView2ContextMenuRequestedEventArgs args)
    {
        if (args.ContextMenuTarget is { IsEditable: true } or { HasLinkUri: true } || !Translatable(core.Source)) return;
        var item = core.Environment.CreateContextMenuItem("Translate page", null, CoreWebView2ContextMenuItemKind.Command);
        item.CustomItemSelected += (_, _) => Dispatcher.InvokeAsync(() => { if (tab == _tab) ShowTranslateBar(); });
        args.MenuItems.Add(item);
    }

    private async void ShowTranslateBar()
    {
        if (_tab is not { Core: { } core } tab || !Translatable(core.Source)) { StatusText.Text = "Open a web page first; then FreeW3 can translate it."; return; }
        TranslateBar.Visibility = Visibility.Visible;
        if (tab.Translation is not null) { ShowTranslation(); return; }
        var about = await AboutPageAsync(core);
        if (tab != _tab || TranslateBar.Visibility != Visibility.Visible) return;
        var own = _settings.TranslateTo.Length > 0 ? _settings.TranslateTo : LanguageCatalog.Plain(CultureInfo.CurrentUICulture.Name);
        await FillTranslateAsync(about.Language, own == about.Language ? "en" : own);
    }

    /// <summary>De keuzes. Zonder verbinding toont FreeW3 gewoon wat er al op deze pc staat.</summary>
    private async Task FillTranslateAsync(string from, string to)
    {
        var codes = Languages.Pairs.SelectMany(p => new[] { p.From, p.To }).ToHashSet();
        string problem = "";
        if (CloudHttp() is { } http)
            using (http)
                try
                {
                    TranslateText.Text = "Looking up the languages…";
                    using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                    codes = (await Languages.AllAsync(http, limit.Token)).SelectMany(p => new[] { p.From, p.To }).ToHashSet();
                }
                catch (Exception ex) when (TranslationFault(ex)) { problem = "Mozilla's list of languages cannot be reached now. You see the languages on this PC."; }
        else problem = "The VPN is on but not connected. You see the languages on this PC.";
        if (OnlineTranslator.Load(OnlineFile) is not null) codes.UnionWith([from, to]);
        codes.Remove("");
        _fillingTranslate = true;
        var items = codes.Select(c => new LanguageItem(c)).OrderBy(i => i.ToString(), StringComparer.CurrentCulture).ToList();
        (TranslateFrom.ItemsSource, TranslateTo.ItemsSource) = (items, items);
        (TranslateFrom.SelectedItem, TranslateTo.SelectedItem) = (items.FirstOrDefault(i => i.Code == from), items.FirstOrDefault(i => i.Code == to));
        FillTranslators();
        _fillingTranslate = false;
        ShowTranslation();
        if (problem.Length > 0 && _tab?.Translation is null) TranslateText.Text = problem;
    }

    private void FillTranslators()
    {
        var service = _settings.PrivacyEnabled ? null : OnlineTranslator.Load(OnlineFile);
        TranslateWith.ItemsSource = service is null ? new[] { new WithItem(null) } : [new WithItem(null), new WithItem(service)];
        TranslateWith.SelectedIndex = 0; // Altijd eerst op deze pc.
        TranslateWith.Visibility = service is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void TranslateChoice_Changed(object sender, SelectionChangedEventArgs e) { if (!_fillingTranslate) ShowTranslation(); }

    private (string From, string To, OnlineTranslator? Online)? TranslateChoice() =>
        TranslateFrom.SelectedItem is LanguageItem from && TranslateTo.SelectedItem is LanguageItem to ? (from.Code, to.Code, (TranslateWith.SelectedItem as WithItem)?.Service) : null;

    private void ShowTranslation()
    {
        if (TranslateBar.Visibility != Visibility.Visible) return;
        var now = _tab?.Translation;
        bool busy = _addingLanguage is not null;
        TranslateButton.IsEnabled = !busy && TranslateChoice() is not null;
        TranslateStopButton.Visibility = TranslateProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        TranslateBackButton.Visibility = now is null ? Visibility.Collapsed : Visibility.Visible;
        if (busy) return;
        TranslateText.Text = now is not null ? now.Text : TranslateChoice() is { } choice ? Advice(choice.From, choice.To, choice.Online) : "Choose the language of this page and the language you want to read.";
    }

    private string Advice(string from, string to, OnlineTranslator? online)
    {
        if (from == to) return "Choose two different languages.";
        if (online is not null) return $"The text of this page will be sent to {online.Name}. Do not use this for mail, banking, health or other private pages.";
        var here = Languages.Pairs;
        bool Has(string a, string b) => here.Any(p => p.From == a && p.To == b);
        return Has(from, to) || Has(from, "en") && Has("en", to) ? "Translated on this PC. The text goes nowhere." : "This language is not on this PC yet. FreeW3 adds it first, from Mozilla. After that the text of your pages stays here.";
    }

    private async void Translate_Click(object sender, RoutedEventArgs e)
    {
        if (_tab is not { Core: { } core } tab || TranslateChoice() is not { } choice || !Translatable(core.Source)) return;
        var (from, to, online) = choice;
        if (from == to) { ShowTranslation(); return; }
        var url = core.Source;
        if (online is null ? !await AddLanguagesAsync(from, to) : !await MayGoOnlineAsync(core, online)) return;
        if (tab.IsClosed || tab.Core != core || core.Source != url) return; // Je bent intussen ergens anders.
        if (_settings.TranslateTo != to) { _settings.TranslateTo = to; _settings.Save(); }
        await BackToOriginalAsync(tab);
        await TranslateAsync(tab, core, new PageTranslation(new Uri(url).Host, from, to, online) { Page = FavoriteCare.Key(url) });
    }

    private static bool TranslationFault(Exception ex) => ex is HttpRequestException or IOException or InvalidDataException or JsonException or KeyNotFoundException or InvalidOperationException or OperationCanceledException or TimeoutException or UnauthorizedAccessException or COMException or ArgumentException;

    private async Task<bool> AddLanguagesAsync(string from, string to)
    {
        var here = Languages.Pairs;
        bool Has(string a, string b) => here.Any(p => p.From == a && p.To == b);
        if (Has(from, to) || Has(from, "en") && Has("en", to)) return true;
        using var http = CloudHttp();
        if (http is null) { TranslateText.Text = "The VPN is on but not connected. Nothing is downloaded."; return false; }
        using var stop = _addingLanguage = new CancellationTokenSource();
        string? problem = null;
        ShowTranslation();
        try
        {
            var path = LanguageCatalog.Path(await Languages.AllAsync(http, stop.Token), from, to) ?? throw new InvalidDataException($"there is no translator from {LanguageCatalog.NameOf(from)} to {LanguageCatalog.NameOf(to)}.");
            _translator?.Stop(); // Die houdt nog de oude lijst vast.
            await Languages.AddAsync(http, path.Where(p => !Languages.Has(p)), new Progress<(string Text, double Part)>(p => { if (_addingLanguage is not null) (TranslateText.Text, TranslateProgress.Value) = (p.Text, p.Part); }), stop.Token);
            RefreshTranslatePage();
            return true;
        }
        catch (Exception ex) when (TranslationFault(ex)) { problem = stop.IsCancellationRequested ? "Stopped. Nothing was added." : $"Could not add the language: {ex.Message}"; return false; }
        finally { _addingLanguage = null; ShowTranslation(); if (problem is not null) TranslateText.Text = problem; }
    }

    private async Task<bool> MayGoOnlineAsync(CoreWebView2 core, OnlineTranslator online)
    {
        if (_settings.PrivacyEnabled) { TranslateText.Text = "Privacy is on, so FreeW3 sends no pages to a translation service."; return false; }
        if (_settings.VpnEnabled && _route is null) { TranslateText.Text = "The VPN is on but not connected. Nothing is sent."; return false; }
        var site = new Uri(core.Source).Host;
        var about = await AboutPageAsync(core);
        if (!about.Secret && _mayGoOnline.Contains($"{site}|{online.Name}")) return true;
        var warning = about.Secret ? "This page has a field for a password, code or card. Better translate it on this PC.\n\n" : "";
        if (MessageBox.Show(this, $"{warning}The text of this page on {site} leaves your PC and goes to {online.Name}. That also counts for names, messages and amounts on it. Do not do this with mail, banking, health or other private pages.\n\nSend the text?",
            "Translate with an online service", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return false;
        _mayGoOnline.Add($"{site}|{online.Name}");
        return true;
    }

    // ---- De pagina zelf ----

    /// <summary>Een eigen wereld naast die van de pagina: onze functies zijn voor de site onzichtbaar.</summary>
    private static async Task<int> EnterPageAsync(CoreWebView2 core)
    {
        using var tree = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Page.getFrameTree", "{}"));
        var frame = tree.RootElement.GetProperty("frameTree").GetProperty("frame").GetProperty("id").GetString();
        using var world = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Page.createIsolatedWorld", JsonSerializer.Serialize(new { frameId = frame, worldName = "FreeW3" })));
        int context = world.RootElement.GetProperty("executionContextId").GetInt32();
        await RunInPageAsync(core, context, await File.ReadAllTextAsync(PageScript));
        return context;
    }

    private static async Task<string> RunInPageAsync(CoreWebView2 core, int context, string script)
    {
        using var json = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new { expression = script, contextId = context, returnByValue = true })));
        if (json.RootElement.TryGetProperty("exceptionDetails", out _)) throw new InvalidDataException("this page does not let itself be translated.");
        return json.RootElement.GetProperty("result").TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
    }

    private static async Task<(string Language, bool Secret)> AboutPageAsync(CoreWebView2 core)
    {
        try
        {
            using var json = JsonDocument.Parse(await RunInPageAsync(core, await EnterPageAsync(core), "fw3.about()"));
            var root = json.RootElement;
            return (LanguageGuess.Of(root.GetProperty("text").GetString() ?? "", root.GetProperty("lang").GetString() ?? ""), root.GetProperty("secret").GetBoolean());
        }
        catch (Exception ex) when (TranslationFault(ex)) { return ("", true); }
    }

    private async Task TranslateAsync(BrowserTab tab, CoreWebView2 core, PageTranslation job)
    {
        tab.Translation = job;
        var stop = job.Stop.Token;
        void Tell(string text) { job.Text = text; if (tab == _tab && tab.Translation == job) ShowTranslation(); }
        Tell(job.Online is null ? "Starting the translator…" : $"Sending text to {job.Online.Name}…");
        var by = job.Online is null ? "on this PC" : $"by {job.Online.Name}";
        try
        {
            using var http = job.Online is null ? null : VpnRoute.CreateHttpClient(_route, redirect: false);
            job.Context = await EnterPageAsync(core);
            await RunInPageAsync(core, job.Context, job.Online is null ? "fw3.start()" : "fw3.start(false)");
            while (!stop.IsCancellationRequested)
            {
                using var batch = JsonDocument.Parse(await RunInPageAsync(core, job.Context, "fw3.take(40, 6000)"));
                stop.ThrowIfCancellationRequested();
                if (job.Left(core.Source)) { StopOnline(tab, core.Source); return; }
                var units = batch.RootElement.GetProperty("units").EnumerateArray().Select(u => (Key: u.GetProperty("k").GetInt32(), Html: u.GetProperty("h").GetString()!)).ToList();
                if (units.Count == 0)
                {
                    if (!job.Shown || job.Text.StartsWith("Translating")) Tell($"Translated from {LanguageCatalog.NameOf(job.From)} to {LanguageCatalog.NameOf(job.To)}, {by}. A machine did this, so it can be wrong.");
                    job.Shown = true;
                    if (job.Online is not null) { Tell($"{job.Text} Text that appears later was not sent; press Translate again for that."); return; }
                    await Task.Delay(tab == _tab ? 1000 : 4000, stop); // Een pagina kan later nog tekst bijladen.
                    continue;
                }
                var texts = units.Select(u => u.Html).ToList();
                var done = job.Online is null ? await Translator.TranslateAsync(_environment ?? throw new InvalidOperationException("The browser engine is not running."), job.From, job.To, texts, stop)
                    : await job.Online.TranslateAsync(http!, job.From, job.To, texts, stop);
                stop.ThrowIfCancellationRequested();
                await RunInPageAsync(core, job.Context, $"fw3.put({JsonSerializer.Serialize(units.Select((u, i) => new { k = u.Key, h = done[i] }))})");
                int left = batch.RootElement.GetProperty("left").GetInt32();
                Tell(left > 0 ? $"Translating {by}: {left} pieces of text to go…" : $"Translating {by}…");
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception ex) when (TranslationFault(ex)) { if (tab.Translation == job && !stop.IsCancellationRequested) Tell($"The translation stopped: {ex.Message}"); }
        finally { _ = RestTranslatorAsync(); }
    }

    /// <summary>Een paar minuten niets te doen: het geheugen teruggeven.</summary>
    private async Task RestTranslatorAsync()
    {
        await Task.Delay(TimeSpan.FromMinutes(5));
        if (_translator is { Running: true } engine && DateTime.UtcNow - engine.LastUse > TimeSpan.FromMinutes(4.5)) engine.Stop();
    }

    private async Task BackToOriginalAsync(BrowserTab tab)
    {
        if (tab.Translation is not { } job) return;
        job.Stop.Cancel();
        tab.Translation = null;
        if (job.Context != 0 && tab.Core is { } core)
            try { await RunInPageAsync(core, job.Context, "fw3.restore()"); }
            catch (Exception ex) when (TranslationFault(ex)) { }
        ShowTranslation();
    }

    /// <summary>Ook zonder nieuwe pagina te laden, kan een site je ergens anders brengen. Een dienst krijgt dat nooit vanzelf.</summary>
    private void StopOnline(BrowserTab tab, string address)
    {
        if (tab.Translation is not { } job || job.Stop.IsCancellationRequested || !job.Left(address)) return;
        job.Stop.Cancel();
        job.Text = $"You are on another page now. FreeW3 does not send it to {job.Online!.Name} by itself. Press Translate if you want that.";
        if (tab == _tab) ShowTranslation();
    }

    /// <summary>Een andere pagina: de vertaling stopt, maar binnen dezelfde site lezen we verder in jouw taal.</summary>
    private static void LeaveTranslation(BrowserTab tab)
    {
        if (tab.Translation is not { } job || job.Stop.IsCancellationRequested) return;
        job.Stop.Cancel();
    }

    private async void FollowTranslation(BrowserTab tab, CoreWebView2 core)
    {
        if (tab.Translation is not { Stop.IsCancellationRequested: true } job) { if (tab == _tab && tab.Translation is null) TranslateBar.Visibility = Visibility.Collapsed; return; }
        // Een dienst op het internet krijgt nooit vanzelf een volgende pagina.
        bool same = job.Online is null && Translatable(core.Source) && new Uri(core.Source).Host == job.Site;
        if (same) same = (await AboutPageAsync(core)).Language is var language && language == job.From;
        if (tab.Translation != job || tab.IsClosed) return;
        tab.Translation = null;
        if (same) { await TranslateAsync(tab, core, new PageTranslation(job.Site, job.From, job.To, null)); return; }
        if (tab == _tab) TranslateBar.Visibility = Visibility.Collapsed;
    }

    /// <summary>Bij het wisselen van tabblad hoort de balk bij de pagina die je ziet.</summary>
    private void ShowTranslateFor(BrowserTab tab)
    {
        TranslateBar.Visibility = tab.Translation is not null ? Visibility.Visible : Visibility.Collapsed;
        if (tab.Translation is not { } job) return;
        _fillingTranslate = true;
        if (TranslateFrom.ItemsSource is not IEnumerable<LanguageItem> items) items = [];
        (TranslateFrom.SelectedItem, TranslateTo.SelectedItem) = (items.FirstOrDefault(i => i.Code == job.From), items.FirstOrDefault(i => i.Code == job.To));
        _fillingTranslate = false;
        ShowTranslation();
    }

    private void TranslateClose_Click(object sender, RoutedEventArgs e) => TranslateBar.Visibility = Visibility.Collapsed;
    private void TranslateStop_Click(object sender, RoutedEventArgs e) => _addingLanguage?.Cancel();
    private async void TranslateBack_Click(object sender, RoutedEventArgs e) { if (_tab is { } tab) await BackToOriginalAsync(tab); }
    private async void TranslateMore_Click(object sender, RoutedEventArgs e) => await ShowTranslatePageAsync();

    // ---- Talen en dienst ----

    private void RefreshTranslatePage() { foreach (var page in AllTabs.Select(t => t.Inner).OfType<TranslatePage>()) page.ShowLanguages(); }

    private async Task ShowTranslatePageAsync()
    {
        if (AllTabs.FirstOrDefault(t => t.Inner is TranslatePage) is { } open) { ((TranslatePage)open.Inner!).ShowLanguages(); await ShowTabAsync(open); return; }
        await OpenInnerAsync(new TranslatePage(new(Languages, () => CloudHttp(), () => _translator?.Stop("The languages were changed."), () => OnlineTranslator.Load(OnlineFile), SaveOnline)), "Translation");
    }

    /// <summary>null: weghalen.</summary>
    private bool SaveOnline(OnlineTranslator? service)
    {
        if (service is null) { File.Delete(OnlineFile); _mayGoOnline.Clear(); foreach (var tab in AllTabs) if (tab.Translation?.Online is not null) tab.Translation.Stop.Cancel(); }
        else if (!MayConnect()) return false;
        else service.Save(OnlineFile);
        FillTranslators();
        ShowTranslation();
        return true;
    }
}

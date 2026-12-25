using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace TransparentBrowser;

// "Reclame blokkeren" in het rechtermuismenu.
public partial class MainWindow
{
    private readonly Stack<string> _ownBlocks = new();
    private CoreWebView2? _picking;

    private void OfferBlocking(BrowserTab tab, CoreWebView2 core, CoreWebView2ContextMenuRequestedEventArgs args)
    {
        if (!IsWebUri(core.Source) || StartPage.Is(core.Source) || !AdBlockActive(core)) return;
        var target = args.ContextMenuTarget;
        if (target.IsEditable || target.HasSelection) return;
        var frame = target.IsRequestedForMainFrame ? "" : target.FrameUri;
        var menu = core.Environment.CreateContextMenuItem("Reclame blokkeren", null, CoreWebView2ContextMenuItemKind.Submenu);
        void Add(string text, Action action)
        {
            var item = core.Environment.CreateContextMenuItem(text, null, CoreWebView2ContextMenuItemKind.Command);
            item.CustomItemSelected += (_, _) => Dispatcher.InvokeAsync(action);
            menu.Children.Add(item);
        }
        void Pick(string kind)
        {
            if (tab.IsClosed) return;
            _picking = core;
            core.PostWebMessageAsJson(JsonSerializer.Serialize(new { tbPick = kind, frame }));
        }
        Add("Alleen dit", () => Pick("one"));
        Add("De hele rij of groep", () => Pick("group"));
        // Komt het van een andere site, dan kan alles daarvan overal weg.
        if (ForeignSite(core.Source, frame, target.HasSourceUri ? target.SourceUri : "", target.HasLinkUri ? target.LinkUri : "") is { } site)
            Add($"Alles van {site}, op elke site", () => Block($"||{site}^$third-party", core));
        args.MenuItems.Insert(0, menu);
        if (args.MenuItems.Count > 1) args.MenuItems.Insert(1, core.Environment.CreateContextMenuItem("", null, CoreWebView2ContextMenuItemKind.Separator));
    }

    /// <summary>De eerste herkomst die niet bij de pagina zelf hoort.</summary>
    private static string? ForeignSite(string page, params string[] sources)
    {
        var own = Domains.Registrable(new Uri(page).IdnHost.ToLowerInvariant());
        return sources.Where(IsWebUri).Select(s => Domains.Registrable(new Uri(s).IdnHost.ToLowerInvariant())).FirstOrDefault(s => s.Contains('.') && !Firewall.SameOwner(s, own));
    }

    /// <summary>Het antwoord van de pagina. Een site kan dit namaken, maar enkel om bij zichzelf iets te verbergen, en alleen als jij net koos.</summary>
    private void OnPicked(CoreWebView2 core, string selector)
    {
        if (_picking != core) return;
        _picking = null;
        if (selector.Length is 0 or > 500 || selector.IndexOfAny(['{', '}', '\n', '\r', ',', '@', '\\', '/']) >= 0 || !Uri.TryCreate(core.Source, UriKind.Absolute, out var uri))
        {
            StatusText.Text = "Dit deel is te groot of niet te herkennen. Probeer het op de reclame zelf.";
            return;
        }
        Block($"{Domains.Registrable(uri.IdnHost.ToLowerInvariant())}##{selector}", core);
        core.PostWebMessageAsJson(JsonSerializer.Serialize(new { tbCss = $"{selector}{{display:none!important}}\n" }));
    }

    private void Block(string rule, CoreWebView2 core)
    {
        try
        {
            _filters.AddOwn(rule);
            if (!_settings.PrivacyEnabled) _lists.Remember(rule); // In privacy komt de naam van de site nergens op schijf.
            _ownBlocks.Push(rule);
            StatusText.Text = "Geblokkeerd. Ongedaan maken: rechtsklik op de knop Adblock.";
            if (rule.StartsWith("||")) core.Reload();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = $"Bewaren lukte niet: {ex.Message}"; }
    }

    private async void UndoBlock_Click(object sender, RoutedEventArgs e)
    {
        if (!_ownBlocks.TryPop(out var rule)) return;
        try
        {
            _lists.Forget(rule);
            var kept = _ownBlocks.ToList();
            var filters = await Task.Run(() => _lists.LoadCached(_settings.FilterLists));
            if (_settings.PrivacyEnabled) foreach (var own in kept) filters.AddOwn(own);
            _filters = filters;
            _browser?.CoreWebView2?.Reload();
            StatusText.Text = "De blokkering is weg.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StatusText.Text = $"Ongedaan maken lukte niet: {ex.Message}"; }
    }
}

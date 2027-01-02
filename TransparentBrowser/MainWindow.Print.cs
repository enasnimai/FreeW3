using Microsoft.Web.WebView2.Core;
using System.Runtime.InteropServices;
using System.Windows.Input;

namespace TransparentBrowser;

// Afdrukken. Het voorbeeldvenster van de motor kan een pdf gewoon op de pc zetten; blijven downloads in FreeW3, dan neemt dit zijn plaats in.
public partial class MainWindow
{
    /// <summary>Hoe de draaiende motor gestart is. Verandert de keuze, dan moet ze opnieuw starten.</summary>
    private bool _engineKeepsPrints;

    /// <summary>Zonder het voorbeeldvenster van de motor toont ook een knop op een site enkel de printers van Windows.</summary>
    private string PrintArguments() => (_engineKeepsPrints = _settings.Container) ? "--disable-print-preview" : "";

    private bool PrintsHere(BrowserTab? tab) => _settings.Container && tab is { Inner: null, Core: { } core } && !DocPage.Is(core.Source);

    /// <summary>Ctrl+P, in het hoofdvenster en in een los venster.</summary>
    internal bool PrintKey(BrowserTab? tab, KeyEventArgs e)
    {
        if (e.Key != Key.P || Keyboard.Modifiers != ModifierKeys.Control || !_settings.Edge.Shortcuts || !PrintsHere(tab)) return false;
        e.Handled = true;
        Dispatcher.InvokeAsync(() => PrintAsync(tab!));
        return true;
    }

    private void OfferPrinting(BrowserTab tab, CoreWebView2 core, CoreWebView2ContextMenuRequestedEventArgs args)
    {
        if (!PrintsHere(tab)) return;
        for (int i = 0; i < args.MenuItems.Count; i++)
        {
            if (!args.MenuItems[i].Name.Equals("print", StringComparison.OrdinalIgnoreCase)) continue;
            var own = core.Environment.CreateContextMenuItem(args.MenuItems[i].Label, null, CoreWebView2ContextMenuItemKind.Command);
            own.CustomItemSelected += (_, _) => Dispatcher.InvokeAsync(() => PrintAsync(tab));
            args.MenuItems.RemoveAt(i);
            args.MenuItems.Insert(i, own);
        }
    }

    private async Task PrintAsync(BrowserTab tab)
    {
        if (_savingPage || tab is not { IsClosed: false, Core: { } core }) return;
        var window = new PrintWindow { Owner = tab.Float is { } apart ? apart : this };
        _savingPage = true;
        bool go;
        try { go = window.ShowDialog() == true; }
        finally { _savingPage = false; }
        if (!go || tab.IsClosed) return;
        if (!window.Paper) { await SavePageAsync(tab, core, page: true, PageFormat.Pdf); return; }
        try { core.ShowPrintUI(CoreWebView2PrintDialogKind.System); }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or ArgumentException) { StatusText.Text = $"Could not print: {ex.Message}"; }
    }
}

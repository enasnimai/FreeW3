using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace TransparentBrowser;

// Een pagina of link openen in de echte Tor Browser.
public partial class MainWindow
{
    private TorSuite? _torSuite;
    private TorSuite Tor => _torSuite ??= new TorSuite(HomeFolder);

    private void OfferTor(CoreWebView2 core, CoreWebView2ContextMenuRequestedEventArgs args)
    {
        if (Tor.Program is null) return; // Niet gekozen, dan ook niet aanbieden.
        var target = args.ContextMenuTarget;
        var link = target.HasLinkUri ? target.LinkUri : null;
        if (target.IsEditable || target.HasSelection && link is null) return;
        var url = link ?? core.Source;
        if (!IsWebUri(url) || StartPage.Is(url) || StartPage.Is(core.Source)) return;
        var item = core.Environment.CreateContextMenuItem(link is null ? "Open page in Tor Browser" : "Open link in Tor Browser", null, CoreWebView2ContextMenuItemKind.Command);
        item.CustomItemSelected += (_, _) => Dispatcher.InvokeAsync(() => OpenInTorAsync(url));
        args.MenuItems.Add(item);
    }

    private async void TorPage_Click(object sender, RoutedEventArgs e)
    {
        var url = _browser?.CoreWebView2?.Source;
        await OpenInTorAsync(IsWebUri(url ?? "") && !StartPage.Is(url) ? url : null);
    }

    /// <param name="url">null: gewoon starten.</param>
    private async Task OpenInTorAsync(string? url)
    {
        if (OnlyMain("Tor Browser")) return;
        if (Tor.Program is null)
        {
            StatusText.Text = "Tor Browser has not been added yet. Click Add.";
            await OpenComponentsAsync();
            return;
        }
        try
        {
            if (Tor.Running)
            {
                // Een lopende Tor Browser neemt met opzet niets aan van andere programma's.
                if (url is null) { StatusText.Text = "Tor Browser is already open."; return; }
                Clipboard.SetText(url);
                StatusText.Text = "Tor Browser is already open. The address is on the clipboard: paste it there.";
                return;
            }
            Tor.Start(url);
            StatusText.Text = "Starting Tor Browser. It has its own connection; the VPN of FreeW3 does not apply there.";
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException or ExternalException) { StatusText.Text = $"Could not open Tor Browser: {ex.Message}"; }
    }
}

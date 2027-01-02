using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Net.Http;
using System.Windows;

namespace TransparentBrowser;

// Koppelingen met Google Drive, OneDrive en eigen servers, voor de back-up.
public partial class MainWindow
{
    private static string CloudFilePath => Path.Combine(DataFolder, "koppelingen.dat");
    private readonly CloudApps _cloudApps = CloudApps.Read();
    private CloudBook? _cloud;
    private CloudBook Cloud => _cloud ??= new CloudBook(CloudFilePath);
    private (CloudSignIn Ask, BrowserTab Tab)? _signIn;
    private CancellationTokenSource? _signInStop;

    /// <summary>Geen vaste tijd voor alles samen: een back-up kan groot zijn.</summary>
    /// <param name="link">Voor welke koppeling: een server in huis gaat niet langs de VPN.</param>
    private HttpClient? CloudHttp(CloudLink? link = null, Action<string>? unknown = null)
    {
        bool home = link?.AtHome == true;
        if (!home && _settings.VpnEnabled && _route is null) return null;
        var http = home ? HomeNet.Create(link!.Pin, unknown) : VpnRoute.CreateHttpClient(_route);
        http.Timeout = Timeout.InfiniteTimeSpan;
        return http;
    }

    private async Task ShowConnectionsAsync(string? state = null)
    {
        if (OnlyMain("Connections")) return;
        if (AllTabs.FirstOrDefault(t => t.Inner is ConnectionsPage) is { } open) { ((ConnectionsPage)open.Inner!).ShowCards(state); await ShowTabAsync(open); return; }
        var page = new ConnectionsPage(new(() => Cloud, _cloudApps, (link, unknown) => CloudHttp(link, unknown), MayConnect, SignInAsync, link => MakeBackup(link), RestoreFrom, WorkFolder));
        await OpenInnerAsync(page, "Connections");
        if (state is not null) page.ShowCards(state);
    }

    private bool MayConnect()
    {
        if (_settings.PrivacyEnabled) { StatusText.Text = "Turn Privacy off first: a connection has to be remembered."; return false; }
        if (Secrets.Vault is not null) return true;
        if (MessageBox.Show(this, "FreeW3 only remembers connections behind a lock. Without one, any program running under your Windows account could use them.\n\nSet a lock now?", "Set a lock first", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes) ChangeLock();
        return Secrets.Vault is not null;
    }

    private async Task SignInAsync(CloudKind kind)
    {
        var ask = new CloudSignIn(kind, _cloudApps);
        if (await OpenTabAsync(null) is not { Core: { } core } tab) return;
        _signIn = (ask, tab); // Vóór het openen: de terugkeer kan meteen komen.
        core.Navigate(ask.Address);
    }

    /// <summary>De terugkeer na het aanmelden. Dat adres bestaat niet echt; er gaat dus niets naar toe.</summary>
    private bool CatchesSignIn(BrowserTab tab, CoreWebView2NavigationStartingEventArgs args)
    {
        if (_signIn is not { } now || now.Tab != tab || now.Ask.Take(args.Uri) is not { } answer) return false;
        args.Cancel = tab.TakenOver = true;
        _signIn = null;
        Dispatcher.InvokeAsync(() => FinishSignInAsync(now.Ask, tab, answer.Code, answer.Problem));
        return true;
    }

    private async Task FinishSignInAsync(CloudSignIn ask, BrowserTab tab, string? code, string? problem)
    {
        await ShowConnectionsAsync("Connecting…");
        await CloseTabAsync(tab);
        if (code is not null)
            try
            {
                using var http = CloudHttp() ?? throw new InvalidOperationException("The VPN is not connected.");
                using var stop = _signInStop = new CancellationTokenSource(TimeSpan.FromMinutes(1));
                var link = await ask.FinishAsync(http, code, stop.Token);
                if (!MayConnect()) problem = "Not connected.";
                else
                {
                    Cloud.Links.RemoveAll(l => l.Kind == ask.Kind);
                    Cloud.Links.Add(link);
                    Cloud.Save();
                    problem = $"Connected with {link.Name}.";
                }
            }
            catch (Exception ex) when (ConnectionsPage.Known(ex)) { problem = ex is OperationCanceledException ? "Not connected: it was stopped or took too long." : $"Not connected: {ex.Message}"; }
            finally { _signInStop = null; }
        await ShowConnectionsAsync(problem);
    }
}

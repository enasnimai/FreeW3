using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TransparentBrowser;

/// <summary>Een terminal op een server, zoals PuTTY.</summary>
public partial class SshPage : UserControl
{
    private const string Site = "terminal.transparentbrowser.internal";
    private const string Policy = "Content-Security-Policy: default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src data:; frame-ancestors 'none'; base-uri 'none'; form-action 'none'\r\nX-Content-Type-Options: nosniff\r\nCache-Control: no-store";
    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "terminal");
    private readonly SshBook _book;
    private readonly Func<(bool Allowed, VpnRoute? Route)> _route;
    private readonly Func<CoreWebView2Environment?> _environment;
    private readonly Action<string> _title;
    private WebView2? _view;
    private SshSession? _session;
    private CancellationTokenSource? _trying;
    private byte[]? _key;
    private int _columns = 80, _rows = 24, _size = 15;
    private bool _viaVpn;

    /// <param name="title">Zet de naam van het tabblad.</param>
    public SshPage(SshBook book, Func<(bool, VpnRoute?)> route, Func<CoreWebView2Environment?> environment, Action<string> title)
    {
        InitializeComponent();
        (_book, _route, _environment, _title) = (book, route, environment, title);
        ShowServers();
        ShowKey();
        // Een ander tabblad kan de lijst gewijzigd hebben.
        IsVisibleChanged += (_, _) => { if (IsVisible && Servers.Items.Count != _book.Servers.Count) ShowServers(); };
    }

    public bool Connected => _session is not null || _trying is not null;
    public bool ViaVpn => Connected && _viaVpn;
    /// <summary>De toetsen zijn voor de server, niet voor de browser.</summary>
    /// <param name="source">Waar de toets vandaan komt; WPF weet zelf niet altijd dat het scherm van de motor de focus heeft.</param>
    public bool Takes(object source) => _session is not null && _view is { } view && (ReferenceEquals(source, view) || view.IsKeyboardFocusWithin);

    /// <summary>Vult het adres in; een bewaarde server met dat adres gaat voor. Verbinden doe je zelf.</summary>
    public void Prepare(string host)
    {
        if (_book.Servers.FirstOrDefault(s => s.Host.Equals(host, StringComparison.OrdinalIgnoreCase)) is { } known) { ShowServers(known); return; }
        New_Click(this, new());
        HostBox.Text = host;
        UserBox.Focus();
    }

    // ---- Servers ----

    private void ShowServers(SshServer? chosen = null)
    {
        Servers.ItemsSource = _book.Servers.ToList();
        Servers.SelectedItem = chosen;
        RemoveButton.IsEnabled = Servers.SelectedItem is not null;
    }

    private void ShowKey()
    {
        KeyText.Text = _key is null ? "geen" : KeyText.Tag as string ?? "sleutel";
        KeyRemoveButton.Visibility = _key is null ? Visibility.Collapsed : Visibility.Visible;
        PassphraseBox.IsEnabled = _key is not null;
    }

    private void Servers_Changed(object sender, SelectionChangedEventArgs e)
    {
        RemoveButton.IsEnabled = Servers.SelectedItem is not null;
        if (Servers.SelectedItem is not SshServer s) return;
        (NameBox.Text, HostBox.Text, PortBox.Text, UserBox.Text) = (s.Name, s.Host, $"{s.Port}", s.User);
        (_key, KeyText.Tag) = (s.Key.Length > 0 ? Convert.FromBase64String(s.Key) : null, s.KeyName);
        PasswordBox.Clear();
        PassphraseBox.Clear();
        ShowKey();
        StateText.Text = "";
    }

    private void Servers_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Servers.SelectedItem is not SshServer) return;
        if (_key is not null) Connect_Click(sender, e); else PasswordBox.Focus();
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        Servers.SelectedItem = null;
        (NameBox.Text, HostBox.Text, PortBox.Text, UserBox.Text, _key, StateText.Text) = ("", "", "22", "", null, "");
        PasswordBox.Clear();
        PassphraseBox.Clear();
        ShowKey();
        HostBox.Focus();
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (Servers.SelectedItem is not SshServer s) return;
        if (MessageBox.Show(Window.GetWindow(this)!, $"{s} verwijderen{(s.Key.Length > 0 ? ", met de bewaarde kopie van de sleutel" : "")}?", "Server verwijderen", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _book.Servers.Remove(s);
        _book.Save();
        New_Click(sender, e);
        ShowServers();
    }

    /// <summary>gebruiker@server:poort in het adresvak mag ook.</summary>
    private SshServer? Read()
    {
        var host = HostBox.Text.Trim();
        if (host.IndexOf('@') is > 0 and var at) (UserBox.Text, host) = (host[..at], host[(at + 1)..]);
        if (host.Count(c => c == ':') == 1 && host.Split(':') is [var name, var number] && int.TryParse(number, out _)) (host, PortBox.Text) = (name, number);
        host = host.Trim('[', ']');
        HostBox.Text = host;
        var problem = Uri.CheckHostName(host) == UriHostNameType.Unknown ? "Dit serveradres klopt niet. Gebruik een naam of IP-adres." : !int.TryParse(PortBox.Text, out int p) || p is < 1 or > 65535 ? "De poort klopt niet; voor SSH is dat meestal 22."
            : UserBox.Text.Trim().Length == 0 ? "Vul een gebruiker in." : null;
        if (problem is null) return new SshServer(NameBox.Text.Trim(), host, int.Parse(PortBox.Text), UserBox.Text.Trim(), _key is null ? "" : KeyText.Tag as string ?? "sleutel", _key is null ? "" : Convert.ToBase64String(_key));
        StateText.Text = problem;
        return null;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (Read() is not { } server) return;
        if (Servers.SelectedItem is SshServer old) _book.Servers.Remove(old);
        _book.Put(server);
        _book.Save();
        var (password, passphrase) = (PasswordBox.Password, PassphraseBox.Password);
        ShowServers(server);
        (PasswordBox.Password, PassphraseBox.Password) = (password, passphrase);
        StateText.Text = $"{server} is bewaard, zonder wachtwoord.";
    }

    private void Key_Click(object sender, RoutedEventArgs e)
    {
        var ssh = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Sleutelbestand kiezen", Filter = "Alle bestanden|*.*", InitialDirectory = Directory.Exists(ssh) ? ssh : "" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            if (new FileInfo(dialog.FileName).Length > 65536) { StateText.Text = "Dit is geen sleutelbestand."; return; }
            var data = File.ReadAllBytes(dialog.FileName);
            var text = System.Text.Encoding.Latin1.GetString(data);
            if (text.StartsWith("ssh-") || text.StartsWith("ecdsa-") || text.Contains("BEGIN SSH2 PUBLIC KEY")) { StateText.Text = "Dit is de publieke sleutel. Kies het bestand zonder .pub."; return; }
            if (!text.Contains("PRIVATE KEY") && !text.StartsWith("PuTTY-User-Key-File")) { StateText.Text = "Dit is geen privésleutel in de vorm van OpenSSH, PEM of PuTTY."; return; }
            (_key, KeyText.Tag, StateText.Text) = (data, Path.GetFileName(dialog.FileName), "");
            ShowKey();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { StateText.Text = $"Het bestand is niet te lezen: {ex.Message}"; }
    }

    private void KeyRemove_Click(object sender, RoutedEventArgs e) { _key = null; PassphraseBox.Clear(); ShowKey(); }
    private void Password_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) Connect_Click(sender, e); }

    // ---- Verbinden ----

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (_trying is not null) { _trying.Cancel(); return; }
        if (Connected || Read() is not { } server) return;
        var (allowed, route) = _route();
        bool local = await IsLocalAsync(server.Host, route is not null || !allowed);
        if (!allowed && !local) { StateText.Text = "De VPN staat aan maar is niet verbonden. Er wordt niets verstuurd."; return; }
        if (local) route = null; // Toestellen thuis zijn niet door de VPN te bereiken.
        if (_environment() is not { } environment) { StateText.Text = "De browsermotor start nog. Probeer het zo opnieuw."; return; }
        var trying = _trying = new CancellationTokenSource();
        _viaVpn = route is not null;
        ConnectButton.Content = "Stoppen";
        StateText.Text = "Verbinden…";
        var session = new SshSession();
        try
        {
            var login = new SshLogin(server.Host, server.Port, server.User, PasswordBox.Password, _key, PassphraseBox.Password);
            (LoginPanel.Visibility, TerminalPanel.Visibility) = (Visibility.Collapsed, Visibility.Visible);
            (CloseButton.Visibility, AgainButton.Visibility) = (Visibility.Visible, Visibility.Collapsed);
            TitleText.Text = $"Verbinden met {server}…";
            await OpenViewAsync(environment, trying.Token);
            session.Received += data => Dispatcher.InvokeAsync(() => { if (_session == session || _trying == trying) Post(new { uit = Convert.ToBase64String(data) }); });
            session.Closed += why => Dispatcher.InvokeAsync(() => { if (_session == session) Ended(why); });
            var place = SshBook.Place(server.Host, server.Port);
            var known = _book.Known.GetValueOrDefault(place);
            await Task.Run(() => session.ConnectAsync(login, route, known, key => Dispatcher.Invoke(() => Trust(place, server, key)), (text, visible) => Dispatcher.Invoke(() => Ask(text, visible)), _columns, _rows, trying.Token));
            trying.Token.ThrowIfCancellationRequested();
            _session = session;
            session.Resize(_columns, _rows); // Het venster kan ondertussen veranderd zijn.
            PasswordBox.Clear();
            PassphraseBox.Clear();
            TitleText.Text = $"{server}, {(route is null ? "rechtstreeks" : "door de VPN")}";
            _title($"{server}");
            _view?.Focus();
            Post(new { focus = true });
        }
        catch (Exception ex)
        {
            session.Dispose();
            CloseView();
            (LoginPanel.Visibility, TerminalPanel.Visibility) = (Visibility.Visible, Visibility.Collapsed);
            StateText.Text = ex is OperationCanceledException ? ex.Message.StartsWith("Je hebt") ? ex.Message : "Gestopt." : $"Verbinden lukte niet. {SshSession.Explain(ex)}";
        }
        finally
        {
            _trying = null;
            ConnectButton.Content = "Verbinden";
        }
    }

    /// <summary>Hoort dit bij het eigen netwerk? Met de VPN aan vragen we een gewone naam niet aan Windows: die vraag zou erbuiten gaan.</summary>
    private static async Task<bool> IsLocalAsync(string host, bool vpn)
    {
        if (Firewall.IsLocal(host)) return true;
        if (vpn || IPAddress.TryParse(host, out _)) return false;
        try { return (await Dns.GetHostAddressesAsync(host)).All(Subnet.IsPrivate); } catch (SocketException) { return false; }
    }

    private bool Trust(string place, SshServer server, SshHostKey key)
    {
        if (key.Trust == SshTrust.Known) return true;
        bool yes = key.Trust == SshTrust.New
            ? MessageBox.Show(Window.GetWindow(this)!, $"Je verbindt voor het eerst met {server.Host}, poort {server.Port}.\n\nVingerafdruk ({key.Type}):\nSHA256:{key.Fingerprint}\n\nVergelijk die met wat je beheerder of provider opgeeft. Vertrouw je deze server?", "Nieuwe server", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes
            : MessageBox.Show(Window.GetWindow(this)!, $"OPGELET: {server.Host} stelt zich voor met een andere sleutel dan vroeger.\n\nDat kan omdat de server opnieuw geïnstalleerd is. Het kan ook dat iemand ertussen zit en je wachtwoord wil lezen.\n\nNieuwe vingerafdruk ({key.Type}):\nSHA256:{key.Fingerprint}\n\nGa alleen door als je weet waarom dit veranderd is. Nieuwe sleutel vertrouwen?", "De server is veranderd", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
        if (!yes) return false;
        _book.Known[place] = [key.Line];
        _book.Save();
        return true;
    }

    /// <summary>Een extra vraag van de server, zoals een code uit een app.</summary>
    private string? Ask(string text, bool visible)
    {
        var plain = new TextBox { Margin = new Thickness(0, 10, 0, 14) };
        var hidden = new PasswordBox { Margin = plain.Margin };
        Control box = visible ? plain : hidden;
        System.Windows.Automation.AutomationProperties.SetName(box, "Antwoord");
        var ok = new Button { Content = "Doorgaan", IsDefault = true, MinWidth = 90 };
        var no = new Button { Content = "Annuleren", IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
        var window = new Window
        {
            Title = "Vraag van de server", Owner = Window.GetWindow(this), WindowStartupLocation = WindowStartupLocation.CenterOwner, SizeToContent = SizeToContent.Height, Width = 440, ResizeMode = ResizeMode.NoResize,
            Content = new StackPanel { Margin = new Thickness(20), Children = { new TextBlock { Text = text.Length > 600 ? text[..600] : text, TextWrapping = TextWrapping.Wrap }, box, new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, no } } } }
        };
        ok.Click += (_, _) => window.DialogResult = true;
        window.Loaded += (_, _) => box.Focus();
        return window.ShowDialog() == true ? visible ? plain.Text : hidden.Password : null;
    }

    private void Ended(string why)
    {
        _session?.Dispose();
        _session = null;
        var text = why.Length > 0 ? $"Verbinding verbroken: {why}" : "De verbinding is gesloten.";
        TitleText.Text = text;
        Post(new { regel = text }); // Wat op het scherm stond, blijft leesbaar.
        (CloseButton.Visibility, AgainButton.Visibility) = (Visibility.Collapsed, Visibility.Visible);
        _title("SSH-terminal");
    }

    /// <summary>Sluit de verbinding en het scherm.</summary>
    public void Stop(string why = "")
    {
        _trying?.Cancel();
        var session = _session;
        _session = null;
        session?.Dispose();
        CloseView();
        (LoginPanel.Visibility, TerminalPanel.Visibility) = (Visibility.Visible, Visibility.Collapsed);
        StateText.Text = why;
        _title("SSH-terminal");
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Stop("De verbinding is gesloten.");
    private void Back_Click(object sender, RoutedEventArgs e) => Stop();
    private void Bigger_Click(object sender, RoutedEventArgs e) => Resize(1);
    private void Smaller_Click(object sender, RoutedEventArgs e) => Resize(-1);
    private void Resize(int step) { _size = Math.Clamp(_size + step, 9, 32); Post(new { grootte = _size }); _view?.Focus(); }

    // ---- Het scherm ----

    private async Task OpenViewAsync(CoreWebView2Environment environment, CancellationToken stop)
    {
        CloseView();
        var view = _view = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(15, 19, 23) };
        System.Windows.Automation.AutomationProperties.SetName(view, "Terminal");
        Host.Children.Add(view);
        // Een eigen profiel zonder geschiedenis: extensies kunnen hier niet meelezen.
        var options = environment.CreateCoreWebView2ControllerOptions();
        (options.ProfileName, options.IsInPrivateModeEnabled) = ("Terminal", true);
        await view.EnsureCoreWebView2Async(environment, options);
        stop.ThrowIfCancellationRequested();
        var core = view.CoreWebView2;
        var s = core.Settings;
        (s.AreBrowserAcceleratorKeysEnabled, s.AreDefaultContextMenusEnabled, s.AreDevToolsEnabled, s.IsZoomControlEnabled, s.IsStatusBarEnabled, s.AreHostObjectsAllowed, s.IsSwipeNavigationEnabled, s.IsPinchZoomEnabled) = (false, false, false, false, false, false, false, false);
        core.NavigationStarting += (_, e) => { if (!Own(e.Uri)) e.Cancel = true; };
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) => e.Response = Serve(core, e.Request.Uri);
        var ready = new TaskCompletionSource();
        core.WebMessageReceived += (_, e) => { if (view == _view && Own(e.Source)) OnMessage(e.WebMessageAsJson, ready); };
        core.ProcessFailed += (_, _) => { if (view == _view && _session is not null) Stop("Het scherm van de terminal is gestopt. Verbind opnieuw."); };
        core.Navigate($"https://{Site}/index.html");
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(20), stop);
        if (_size != 15) Post(new { grootte = _size });
    }

    private static bool Own(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host == Site;

    private CoreWebView2WebResourceResponse Serve(CoreWebView2 core, string url)
    {
        var name = Own(url) ? new Uri(url).AbsolutePath.TrimStart('/') : "";
        var type = name switch { "index.html" => "text/html; charset=utf-8", "xterm.css" => "text/css; charset=utf-8", "xterm.js" or "addon-fit.js" or "terminal.js" => "text/javascript; charset=utf-8", _ => "" };
        return type.Length == 0 ? core.Environment.CreateWebResourceResponse(null, 404, "Not Found", "")
            : core.Environment.CreateWebResourceResponse(new MemoryStream(File.ReadAllBytes(Path.Combine(_folder, name)), false), 200, "OK", $"Content-Type: {type}\r\n{Policy}");
    }

    private void Post(object message)
    {
        try { _view?.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(message)); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { }
    }

    private void OnMessage(string text, TaskCompletionSource ready)
    {
        using var json = JsonDocument.Parse(text);
        foreach (var part in json.RootElement.EnumerateObject())
            switch (part.Name)
            {
                case "klaar": ready.TrySetResult(); break;
                case "maat":
                    (_columns, _rows) = (Math.Clamp(part.Value[0].GetInt32(), 2, 1000), Math.Clamp(part.Value[1].GetInt32(), 1, 500));
                    _session?.Resize(_columns, _rows);
                    break;
                case "in": _session?.Send(part.Value.GetBytesFromBase64()); break;
                case "gelezen": _session?.Shown(part.Value.GetInt32()); break;
                case "kopie":
                    try { Clipboard.SetText(part.Value.GetString() ?? ""); } catch (System.Runtime.InteropServices.COMException) { } // Een ander programma houdt het klembord vast.
                    break;
                case "wilPlakken": Paste(part.Value.GetBoolean()); break;
            }
    }

    /// <param name="safe">De shell weet dat er geplakt wordt en voert regels niet meteen uit.</param>
    private void Paste(bool safe)
    {
        string text;
        try { text = Clipboard.ContainsText() ? Clipboard.GetText() : ""; } catch (System.Runtime.InteropServices.COMException) { return; }
        if (text.Length == 0 || _session is null) return;
        int lines = text.TrimEnd('\r', '\n').Split('\n').Length;
        if (!safe && (lines > 1 || text.EndsWith('\n')) && MessageBox.Show(Window.GetWindow(this)!, $"Je plakt {(lines == 1 ? "een regel" : $"{lines} regels")} met Enter erin. De server voert die meteen uit.\n\n{(text.Length > 400 ? text[..400] + "…" : text)}\n\nPlakken?", "Meteen uitvoeren?", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        Post(new { plak = text });
    }

    private void CloseView()
    {
        var view = _view;
        _view = null;
        if (view is null) return;
        Host.Children.Remove(view);
        view.Dispose();
    }
}

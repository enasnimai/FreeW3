using Microsoft.Web.WebView2.Core;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace TransparentBrowser;

// Vensters met een andere VPN. Elk is een eigen FreeW3-programma met een eigen engine, zodat niets ervan ooit langs een andere weg kan.
public partial class MainWindow
{
    internal static bool InVpnWindow => VpnChild.Start is not null;

    private VpnBook? _vpnBook;
    private VpnBook? Vpns
    {
        get
        {
            try { return _vpnBook ??= new VpnBook(HomeFolder); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { StatusText.Text = $"Your stored VPNs cannot be read: {ex.Message}"; return null; }
        }
    }

    // ---- Het hoofdvenster ----

    private sealed record VpnWindowProgram(VpnEntry Vpn, Process Program, VpnPipe Pipe, string Folder) { public Dictionary<string, StoredFile> Files { get; } = []; public Task Ended { get; set; } = Task.CompletedTask; }
    private readonly List<VpnWindowProgram> _vpnWindows = [];

    private static string VpnWindowFolders => Path.Combine(HomeFolder, VpnChild.Folders);

    /// <summary>Resten van een vorige keer, bijvoorbeeld na een crash.</summary>
    private static void SweepVpnWindows()
    {
        if (!InVpnWindow && Directory.Exists(VpnWindowFolders)) _ = Task.Run(() => { foreach (var folder in Directory.GetDirectories(VpnWindowFolders)) WipeQuietly(folder); });
    }

    private static void WipeQuietly(string folder) { try { Secrets.Wipe(folder); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } } // Anders bij de volgende start.

    private void FillVpnWindows()
    {
        VpnWindowsPanel.Children.Clear();
        if (InVpnWindow) return;
        foreach (var vpn in Vpns?.Items ?? [])
        {
            var button = new Button { Content = new TextBlock { Text = $"{(_vpnWindows.Any(w => w.Vpn.Id == vpn.Id) ? "Go to window" : "New window")}: {vpn.Name}", TextTrimming = TextTrimming.CharacterEllipsis }, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 6, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(button, $"VPN window {vpn.Name}");
            button.Click += async (_, _) => { VpnPopup.IsOpen = false; await OpenInVpnAsync(vpn.Id, ""); };
            VpnWindowsPanel.Children.Add(button);
        }
    }

    private void VpnWindows_Click(object sender, RoutedEventArgs e) { VpnPopup.IsOpen = false; ManageVpnWindows(); }

    private void ManageVpnWindows()
    {
        if (Vpns is not { } book) return;
        var window = new VpnListWindow(book, _settings, id => _vpnWindows.Any(w => w.Vpn.Id == id)) { Owner = this };
        window.ShowDialog();
        FavoritesChanged(); // Een andere naam, of een VPN die er niet meer is.
        if (window.Chosen is { } vpn) _ = OpenInVpnAsync(vpn.Id, "");
    }

    /// <summary>Opent een adres in het venster van deze VPN. Lukt dat niet, dan opent het nergens: nooit stil langs een andere weg.</summary>
    private async Task OpenInVpnAsync(string id, string url)
    {
        if (_leaving || _closing) return;
        if (VpnChild.Start is { } own)
        {
            if (own.Vpn.Id != id) await TellAsync(new("open") { Url = url, Key = id });
            else if (url.Length > 0) await OpenTabAsync(url);
            return;
        }
        if (Vpns?.Find(id) is not { } vpn)
        {
            MessageBox.Show(this, "The VPN for this page is no longer in FreeW3. The page has not been opened, so that it does not see your own address.\n\nChoose another VPN for it in Manage favorites.", "VPN window", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (_vpnWindows.FirstOrDefault(w => w.Vpn.Id == id) is { } open)
        {
            AllowSetForegroundWindow(open.Program.Id);
            await SendAsync(open, new("open") { Url = url });
            return;
        }
        if (InUse(vpn))
        {
            MessageBox.Show(this, $"Your main window uses {vpn.Name} right now. Two connections with the same key push each other out.\n\nOpen the page here, or turn the VPN of this window off first.", "VPN window", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (_vpnWindows.Count >= _settings.VpnWindowsMost)
        {
            MessageBox.Show(this, $"You already have {_vpnWindows.Count} VPN window{(_vpnWindows.Count == 1 ? "" : "s")} open. Each one has its own engine and takes memory.\n\nClose one first, or allow more in VPN windows.", "VPN window", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        Process? program = null;
        try
        {
            program = new Process { StartInfo = new(Environment.ProcessPath!) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, ArgumentList = { VpnChild.Argument } } };
            program.Start();
            var folder = Guid.NewGuid().ToString("N");
            var window = new VpnWindowProgram(vpn, program, new VpnPipe(program.StandardOutput.BaseStream, program.StandardInput.BaseStream), Path.Combine(VpnWindowFolders, folder));
            _vpnWindows.Add(window);
            window.Ended = FollowVpnWindowAsync(window);
            StatusText.Text = $"Opening a window with {vpn.Name}…";
            await SendAsync(window, new("start") { Start = new(vpn, folder, JsonSerializer.Serialize(_settings), url, _lists.ReadOwn()) });
            if (_locked) await SendAsync(window, new("lock"));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { program?.Dispose(); StatusText.Text = $"The VPN window could not be opened: {ex.Message}"; }
    }

    private bool InUse(VpnEntry vpn)
    {
        if (!_settings.VpnEnabled || _settings.VpnMode != VpnMode.WireGuard || vpn.Config.Length == 0) return false;
        try { return (WireGuardFile.IsInside(_settings.WireGuardConfig) ? WireGuardFile.Load(DataFolder) : File.ReadAllText(_settings.WireGuardConfig))?.ReplaceLineEndings().Trim() == vpn.Config.ReplaceLineEndings().Trim(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return false; }
    }

    private async Task SendAsync(VpnWindowProgram window, VpnMessage message)
    {
        try { await window.Pipe.SendAsync(message); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { } // Net gesloten; het volgen ruimt op.
    }

    /// <summary>Luistert tot het venster sluit, en wist dan alles wat het op schijf had.</summary>
    private async Task FollowVpnWindowAsync(VpnWindowProgram window)
    {
        try
        {
            while (await window.Pipe.ReadAsync() is { } message)
                switch (message.Do)
                {
                    case "file": await TakeFileAsync(window, message); break;
                    case "favorite" when FavoriteBook.CleanUrl(message.Url) is { } url:
                        if (_settings.Favorites.Any(f => f.Url == url)) break;
                        _settings.Favorites.Add(new Favorite(message.Name.Length > 0 ? message.Name : url, url, "", window.Vpn.Id)); // Opent voortaan weer met deze VPN.
                        FavoritesChanged();
                        break;
                    case "open": _ = Dispatcher.InvokeAsync(() => OpenInVpnAsync(message.Key, message.Url)); break;
                    case "lock": _ = Dispatcher.InvokeAsync(LockNow); break; // Niet hier: dan zou dit venster wachten tot het slot open is.
                }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ObjectDisposedException or InvalidOperationException) { Log.Warn(Log.Problem, $"A VPN window stopped answering: {ex.GetType().Name}"); }
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await window.Program.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException) { try { window.Program.Kill(entireProcessTree: true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { } }
        _vpnWindows.Remove(window);
        window.Program.Dispose();
        await Task.Run(() => WipeQuietly(window.Folder));
    }

    private async Task TakeFileAsync(VpnWindowProgram window, VpnMessage message)
    {
        await using var body = window.Pipe.Body(message.Size);
        string problem = "";
        try
        {
            if (window.Files.TryGetValue(message.Key, out var known) && Files.Files.Contains(known)) await Files.ReplaceAsync(known, body);
            else window.Files[message.Key] = await Files.AddAsync(body, message.Name, message.From);
            StatusText.Text = $"Saved in FreeW3, from the window with {window.Vpn.Name}: {message.Name}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { problem = ex.Message; }
        await body.SkipAsync(); // Mislukte het opslaan halverwege, dan staat de rest nog in de lijn.
        await SendAsync(window, new(problem.Length == 0 ? "kept" : "failed") { Key = message.Key, Name = message.Name, From = problem });
    }

    private void TellVpnWindows(string what) { foreach (var window in _vpnWindows.ToList()) _ = SendAsync(window, new(what)); }

    private bool MayCloseVpnWindows() => _vpnWindows.Count == 0 || MessageBox.Show(this,
        $"{(_vpnWindows.Count == 1 ? $"The window with {_vpnWindows[0].Vpn.Name} closes" : $"{_vpnWindows.Count} VPN windows close")} too. Pages and running downloads there are lost; finished downloads are kept.\n\nClose FreeW3?",
        "Close FreeW3", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) == MessageBoxResult.Yes;

    /// <summary>Wacht tot ze hun laatste bestanden afgegeven hebben en weg zijn.</summary>
    private async Task CloseVpnWindowsAsync()
    {
        var all = _vpnWindows.ToList();
        if (all.Count == 0) return;
        StatusText.Text = "Closing the VPN windows…";
        TellVpnWindows("close");
        if (await Task.WhenAny(Task.WhenAll(all.Select(w => w.Ended)), Task.Delay(TimeSpan.FromMinutes(2))) is { } first && all.All(w => w.Ended.IsCompleted)) return;
        foreach (var window in all.Where(w => !w.Ended.IsCompleted)) try { window.Program.Kill(entireProcessTree: true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        await Task.WhenAny(Task.WhenAll(all.Select(w => w.Ended)), Task.Delay(TimeSpan.FromSeconds(10)));
    }

    private void OfferVpnWindows(CoreWebView2 core, CoreWebView2ContextMenuRequestedEventArgs args)
    {
        var target = args.ContextMenuTarget;
        if (InVpnWindow || !target.HasLinkUri || target.IsEditable || !IsWebUri(target.LinkUri) || StartPage.Is(target.LinkUri) || Vpns?.Items is not { Count: > 0 } all) return;
        var url = target.LinkUri;
        var menu = core.Environment.CreateContextMenuItem("Open link in VPN window", null, CoreWebView2ContextMenuItemKind.Submenu);
        foreach (var vpn in all)
        {
            var item = core.Environment.CreateContextMenuItem(vpn.Name.Replace("&", "&&"), null, CoreWebView2ContextMenuItemKind.Command);
            item.CustomItemSelected += (_, _) => Dispatcher.InvokeAsync(() => OpenInVpnAsync(vpn.Id, url));
            menu.Children.Add(item);
        }
        args.MenuItems.Add(menu);
    }

    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);

    // ---- In een VPN-venster zelf ----

    /// <summary>Dit hoort bij het hoofdvenster: daar staan de sleutels, de instellingen en wat bewaard blijft.</summary>
    private bool OnlyMain(string what)
    {
        if (!InVpnWindow) return false;
        StatusText.Text = $"{what}: use your main FreeW3 window for this. Nothing stays behind in a VPN window.";
        return true;
    }

    private static Task TellAsync(VpnMessage message, Stream? body = null) => VpnChild.Pipe!.SendAsync(message, body);

    /// <summary>Het uiterlijk van een VPN-venster, en de lijn naar het hoofdvenster.</summary>
    public void StartAsVpnWindow()
    {
        var start = VpnChild.Start!;
        Title = $"{start.Vpn.Name} — VPN window — FreeW3";
        VpnBandText.Text = $"VPN window: {start.Vpn.Name}. It has its own cookies. When you close it, everything here is erased; downloads are kept in your main window.";
        VpnBand.Visibility = Visibility.Visible;
        foreach (var button in new UIElement[] { KeyButton, PrivacyButton, EngineButton }) button.Visibility = Visibility.Collapsed;
        Files.Written += file => Dispatcher.Invoke(() => { _ = PassOnAsync(file); }); // Meteen geteld: sluiten wacht erop.
        if (start.Url.Length > 0 && OpenRequest.Address(start.Url) is { } url) OpenFirst(url);
        ListenToMainAsync();
    }

    private async void ListenToMainAsync()
    {
        Action? show = null;
        try
        {
            while (await VpnChild.Pipe!.ReadAsync() is { } message)
                switch (message.Do)
                {
                    case "open": Receive(message.Url); break;
                    case "lock" when show is null: show = HideAll(); break;
                    case "unlock" when show is not null: show(); show = null; await OpenWaitingAsync(); break;
                    case "kept": Passed(message.Key, ""); break;
                    case "failed": Passed(message.Key, $"{message.Name} could not be kept in your main window: {message.From} Export it from Files before you close this window."); break;
                    case "close": await PassedOnAsync(TimeSpan.FromMinutes(1)); LeaveNow(); return;
                }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ObjectDisposedException) { }
        LeaveNow(); // Het hoofdvenster is weg, ook na een crash.
    }

    private void LeaveNow()
    {
        if (_left) return;
        (_leaving, _left) = (true, true);
        foreach (var tab in AllTabs) tab.Shut();
        // Een open vraag houdt het sluiten tegen.
        foreach (var window in Application.Current.Windows.Cast<Window>().Where(w => w != this).ToList()) try { window.Close(); } catch (InvalidOperationException) { }
        Dispatcher.InvokeAsync(Close);
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<StoredFile, string> _passKeys = [];
    private readonly Dictionary<string, int> _passing = [];
    private readonly HashSet<string> _notPassed = [];

    /// <summary>Geeft een bewaard bestand door aan het hoofdvenster, want hier verdwijnt het bij het sluiten.</summary>
    private async Task PassOnAsync(StoredFile file)
    {
        var key = _passKeys.GetValue(file, _ => Guid.NewGuid().ToString("N"));
        _passing[key] = _passing.GetValueOrDefault(key) + 1;
        try
        {
            await using var data = Files.Open(file);
            await TellAsync(new("file") { Key = key, Name = file.Name, From = file.From, Size = data.Length }, data);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or ObjectDisposedException)
        {
            Passed(key, $"{file.Name} could not be passed on to your main window: {ex.Message} Export it from Files before you close this window.");
        }
    }

    private void Passed(string key, string problem)
    {
        if (!_passing.TryGetValue(key, out int left)) return;
        if (left > 1) _passing[key] = left - 1; else _passing.Remove(key);
        if (problem.Length == 0) { _notPassed.Remove(key); return; }
        _notPassed.Add(key);
        StatusText.Text = problem;
    }

    private async Task PassedOnAsync(TimeSpan most)
    {
        for (var end = DateTime.UtcNow + most; _passing.Count > 0 && DateTime.UtcNow < end;) await Task.Delay(100);
    }

    private bool MayLoseFiles() => _notPassed.Count == 0 || MessageBox.Show(this, $"{(_notPassed.Count == 1 ? "1 file" : $"{_notPassed.Count} files")} could not be kept in your main window. Closing this window erases them.\n\nClose anyway?",
        "VPN window", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
}

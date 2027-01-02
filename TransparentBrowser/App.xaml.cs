using System.IO;
using System.Security.Cryptography;
using System.Windows;

namespace TransparentBrowser;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is not [OpenRequest.Argument, ..] && (NetworkHelper.RunFromArguments(e.Args) ?? Eraser.RunFromArguments(e.Args) ?? Updater.RunFromArguments(e.Args) ?? VlcChild.RunFromArguments(e.Args)) is { } exitCode)
        {
            Environment.Exit(exitCode);
            return;
        }
        bool asVpnWindow = e.Args is [VpnChild.Argument];
        if (asVpnWindow && !VpnChild.Begin(Console.OpenStandardInput(), Console.OpenStandardOutput())) { Environment.Exit(1); return; }
        var url = asVpnWindow ? null : OpenRequest.Parse(e.Args);
        // Een VPN-venster hoort bij een FreeW3 dat al open is; links van andere programma's gaan naar het hoofdvenster.
        if ((asVpnWindow ? SingleInstance.None : SingleInstance.Claim(url)) is not { } instance)
        {
            Environment.Exit(0);
            return;
        }
        var stumble = new Stumble();
        bool strict = Environment.GetEnvironmentVariable("FREEW3_STOP_ON_ERROR") == "1"; // De tests willen elke fout zien.
        DispatcherUnhandledException += (_, args) =>
        {
            // Zonder venster is er niets om te redden: dan bleef er een onzichtbaar programma achter.
            args.Handled = !strict && MainWindow is MainWindow { IsLoaded: true } && stumble.MayGoOn(args.Exception, DateTime.UtcNow);
            Log.Error(args.Handled ? Log.Problem : Log.Crashed, $"{(args.Handled ? "Something went wrong. FreeW3 went on." : "FreeW3 has crashed.")}\n{args.Exception}");
            if (args.Handled) (MainWindow as MainWindow)?.Stumbled();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => { if (args.ExceptionObject is Exception ex && !Dispatcher.CheckAccess()) Log.Error(Log.Crashed, $"FreeW3 has crashed.\n{ex}"); };
        ListSort.Start();
        // Geen enkel venster hoger of breder dan het scherm.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is Window any) { Theme.Paint(any); (Current.MainWindow as MainWindow)?.HideLate(any); }
            if (sender is not Window { WindowState: WindowState.Normal } window || window is MainWindow) return;
            var area = SystemParameters.WorkArea;
            if (window.ActualHeight > area.Height) { window.SizeToContent = SizeToContent.Manual; window.Height = area.Height; window.Top = area.Top; }
        }));
        if (asVpnWindow) { StartVpnWindow(); return; }
        Secrets.WindowsProtect = data => ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
        Secrets.WindowsUnprotect = data => ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
        Start(instance, url);
    }

    private void StartVpnWindow()
    {
        MainWindow main = new();
        MainWindow = main;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        main.Show();
        main.Activate();
    }

    private async void Start(SingleInstance instance, string? url)
    {
        MainWindow? main = null;
        var early = new List<string>();
        instance.Listen(text =>
        {
            if (main is not null) return main.Receive(text);
            if (OpenRequest.Address(text) is { } asked) early.Add(asked); // Nog op slot: na het openen.
            Current.Windows.Cast<Window>().FirstOrDefault()?.Activate();
            return true;
        });
        ShutdownMode = ShutdownMode.OnExplicitShutdown; // Het slotscherm is niet het hoofdvenster.
        bool wantsSwitch = false;
        if (Vault.Exists(TransparentBrowser.MainWindow.VaultFile))
        {
            Theme.Apply(BrowserSettings.Themes[0]);
            LockWindow screen;
            try { screen = new LockWindow(TransparentBrowser.MainWindow.VaultFile, running: false); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException or InvalidOperationException)
            {
                MessageBox.Show($"FreeW3 could not read its lock: {ex.Message}\n\nNothing was erased. Close other programs that may be using it, or restart the PC, and try again.", "FreeW3", MessageBoxButton.OK, MessageBoxImage.Error);
                instance.Dispose(); Environment.Exit(1); return;
            }
            screen.ShowDialog();
            if (screen.Result is not { } vault) { instance.Dispose(); Environment.Exit(0); return; }
            Secrets.Vault = vault;
            wantsSwitch = screen.WantsSwitch;
            if (!await OpenVaultAsync(vault, screen.ByCode)) { instance.Dispose(); Environment.Exit(1); return; }
        }
        ApplyRestored();
        main = new MainWindow(); // Leest de instellingen en zet het uiterlijk.
        MainWindow = main;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        if (url is not null) main.OpenFirst(url);
        foreach (var asked in early) main.OpenFirst(asked);
        main.Closed += (_, _) =>
        {
            instance.Dispose();
            if (StartAgain) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false })?.Dispose();
        };
        main.Show();
        if (wantsSwitch) main.AskNewLock();
    }

    /// <summary>Na het sluiten meteen opnieuw starten.</summary>
    public static bool StartAgain { get; set; }

    /// <summary>Een teruggezette back-up ligt klaar; die gaat voor op wat er stond.</summary>
    private static void ApplyRestored()
    {
        try { Backup.Apply(TransparentBrowser.MainWindow.DataFolder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            MessageBox.Show($"The backup could not be fully restored: {ex.Message}\n\nRestore it again via Settings, Backup.", "FreeW3", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Na het openen: zo nodig een nieuwe sleutel, alles opnieuw versleutelen, en het profiel terugzetten.</summary>
    private static async Task<bool> OpenVaultAsync(Vault vault, bool byCode)
    {
        var folder = TransparentBrowser.MainWindow.DataFolder;
        if (byCode) new SlotWindow(TransparentBrowser.MainWindow.VaultFile, vault, must: true).ShowDialog();
        var text = new System.Windows.Controls.TextBlock { Text = "Opening FreeW3…", FontSize = 16, Margin = new Thickness(30), TextWrapping = TextWrapping.Wrap };
        var wait = new Window { Title = "FreeW3", Content = text, Width = 420, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        wait.Show();
        try
        {
            await Task.Run(() => Secrets.UnsealAsync(folder));
            if (!vault.HasOlder) return true;
            // Nieuwe sleutel, of een vorige keer afgebroken. De oude blijft bruikbaar tot alles om is.
            await new FileStore(folder).ReencryptAsync((done, all) => text.Text = $"Re-encrypting everything with your new key: file {done + 1} of {all}…");
            await Task.Run(() => Secrets.Convert(folder));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            // Verder met wat er is, zou de goede gegevens kunnen overschrijven.
            MessageBox.Show($"FreeW3 could not open your data: {ex.Message}\n\nNothing was erased. Restart the PC and try again.", "FreeW3", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        finally { wait.Close(); }
    }
}

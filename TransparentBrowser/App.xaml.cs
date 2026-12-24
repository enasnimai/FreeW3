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
        var url = OpenRequest.Parse(e.Args);
        if (SingleInstance.Claim(url) is not { } instance)
        {
            Environment.Exit(0);
            return;
        }
        DispatcherUnhandledException += (_, args) => Log.Error(Log.Crashed, $"FreeW3 is vastgelopen.\n{args.Exception}");
        AppDomain.CurrentDomain.UnhandledException += (_, args) => { if (args.ExceptionObject is Exception ex && !Dispatcher.CheckAccess()) Log.Error(Log.Crashed, $"FreeW3 is vastgelopen.\n{ex}"); };
        // Geen enkel venster hoger of breder dan het scherm.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is Window any) Theme.Paint(any);
            if (sender is not Window { WindowState: WindowState.Normal } window || window is MainWindow) return;
            var area = SystemParameters.WorkArea;
            if (window.ActualHeight > area.Height) { window.SizeToContent = SizeToContent.Manual; window.Height = area.Height; window.Top = area.Top; }
        }));
        Secrets.WindowsProtect = data => ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
        Secrets.WindowsUnprotect = data => ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
        Start(instance, url);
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
            var screen = new LockWindow(TransparentBrowser.MainWindow.VaultFile, running: false);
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
            MessageBox.Show($"De back-up kon niet helemaal teruggezet worden: {ex.Message}\n\nZet hem opnieuw terug via Instellingen, Back-up.", "FreeW3", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Na het openen: zo nodig een nieuwe sleutel, alles opnieuw versleutelen, en het profiel terugzetten.</summary>
    private static async Task<bool> OpenVaultAsync(Vault vault, bool byCode)
    {
        var folder = TransparentBrowser.MainWindow.DataFolder;
        if (byCode) new SlotWindow(TransparentBrowser.MainWindow.VaultFile, vault, must: true).ShowDialog();
        var text = new System.Windows.Controls.TextBlock { Text = "FreeW3 openen…", FontSize = 16, Margin = new Thickness(30), TextWrapping = TextWrapping.Wrap };
        var wait = new Window { Title = "FreeW3", Content = text, Width = 420, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        wait.Show();
        try
        {
            await Task.Run(() => Secrets.UnsealAsync(folder));
            if (!vault.HasOlder) return true;
            // Nieuwe sleutel, of een vorige keer afgebroken. De oude blijft bruikbaar tot alles om is.
            await new FileStore(folder).ReencryptAsync((done, all) => text.Text = $"Alles opnieuw versleutelen met je nieuwe sleutel: bestand {done + 1} van {all}…");
            await Task.Run(() => Secrets.Convert(folder));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            // Verder met wat er is, zou de goede gegevens kunnen overschrijven.
            MessageBox.Show($"FreeW3 kon je gegevens niet openen: {ex.Message}\n\nEr is niets gewist. Start de pc opnieuw en probeer het nog eens.", "FreeW3", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        finally { wait.Close(); }
    }
}

using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace TransparentBrowser;

/// <param name="Copy">Maakt een kopie buiten de container; Windows en de afzondering kunnen niet in de container kijken.</param>
public sealed record CheckTools(FileStore Store, StoredFile File, Isolation Isolation, string Data, Func<Task<string>> Copy, Action<string> OpenSite, Func<Task> Export);

public partial class CheckPage : UserControl
{
    private readonly CheckTools _tools;
    private readonly CancellationTokenSource _closed = new();
    private readonly System.Windows.Threading.DispatcherTimer _watch = new() { Interval = TimeSpan.FromSeconds(3) };
    private string? _copy;
    private string _sum = "";
    private bool _running, _handling;
    private Task _inspecting = Task.CompletedTask, _working = Task.CompletedTask;

    public StoredFile File => _tools.File;
    /// <summary>Ook terwijl hij nog aan het starten of stoppen is.</summary>
    public bool Running => _running || _handling;

    public CheckPage(CheckTools tools)
    {
        InitializeComponent();
        _tools = tools;
        TitleText.Text = tools.File.Name;
        WindowsSandboxButton.Visibility = System.IO.File.Exists(WindowsSandbox) ? Visibility.Visible : Visibility.Collapsed;
        LookupButton.IsEnabled = IsolateButton.IsEnabled = WindowsSandboxButton.IsEnabled = false;
        _watch.Tick += async (_, _) => await WatchAsync();
        IsVisibleChanged += (_, _) => { if (IsVisible) ShowIsolation(); };
        Loaded += Begin;
    }

    private static string WindowsSandbox => Path.Combine(Environment.SystemDirectory, "WindowsSandbox.exe");
    private static bool Known(Exception ex) => ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or Win32Exception or CryptographicException or OperationCanceledException or TimeoutException;

    private static void Show(Panel panel, Fact fact)
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        // Niet alleen kleur: een uitroepteken is ook te horen en zonder kleur te zien.
        text.Inlines.Add(new System.Windows.Documents.Run($"{(fact.Warn ? "! " : "")}{fact.Name}: ") { FontWeight = FontWeights.SemiBold });
        text.Inlines.Add(fact.Text);
        AutomationProperties.SetName(text, $"{(fact.Warn ? "! " : "")}{fact.Name}: {fact.Text}");
        panel.Children.Add(text);
    }

    private void Begin(object sender, RoutedEventArgs e) { Loaded -= Begin; _inspecting = InspectAsync(); }

    private async Task InspectAsync()
    {
        VerdictText.Text = "Looking inside…";
        try
        {
            var virus = await VirusCheck.MemoryAsync(() => _tools.Store.Open(File), File.Size, File.Name);
            if (virus == VirusResult.Found) { Infected(""); return; }
            using (var data = _tools.Store.Open(File)) _sum = Convert.ToHexString(await SHA256.HashDataAsync(data, _closed.Token)).ToLowerInvariant();
            LookupButton.IsEnabled = true;
            var path = _copy = await _tools.Copy();
            _closed.Token.ThrowIfCancellationRequested();
            var name = "";
            if (virus == VirusResult.Unknown) (virus, name) = await VirusCheck.FileAsync(path, _closed.Token);
            if (virus == VirusResult.Found) { Infected(name); return; }
            var signer = await Task.Run(() => EngineUpdater.SignerOf(path));
            var facts = await Task.Run(() => ProgramFacts.Read(path));
            if (_closed.IsCancellationRequested) return;
            Show(FactList, new("Signed by", signer ?? "Nobody, or the signature is not valid. Check the address you downloaded it from", signer is null));
            Show(FactList, new("Virus scanner", virus == VirusResult.Clean ? "The virus scanner of this PC finds nothing" : "The virus scanner of this PC gave no answer", virus != VirusResult.Clean));
            foreach (var fact in facts) Show(FactList, fact);
            Show(FactList, new("SHA-256", _sum));
            VerdictText.Text = signer is null || virus != VirusResult.Clean ? "Be careful: FreeW3 cannot confirm who made this, or could not check it fully." : $"Nothing suspicious seen from the outside, and it really comes from {signer}. That is no guarantee.";
            WindowsSandboxButton.IsEnabled = true;
            ShowIsolation();
        }
        catch (Exception ex) when (Known(ex)) { VerdictText.Text = (uint)ex.HResult is 0x800700E1 or 0x800700E2 ? "Windows blocked this file: the virus scanner says it is infected. Remove it." : $"Could not look inside: {ex.Message}"; }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or ArgumentException or OverflowException) { VerdictText.Text = "This file is built in a way that FreeW3 cannot read. Do not trust it without another check."; }
    }

    private void Infected(string name)
    {
        VerdictText.Text = $"The virus scanner of this PC says this is infected{(name.Length > 0 ? $" ({name})" : "")}. Remove it, and do not run it.";
        CheckExportButton.IsEnabled = false;
        PutAway();
    }

    private void ShowIsolation()
    {
        IsolateButton.IsEnabled = _copy is not null && !_running && !_handling;
        // FreeW3 installeert niets op Windows: uitproberen kan alleen met wat er al is.
        bool box = _tools.Isolation.Program is not null || Running;
        IsolationHead.Visibility = IsolationText.Visibility = box || WindowsSandboxButton.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        IsolationText.Text = box
            ? "The program really runs, but everything it writes goes into a separate folder that FreeW3 throws away afterwards. It cannot reach your documents, FreeW3 or your other browsers. Some malware notices this and behaves well, and an unknown hole could let it out: never try something you already know is infected."
            : "Your Windows has Windows Sandbox: a separate Windows without internet that disappears when you close it. FreeW3 makes no report of what the program did. An unknown hole could let malware out: never try something you already know is infected.";
        IsolateButton.Visibility = InternetBox.Visibility = box && !_running ? Visibility.Visible : Visibility.Collapsed;
        FinishButton.Visibility = _running ? Visibility.Visible : Visibility.Collapsed;
        FinishButton.IsEnabled = !_handling;
    }

    private void Lookup_Click(object sender, RoutedEventArgs e) => _tools.OpenSite($"https://www.virustotal.com/gui/file/{_sum}");
    private async void Export_Click(object sender, RoutedEventArgs e) => await _tools.Export();

    private void Isolate_Click(object sender, RoutedEventArgs e)
    {
        if (_copy is { } path && !Running) _working = IsolateAsync(path);
    }

    private async Task IsolateAsync(string path)
    {
        _handling = true;
        ReportList.Children.Clear();
        RunText.Text = "Preparing the isolation…";
        ShowIsolation();
        try
        {
            await _tools.Isolation.RunAsync(this, path, _tools.Data, InternetBox.IsChecked == true, _closed.Token);
            _running = true;
            RunText.Text = $"It is running in isolation{(InternetBox.IsChecked == true ? "" : ", without internet")}. Its windows have a bright border. Go through the installation, then click Stop and show what it did.";
            if (!_closed.IsCancellationRequested) _watch.Start();
        }
        catch (Exception ex) when (Known(ex))
        {
            RunText.Text = $"Could not run it: {ex.Message}";
            try { await _tools.Isolation.LeaveAsync(this); } catch (Exception again) when (Known(again)) { } // Misschien was het toch al gestart.
        }
        finally { _handling = false; ShowIsolation(); }
    }

    private async Task WatchAsync()
    {
        if (!_running || _handling) return;
        try { if (await _tools.Isolation.RunningAsync() == 0 && _running && !_handling) RunText.Text = "The program has stopped by itself. Click Stop and show what it did."; }
        catch (Exception ex) when (Known(ex)) { }
    }

    private void Finish_Click(object sender, RoutedEventArgs e) { if (_running && !_handling) _working = FinishAsync(); }

    private async Task FinishAsync()
    {
        _handling = true;
        _watch.Stop();
        RunText.Text = "Stopping it and looking at what it did…";
        ShowIsolation();
        try
        {
            var facts = await _tools.Isolation.FinishAsync(this);
            int warnings = facts.Count(f => f.Warn);
            RunText.Text = warnings == 0 ? "Nothing suspicious seen. That is no guarantee: a program can behave differently in isolation. What it wrote has been thrown away."
                : $"{warnings} {(warnings == 1 ? "thing" : "things")} to think about. Many honest programs do this too; ask yourself whether this one needs it. What it wrote has been thrown away.";
            foreach (var fact in facts) Show(ReportList, fact);
        }
        catch (Exception ex) when (Known(ex)) { RunText.Text = $"Could not finish: {ex.Message}"; }
        finally { _running = _handling = false; ShowIsolation(); }
    }

    private void WindowsSandbox_Click(object sender, RoutedEventArgs e)
    {
        if (_copy is not { } path) return;
        try
        {
            // Alleen lezen, zonder netwerk en zonder klembord: er kan niets uit terugkomen.
            var folder = Path.GetDirectoryName(path)!;
            var file = Path.Combine(folder, "FreeW3.wsb");
            System.IO.File.WriteAllText(file, $"<Configuration><Networking>Disable</Networking><ClipboardRedirection>Disable</ClipboardRedirection><AudioInput>Disable</AudioInput><VideoInput>Disable</VideoInput><PrinterRedirection>Disable</PrinterRedirection><ProtectedClient>Enable</ProtectedClient><MappedFolders><MappedFolder><HostFolder>{System.Security.SecurityElement.Escape(folder)}</HostFolder><SandboxFolder>C:\\Check</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder></MappedFolders><LogonCommand><Command>explorer.exe C:\\Check</Command></LogonCommand></Configuration>");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(WindowsSandbox) { UseShellExecute = false, ArgumentList = { file } })?.Dispose();
            RunText.Text = "Windows Sandbox is starting. The program is in the folder that opens there. Close Windows Sandbox and everything is gone.";
        }
        catch (Exception ex) when (Known(ex)) { RunText.Text = $"Could not start Windows Sandbox: {ex.Message}"; }
    }

    private void PutAway()
    {
        if (_copy is not { } path) return;
        _copy = null;
        try { Directory.Delete(Path.GetDirectoryName(path)!, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // Bij de volgende start nog eens.
    }

    /// <summary>Het tabblad gaat dicht: ook de afzondering stopt en verdwijnt.</summary>
    public async Task CloseAsync()
    {
        _closed.Cancel();
        _watch.Stop();
        // Wat nog bezig was, eerst laten aflopen: anders start het programma of komt de kopie er pas na het opruimen.
        await Task.WhenAll(_working, _inspecting);
        _watch.Stop();
        try { _running = false; await _tools.Isolation.LeaveAsync(this); }
        catch (Exception ex) when (Known(ex)) { }
        PutAway();
    }
}

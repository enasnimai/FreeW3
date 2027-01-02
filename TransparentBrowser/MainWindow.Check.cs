using System.IO;

namespace TransparentBrowser;

// Programma's nakijken voor je ze vertrouwt. FreeW3 start ze nooit gewoon; alleen in een afzondering, als jij erom vraagt.
public partial class MainWindow
{
    private Isolation? _isolation;
    private Isolation Isolated => _isolation ??= new Isolation(DataFolder);
    private const string CheckPrefix = "FreeW3-check-";

    private static bool Checkable(string name) => Path.GetExtension(name).ToLowerInvariant() is ".exe" or ".msi";

    private async Task CheckProgramAsync(StoredFile file)
    {
        if (OnlyMain("Try a program")) return;
        if (AllTabs.FirstOrDefault(t => t.Inner is CheckPage p && p.File == file) is { } open) { await ShowTabAsync(open); return; }
        // Eén afzondering, dus ook één programma tegelijk.
        if (AllTabs.FirstOrDefault(t => t.Inner is CheckPage { Running: true }) is { } busy) { await ShowTabAsync(busy); StatusText.Text = "Finish this check first."; return; }
        await OpenInnerAsync(new CheckPage(new(Files, file, Isolated, DataFolder, () => CopyForCheckAsync(file), url => _ = OpenTabAsync(url), () => ExportAsync([file]))), $"Check {file.Name}");
        StatusText.Text = $"{file.Name} was not started.";
    }

    /// <summary>In de tijdelijke map van Windows: bij de map van FreeW3 mag het programma in de afzondering net niet.</summary>
    private async Task<string> CopyForCheckAsync(StoredFile file)
    {
        var folder = Path.Combine(Path.GetTempPath(), CheckPrefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, file.Name);
        await Files.ExportAsync(file, path);
        return path;
    }

    private static void EmptyCheckFolders()
    {
        try { foreach (var folder in Directory.GetDirectories(Path.GetTempPath(), CheckPrefix + "*")) Directory.Delete(folder, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // Een tabblad dat net dicht ging, kan nog aan het opruimen zijn.
    private readonly List<Task> _closingChecks = [];
    private bool Checking => _closingChecks.Any(t => !t.IsCompleted) || AllTabs.Any(t => t.Inner is CheckPage { Running: true });

    private Task CloseChecksAsync()
    {
        var all = _closingChecks.Concat(AllTabs.Select(t => t.Inner).OfType<CheckPage>().Select(p => p.CloseAsync())).ToList();
        return Task.WhenAny(Task.WhenAll(all), Task.Delay(TimeSpan.FromSeconds(90)));
    }

    /// <summary>FreeW3 stopte de vorige keer onverwacht: wat toen in afzondering draaide, mag niet blijven.</summary>
    private async Task SweepIsolationAsync()
    {
        try { await Isolated.SweepAsync(); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException or System.ComponentModel.Win32Exception) { Log.Warn(Log.Problem, $"The isolation could not be emptied: {ex.Message}"); }
    }

    /// <summary>Na een download: vraagt de virusscanner van de pc om mee te kijken, zonder het bestand leesbaar op schijf te zetten.</summary>
    private async Task ScanDownloadAsync(StoredFile file)
    {
        if (file.Size > 64L << 20 || FileKinds.Of(file.Name) is FileKind.Media or FileKind.Image) return;
        if (await VirusCheck.MemoryAsync(() => Files.Open(file), file.Size, file.Name) != VirusResult.Found) return;
        StatusText.Text = $"Warning: the virus scanner of this PC says {file.Name} is infected.";
        ShowDownloadMessage($"The virus scanner of this PC says {file.Name} is infected. It is locked away in FreeW3 and cannot do anything there. Remove it in Files.", null);
        Log.Warn(Log.Problem, "The virus scanner reported a downloaded file.");
    }
}

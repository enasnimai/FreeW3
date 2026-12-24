using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

public sealed class VlcSuite(string root) : Component(root)
{
    private const string Site = "https://get.videolan.org/vlc/last/win64/";
    public override string Name => "VLC";
    public override string Text => "Speelt video en muziek die de browser niet kent, zoals avi, wmv en de meeste mkv, in een tabblad.";
    public override string Size => "ongeveer 60 MB downloaden, 200 MB op schijf";
    public override string Publisher => "VideoLAN";
    public override string? Program => File.Exists(Path.Combine(Folder, "libvlc.dll")) ? Folder : null;

    public static string? Newest(string page) => Regex.Matches(page, @"href=""vlc-(\d+(?:\.\d+)+)-win64\.zip""").Select(m => m.Groups[1].Value).MaxBy(v => new Version(v));

    protected override async Task<(string Version, string Url, string Sha256)> LatestAsync(HttpClient http, CancellationToken stop)
    {
        var version = Newest(await TextAsync(http, Site, stop)) ?? throw new InvalidDataException("VideoLAN gaf geen versie door.");
        var url = $"{Site}vlc-{version}-win64.zip";
        var sum = Regex.Match(await TextAsync(http, url + ".sha256", stop), @"\b[0-9a-fA-F]{64}\b");
        return sum.Success ? (version, url, sum.Value) : throw new InvalidDataException("De controlesom van VLC ontbreekt.");
    }

    protected override Task CheckAsync(string package) => Task.CompletedTask; // Een zip kan niet ondertekend zijn; de programma's erin wel, zie hieronder.

    protected override async Task UnpackAsync(string package, string folder, CancellationToken stop)
    {
        var raw = Path.Combine(folder, "uit");
        await Task.Run(() => ZipFile.ExtractToDirectory(package, raw), stop); // .NET weigert namen die buiten de map wijzen.
        var library = Directory.EnumerateFiles(raw, "libvlc.dll", SearchOption.AllDirectories).FirstOrDefault() ?? throw new InvalidDataException("VLC kon niet uitgepakt worden.");
        var home = Path.GetDirectoryName(library)!;
        if (EngineUpdater.SignerOf(Path.Combine(home, "vlc.exe")) != Publisher) throw new InvalidDataException($"VLC heeft geen geldige handtekening van {Publisher}.");
        foreach (var name in (string[])["libvlc.dll", "libvlccore.dll", "COPYING.txt"]) if (File.Exists(Path.Combine(home, name))) File.Move(Path.Combine(home, name), Path.Combine(folder, name));
        Directory.Move(Path.Combine(home, "plugins"), Path.Combine(folder, "plugins"));
        Directory.Delete(raw, true);
    }
}

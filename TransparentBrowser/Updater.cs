using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TransparentBrowser;

/// <summary>Waar nieuwe versies staan, en de publieke sleutel waarmee ze ondertekend moeten zijn. Zit vast in het programma.</summary>
public sealed record UpdateSource([property: JsonPropertyName("latest")] string Latest, [property: JsonPropertyName("files")] string Files, [property: JsonPropertyName("key")] string Key)
{
    public bool Ready => Key.Length > 0;

    public static UpdateSource Built { get; } = Read();

    private static UpdateSource Read()
    {
        using var stream = typeof(UpdateSource).Assembly.GetManifestResourceStream("update.json");
        return stream is null ? new("", "", "") : JsonSerializer.Deserialize<UpdateSource>(stream) ?? new("", "", "");
    }
}

/// <summary>De ondertekende beschrijving van een versie.</summary>
public sealed record UpdateOffer([property: JsonPropertyName("version")] string Version, [property: JsonPropertyName("file")] string File, [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("sha256")] string Sha256, [property: JsonPropertyName("notes")] string Notes);

/// <summary>
/// Nieuwe versies van FreeW3 zelf. GitHub levert ze, maar alleen de handtekening telt: wie daar iets verwisselt, krijgt het niet geïnstalleerd.
/// Een oudere versie wordt altijd geweigerd, ook met een goede handtekening.
/// </summary>
public static class Updater
{
    public const string Argument = "--install-update";
    public const string ManifestName = "FreeW3-update.json", SignatureName = "FreeW3-update.sig";
    private const long MostSize = 600L << 20;

    public static Version Current { get; } = Trim(typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0, 0));
    private static Version Trim(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    /// <returns>De versie, of null als ze niet nieuwer is dan wat je hebt.</returns>
    /// <exception cref="InvalidDataException">De handtekening of de inhoud klopt niet.</exception>
    public static UpdateOffer? Read(byte[] manifest, string signature, string key, Version current)
    {
        using var ecdsa = ECDsa.Create();
        bool valid;
        try
        {
            ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key), out _);
            valid = ecdsa.VerifyData(manifest, Convert.FromBase64String(signature.Trim()), HashAlgorithmName.SHA256);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException) { valid = false; }
        if (!valid) throw new InvalidDataException("The signature of the new version is not valid. Nothing is installed.");
        UpdateOffer? offer;
        try { offer = JsonSerializer.Deserialize<UpdateOffer>(manifest); } catch (JsonException) { offer = null; }
        if (offer is null || !Version.TryParse(offer.Version, out var version) || offer.File != $"FreeW3-{version.ToString(3)}-x64.msi" || offer.Size is <= 0 or > MostSize || offer.Sha256 is not { Length: 64 })
            throw new InvalidDataException("The description of the new version is not valid.");
        return Trim(version) > current ? offer : null;
    }

    public static async Task<UpdateOffer?> CheckAsync(HttpClient http, UpdateSource source, CancellationToken stop = default)
    {
        var (manifest, signature) = await FetchAsync(http, source, stop);
        return manifest is null ? null : Read(manifest, signature, source.Key, Current);
    }

    private static async Task<(byte[]? Manifest, string Signature)> FetchAsync(HttpClient http, UpdateSource source, CancellationToken stop)
    {
        using var answer = await http.GetAsync(source.Latest + ManifestName, stop);
        if (answer.StatusCode == System.Net.HttpStatusCode.NotFound) return (null, ""); // Er is nog geen versie uitgegeven.
        answer.EnsureSuccessStatusCode();
        var manifest = await answer.Content.ReadAsByteArrayAsync(stop);
        return (manifest, await http.GetStringAsync(source.Latest + SignatureName, stop));
    }

    /// <summary>Haalt de installatie op en kijkt ze na.</summary>
    /// <returns>De map met de installatie, de beschrijving en de handtekening.</returns>
    public static async Task<string> DownloadAsync(HttpClient http, UpdateSource source, UpdateOffer offer, string folder, IProgress<double>? progress, CancellationToken stop)
    {
        var target = Path.Combine(folder, "freew3");
        Secrets.Wipe(target);
        Directory.CreateDirectory(target);
        try
        {
            var (manifest, signature) = await FetchAsync(http, source, stop);
            if (manifest is null || Read(manifest, signature, source.Key, Current) is not { } now || now != offer) throw new InvalidDataException("The new version has changed in the meantime. Try again.");
            await File.WriteAllBytesAsync(Path.Combine(target, ManifestName), manifest, stop);
            await File.WriteAllTextAsync(Path.Combine(target, SignatureName), signature, stop);
            using (var answer = await http.GetAsync(source.Files.Replace("{version}", offer.Version) + offer.File, HttpCompletionOption.ResponseHeadersRead, stop))
            {
                answer.EnsureSuccessStatusCode();
                await using var from = await answer.Content.ReadAsStreamAsync(stop);
                await using var to = File.Create(Path.Combine(target, offer.File));
                var buffer = new byte[1 << 17];
                long done = 0;
                for (int n; (n = await from.ReadAsync(buffer, stop)) > 0;)
                {
                    if ((done += n) > offer.Size) throw new InvalidDataException("The new version is larger than described.");
                    await to.WriteAsync(buffer.AsMemory(0, n), stop);
                    progress?.Report((double)done / offer.Size);
                }
            }
            await using (var file = File.OpenRead(Path.Combine(target, offer.File))) await MatchAsync(file, offer, stop);
            return target;
        }
        catch { Secrets.Wipe(target); throw; }
    }

    /// <summary>Een versie die al eerder is opgehaald en nog klopt, of null.</summary>
    public static UpdateOffer? Waiting(string folder, string key, Version current)
    {
        var target = Path.Combine(folder, "freew3");
        if (!Directory.Exists(target)) return null;
        try
        {
            if (Read(File.ReadAllBytes(Path.Combine(target, ManifestName)), File.ReadAllText(Path.Combine(target, SignatureName)), key, current) is { } offer)
            {
                using var file = File.OpenRead(Path.Combine(target, offer.File));
                Task.Run(() => MatchAsync(file, offer)).GetAwaiter().GetResult();
                return offer;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
        try { Secrets.Wipe(target); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // Oud of beschadigd.
        return null;
    }

    private static async Task MatchAsync(Stream file, UpdateOffer offer, CancellationToken stop = default)
    {
        if (file.Length != offer.Size || !Convert.ToHexString(await SHA256.HashDataAsync(file, stop)).Equals(offer.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The new version did not arrive correctly.");
    }

    /// <summary>Mag FreeW3 uit zichzelf vragen om te installeren? Eén keer per aanmelding, en niet voor een versie die je overslaat.</summary>
    public static bool MayAsk(UpdateOffer? offer, string skipped, string asked) => offer is not null && offer.Version != skipped && offer.Version != asked;

    // ---- Installeren ----

    /// <summary>Alleen een FreeW3 uit de MSI staat in Program Files, waar enkel beheerders schrijven.</summary>
    public static bool Installed => Environment.ProcessPath is { } path && path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <returns>false als je de Windows-vraag weigerde.</returns>
    public static bool Start(string folder)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"{Argument} {Environment.ProcessId} \"{folder}\"") { UseShellExecute = true, Verb = "runas", WorkingDirectory = Environment.SystemDirectory })?.Dispose();
            return true;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { return false; }
    }

    /// <summary>
    /// De kant met beheerdersrechten. Vertrouwt niets uit de map van de gebruiker: kopieert eerst naar een map waar alleen beheerders schrijven,
    /// en controleert pas dan de handtekening en de inhoud.
    /// </summary>
    public static int? RunFromArguments(string[] args)
    {
        if (args is not [Argument, var id, var folder] || !int.TryParse(id, out int parent)) return null;
        if (!new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator) || !Installed) return 1;
        try
        {
            var safe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "FreeW3 update");
            Secrets.Wipe(safe);
            var offer = Prepare(folder, safe, UpdateSource.Built.Key, Current);
            try { using var browser = Process.GetProcessById(parent); if (!browser.WaitForExit(TimeSpan.FromMinutes(60))) { Secrets.Wipe(safe); return 2; } }
            catch (ArgumentException) { } // Al gesloten.
            // Ons eigen programma wordt vervangen; daarom doet Windows Installer dit pas als wij gestopt zijn. Verkenner start FreeW3 daarna zonder beheerdersrechten.
            var steps = $"ping -n 4 127.0.0.1 >nul & msiexec /i \"{Path.Combine(safe, offer.File)}\" /passive /norestart & rd /s /q \"{safe}\" & explorer.exe \"{Environment.ProcessPath}\"";
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /s /c \"{steps}\"") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory })?.Dispose();
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return 3; }
    }

    public static UpdateOffer Prepare(string folder, string safe, string key, Version current)
    {
        Directory.CreateDirectory(safe);
        try
        {
            foreach (var name in (string[])[ManifestName, SignatureName]) File.Copy(Path.Combine(folder, name), Path.Combine(safe, name));
            var offer = Read(File.ReadAllBytes(Path.Combine(safe, ManifestName)), File.ReadAllText(Path.Combine(safe, SignatureName)), key, current) ?? throw new InvalidDataException("This version is not newer.");
            File.Copy(Path.Combine(folder, offer.File), Path.Combine(safe, offer.File));
            using var file = File.OpenRead(Path.Combine(safe, offer.File));
            Task.Run(() => MatchAsync(file, offer)).GetAwaiter().GetResult(); // Task.Run: op de schermdraad zou dit op zichzelf wachten.
            return offer;
        }
        catch { Secrets.Wipe(safe); throw; }
    }
}

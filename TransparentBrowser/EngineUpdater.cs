using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace TransparentBrowser;

/// <summary>
/// Vergelijkt de geïnstalleerde WebView2 Runtime met de nieuwste Edge en start zo nodig Microsofts eigen installer.
/// Bestanden uit Edge zelf halen kan niet: Microsoft staat Edge Stable niet toe als motor voor WebView2-apps.
/// </summary>
public static class EngineUpdater
{
    private const string VersionApi = "https://edgeupdates.microsoft.com/api/products";
    private const string Bootstrapper = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";

    public static async Task<Version> GetLatestAsync(HttpClient http) =>
        ParseLatest(await http.GetStringAsync(VersionApi))
        ?? throw new InvalidDataException("Microsoft did not provide an Edge version.");

    public static Version? ParseLatest(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.EnumerateArray()
            .Where(p => p.GetProperty("Product").GetString() == "Stable")
            .SelectMany(p => p.GetProperty("Releases").EnumerateArray())
            .Where(r => r.GetProperty("Platform").GetString() == "Windows" && r.GetProperty("Architecture").GetString() == "x64")
            .Select(r => ParseVersion(r.GetProperty("ProductVersion").GetString()))
            .Max();
    }

    /// <summary>"142.0.3595.46 beta" → 142.0.3595.46</summary>
    public static Version? ParseVersion(string? text) =>
        Version.TryParse(text?.Split(' ')[0], out var version) ? version : null;

    /// <summary>Downloadt en start de officiële installer. Alleen een bestand met geldige Microsoft-handtekening wordt uitgevoerd.</summary>
    public static async Task InstallAsync(HttpClient http, string folder, CancellationToken stop = default)
    {
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, $"MicrosoftEdgeWebview2Setup-{Guid.NewGuid():N}.exe");
        try
        {
            await File.WriteAllBytesAsync(file, await http.GetByteArrayAsync(Bootstrapper, stop));
            // Open houden zonder schrijfrechten te delen: zo kan niemand het bestand na de controle nog verwisselen.
            using (var guard = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (!IsSignedByMicrosoft(file)) throw new InvalidDataException("The installer has no valid Microsoft signature.");
                using var process = Process.Start(new ProcessStartInfo(file, "/silent /install") { UseShellExecute = false })!;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(TimeSpan.FromMinutes(15));
                await process.WaitForExitAsync(timeout.Token);
                if (process.ExitCode != 0) throw new InvalidOperationException($"The installer stopped with code {process.ExitCode}.");
            }
        }
        finally
        {
            try { File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public static bool IsSignedByMicrosoft(string file) => SignerOf(file) == "Microsoft Corporation";

    /// <summary>De naam van wie het bestand ondertekende, of null als de handtekening ontbreekt of niet klopt.</summary>
    public static string? SignerOf(string file)
    {
        var path = Marshal.StringToHGlobalUni(file);
        var info = Marshal.AllocHGlobal(Marshal.SizeOf<TrustFile>());
        try
        {
            Marshal.StructureToPtr(new TrustFile { Size = (uint)Marshal.SizeOf<TrustFile>(), Path = path }, info, false);
            var data = new TrustData
            {
                Size = (uint)Marshal.SizeOf<TrustData>(),
                UiChoice = 2,        // WTD_UI_NONE
                UnionChoice = 1,     // WTD_CHOICE_FILE
                File = info
            };
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
            if (WinVerifyTrust(new IntPtr(-1), ref action, ref data) != 0) return null;
#pragma warning disable SYSLIB0057 // Enige ingebouwde manier om de ondertekenaar van een exe te lezen.
            using var certificate = new X509Certificate2(X509Certificate.CreateFromSignedFile(file));
#pragma warning restore SYSLIB0057
            return certificate.GetNameInfo(X509NameType.SimpleName, false);
        }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
        finally
        {
            Marshal.FreeHGlobal(info);
            Marshal.FreeHGlobal(path);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustFile { public uint Size; public IntPtr Path, Handle, KnownSubject; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public uint Size; public IntPtr PolicyCallback, SipClient; public uint UiChoice, Revocation, UnionChoice;
        public IntPtr File; public uint StateAction; public IntPtr StateData, UrlReference;
        public uint ProviderFlags, UiContext; public IntPtr SignatureSettings;
    }

    [DllImport("wintrust.dll")] private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);
}

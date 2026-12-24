using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TransparentBrowser;

/// <summary>
/// Een sleutel die vastzit aan deze pc. Met een TPM kan niemand hem uitlezen; zonder TPM komt hij van het nummer van het moederbord,
/// en dat kan elk programma op deze pc lezen.
/// </summary>
public static class DeviceKey
{
    private sealed record TpmData(string Name, byte[] Wrapped);
    private static readonly CngProvider Tpm = new("Microsoft Platform Crypto Provider");

    public static (DeviceKind Kind, byte[]? Data, byte[]? Key) Create()
    {
        try
        {
            var name = "FreeW3-kluis-" + Guid.NewGuid().ToString("N");
            var options = new CngKeyCreationParameters { Provider = Tpm, KeyUsage = CngKeyUsages.Decryption, ExportPolicy = CngExportPolicies.None };
            options.Parameters.Add(new CngProperty("Length", BitConverter.GetBytes(2048), CngPropertyOptions.None));
            using var key = CngKey.Create(CngAlgorithm.Rsa, name, options);
            var secret = RandomNumberGenerator.GetBytes(32);
            using var rsa = new RSACng(key);
            var data = JsonSerializer.SerializeToUtf8Bytes(new TpmData(name, rsa.Encrypt(secret, RSAEncryptionPadding.OaepSHA256)));
            if (Read(DeviceKind.Tpm, data) is { } back && back.AsSpan().SequenceEqual(secret)) return (DeviceKind.Tpm, data, secret);
        }
        catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException) { } // Geen TPM, of hij staat uit.
        return Board() is { } board ? (DeviceKind.Board, null, board) : (DeviceKind.None, null, null);
    }

    public static byte[]? Read(DeviceKind kind, byte[]? data)
    {
        if (kind == DeviceKind.Board) return Board();
        if (kind != DeviceKind.Tpm || data is null) return null;
        try
        {
            var stored = JsonSerializer.Deserialize<TpmData>(data)!;
            using var key = CngKey.Open(stored.Name, Tpm);
            using var rsa = new RSACng(key);
            return rsa.Decrypt(stored.Wrapped, RSAEncryptionPadding.OaepSHA256);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or PlatformNotSupportedException) { return null; }
    }

    public static void Forget(byte[]? data)
    {
        if (data is null) return;
        try { using var key = CngKey.Open(JsonSerializer.Deserialize<TpmData>(data)!.Name, Tpm); key.Delete(); }
        catch (Exception ex) when (ex is CryptographicException or JsonException or PlatformNotSupportedException) { }
    }

    public static string TextOf(DeviceKind kind) => kind switch
    {
        DeviceKind.Tpm => "Gekoppeld aan de TPM-chip van deze pc.",
        DeviceKind.Board => "Deze pc heeft geen bruikbare TPM-chip; gekoppeld aan het nummer van het moederbord.",
        _ => "Deze pc heeft geen TPM-chip en het moederbord geeft geen bruikbaar nummer. Er is dus geen koppeling aan de pc: gebruik een sterk wachtwoord of een USB-sleutel."
    };

    // ---- Moederbord ----

    private static byte[]? Board()
    {
        const uint Smbios = 0x52534D42; // 'RSMB'
        uint size = GetSystemFirmwareTable(Smbios, 0, null, 0);
        if (size < 8) return null;
        var table = new byte[size];
        return GetSystemFirmwareTable(Smbios, 0, table, size) == size ? FromTable(table.AsSpan(8)) : null;
    }

    /// <summary>Leest het UUID (type 1) en het serienummer van het moederbord (type 2). Nummers die fabrikanten overal invullen, tellen niet.</summary>
    public static byte[]? FromTable(ReadOnlySpan<byte> table)
    {
        var parts = new List<string>();
        for (int at = 0; at + 4 <= table.Length;)
        {
            int type = table[at], length = table[at + 1];
            if (length < 4 || at + length > table.Length) break;
            var body = table.Slice(at, length);
            var strings = new List<string>();
            int text = at + length;
            while (text < table.Length && table[text] != 0)
            {
                int end = table[text..].IndexOf((byte)0);
                if (end < 0) end = table.Length - text;
                strings.Add(Encoding.Latin1.GetString(table.Slice(text, end)).Trim());
                text += end + 1;
            }
            if (type == 1 && length >= 24) { var id = Convert.ToHexString(body.Slice(8, 16)); if (IsUseful(id)) parts.Add("uuid:" + id); }
            if (type == 2 && length > 7 && body[7] is > 0 and var index && index <= strings.Count && IsUseful(strings[index - 1])) parts.Add("bord:" + strings[index - 1]);
            if (type == 127) break;
            at = strings.Count == 0 ? text + 2 : text + 1;
        }
        return parts.Count == 0 ? null : SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|", parts)));
    }

    public static bool IsUseful(string number)
    {
        var plain = new string(number.ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());
        return plain.Length >= 6 && plain.Distinct().Count() > 3 && plain != "00020003000400050006000700080009" && !plain.StartsWith("030002000400050000060007")
            && !new[] { "FILLED", "DEFAULT", "SERIAL", "NONE", "SYSTEM", "NOTAPPLICABLE", "123456789", "INVALID", "UNKNOWN", "OEM" }.Any(plain.Contains);
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern uint GetSystemFirmwareTable(uint provider, uint table, byte[]? buffer, uint size);
}

/// <summary>Een gewone USB-stick als sleutel: één klein bestand met 32 willekeurige bytes. Andere bestanden blijven ongemoeid.</summary>
public static class UsbKeys
{
    private const string Prefix = "FreeW3-sleutel-";

    public sealed record Stick(string Root, string Label, bool Fixed = false)
    {
        public override string ToString() => $"{Label} ({Root.TrimEnd('\\')})";
    }

    /// <summary>Alles behalve de schijf van Windows, sticks eerst. Grote USB-schijven noemt Windows "vast", dus die staan er ook bij.</summary>
    public static List<Stick> Sticks()
    {
        var windows = Path.GetPathRoot(Environment.SystemDirectory) ?? "";
        return [.. Drives(d => d.DriveType == DriveType.Removable), .. Drives(d => d.DriveType == DriveType.Fixed && !d.RootDirectory.FullName.Equals(windows, StringComparison.OrdinalIgnoreCase)).Select(s => s with { Label = s.Label + ", vaste schijf", Fixed = true })];
    }

    private static List<Stick> Drives(Func<DriveInfo, bool> want)
    {
        var found = new List<Stick>();
        foreach (var drive in DriveInfo.GetDrives())
            try { if (drive.DriveType is DriveType.Removable or DriveType.Fixed && want(drive) && drive.IsReady) found.Add(new(drive.RootDirectory.FullName, drive.VolumeLabel.Length > 0 ? drive.VolumeLabel : "USB-stick")); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return found;
    }

    public static byte[] New() => RandomNumberGenerator.GetBytes(32);
    public static string NewId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();

    public static void Put(Stick stick, string id, byte[] key)
    {
        var path = Path.Combine(stick.Root, $"{Prefix}{id}.key");
        File.WriteAllText(path, Convert.ToHexString(key));
        if (!Get(path)!.AsSpan().SequenceEqual(key)) throw new IOException("De stick bewaarde de sleutel niet goed.");
    }

    public static (byte[]? Key, string Path) Find(string id)
    {
        foreach (var stick in Drives(_ => true))
        {
            var path = Path.Combine(stick.Root, $"{Prefix}{id}.key");
            if (Get(path) is { } key) return (key, path);
        }
        return (null, "");
    }

    private static byte[]? Get(string path)
    {
        try { return File.Exists(path) && File.ReadAllText(path).Trim() is { Length: 64 } text ? Convert.FromHexString(text) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException) { return null; }
    }
}

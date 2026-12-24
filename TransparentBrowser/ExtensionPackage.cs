using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

public sealed record ExtensionInfo(string Id, string Name, string Version, IReadOnlyList<string> Permissions, string? Page);

/// <summary>Leest extensies uit de Edge-winkel (.crx), uit Edge zelf of uit een map, en maakt ze klaar voor WebView2.</summary>
public static partial class ExtensionPackage
{
    [GeneratedRegex("(?<![a-z])[a-p]{32}(?![a-z])")] private static partial Regex IdPattern();

    /// <summary>Haalt de extensie-id uit een link naar de Edge-winkel of een losse id.</summary>
    public static string? ParseId(string text)
    {
        text = text.Trim();
        if (text.Contains("://") && !(Uri.TryCreate(text, UriKind.Absolute, out var uri)
            && uri.Host == "microsoftedge.microsoft.com" && uri.AbsolutePath.StartsWith("/addons/detail/"))) return null;
        return IdPattern().Match(text) is { Success: true } match ? match.Value : null;
    }

    public static string DownloadUrl(string id) =>
        $"https://edge.microsoft.com/extensionwebstorebase/v1/crx?response=redirect&x=id%3D{id}%26installsource%3Dondemand%26uc";

    /// <summary>Controleert de handtekening en pakt uit. Een pakket met een andere id of een gewijzigde inhoud wordt geweigerd.</summary>
    public static void ExtractCrx(byte[] crx, string expectedId, string folder)
    {
        if (crx.Length < 16 || Encoding.ASCII.GetString(crx, 0, 4) != "Cr24" || BinaryPrimitives.ReadUInt32LittleEndian(crx.AsSpan(4)) != 3)
            throw new InvalidDataException("Dit is geen geldig extensiepakket.");
        int headerSize = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(crx.AsSpan(8)));
        if (headerSize <= 0 || headerSize > crx.Length - 12) throw new InvalidDataException("Het extensiepakket is beschadigd.");
        var header = crx.AsSpan(12, headerSize).ToArray();
        var zip = crx.AsSpan(12 + headerSize).ToArray();

        var signedData = Fields(header, 10000).FirstOrDefault() ?? throw new InvalidDataException("Het extensiepakket is niet ondertekend.");
        var crxId = Fields(signedData, 1).FirstOrDefault() ?? [];
        var length = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(length, (uint)signedData.Length);
        byte[] payload = [.. "CRX3 SignedData\0"u8, .. length, .. signedData, .. zip];

        byte[]? key = null;
        foreach (var proof in Fields(header, 2))
        {
            var publicKey = Fields(proof, 1).FirstOrDefault() ?? [];
            var signature = Fields(proof, 2).FirstOrDefault() ?? [];
            // De id is afgeleid van de sleutel van de ontwikkelaar; een andere ondertekenaar geeft dus een andere id.
            if (!SHA256.HashData(publicKey).AsSpan(0, 16).SequenceEqual(crxId)) continue;
            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(publicKey, out _);
            if (rsa.VerifyData(payload, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) key = publicKey;
        }
        if (key is null || IdFromKey(key) != expectedId) throw new InvalidDataException("De handtekening van de extensie klopt niet.");

        Directory.CreateDirectory(folder);
        using (var archive = new ZipArchive(new MemoryStream(zip))) archive.ExtractToDirectory(folder, overwriteFiles: true);
        Prepare(folder, key);
    }

    public static string IdFromKey(byte[] publicKey) =>
        string.Concat(SHA256.HashData(publicKey).Take(16).SelectMany(b => new[] { (char)('a' + (b >> 4)), (char)('a' + (b & 15)) }));

    /// <summary>Zonder winkelgegevens (_metadata) en met de sleutel erin, zodat de extensie laadt en haar eigen id houdt.</summary>
    public static void Prepare(string folder, byte[]? publicKey)
    {
        var metadata = Path.Combine(folder, "_metadata");
        if (Directory.Exists(metadata)) Directory.Delete(metadata, true);
        if (publicKey is null) return;
        var path = Path.Combine(folder, "manifest.json");
        var manifest = ReadJson(path)!.AsObject();
        manifest["key"] = Convert.ToBase64String(publicKey);
        manifest.Remove("update_url");
        File.WriteAllText(path, manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    public static void CopyFolder(string source, string target)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, true);
        }
        Prepare(target, null);
    }

    /// <returns>null als de map geen extensie bevat (bv. een thema).</returns>
    public static ExtensionInfo? Read(string folder)
    {
        try
        {
            if (ReadJson(Path.Combine(folder, "manifest.json")) is not JsonObject manifest || manifest.ContainsKey("theme")) return null;
            var id = manifest["key"]?.GetValue<string>() is { } key ? IdFromKey(Convert.FromBase64String(key)) : "";
            var permissions = new[] { "permissions", "host_permissions" }
                .SelectMany(n => (manifest[n] as JsonArray)?.OfType<JsonValue>().Select(v => v.ToString()) ?? [])
                .Concat((manifest["content_scripts"] as JsonArray)?.OfType<JsonObject>()
                    .SelectMany(c => (c["matches"] as JsonArray)?.Select(m => m!.ToString()) ?? []) ?? []).Distinct().ToList();
            var page = (manifest["options_ui"] as JsonObject)?["page"] ?? manifest["options_page"]
                ?? (manifest["action"] as JsonObject)?["default_popup"] ?? (manifest["browser_action"] as JsonObject)?["default_popup"];
            return new ExtensionInfo(id, Localize(folder, manifest, manifest["name"]?.ToString() ?? "Naamloos"),
                manifest["version"]?.ToString() ?? "", permissions, page?.ToString());
        }
        catch (Exception ex) when (ex is IOException or JsonException or FormatException or InvalidOperationException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string Localize(string folder, JsonObject manifest, string name)
    {
        if (Regex.Match(name, "^__MSG_(\\w+)__$") is not { Success: true } match) return name;
        foreach (var locale in (string?[])["nl", manifest["default_locale"]?.ToString(), "en"])
        {
            if (locale is null || !Regex.IsMatch(locale, "^\\w+$")) continue;
            var file = Path.Combine(folder, "_locales", locale, "messages.json");
            if (!File.Exists(file) || ReadJson(file) is not JsonObject messages) continue;
            var entry = messages.FirstOrDefault(m => m.Key.Equals(match.Groups[1].Value, StringComparison.OrdinalIgnoreCase));
            if (entry.Value?["message"]?.ToString() is { Length: > 0 } text) return text;
        }
        return name;
    }

    private static JsonNode? ReadJson(string path) =>
        JsonNode.Parse(File.ReadAllText(path), null, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

    /// <summary>Minimale protobuf-lezer: alle velden van het type 'bytes' met dit nummer.</summary>
    private static List<byte[]> Fields(byte[] data, int number)
    {
        var result = new List<byte[]>();
        int pos = 0;
        ulong Varint()
        {
            ulong value = 0;
            for (int shift = 0; shift < 64; shift += 7)
            {
                if (pos >= data.Length) break;
                byte b = data[pos++];
                value |= (ulong)(b & 127) << shift;
                if (b < 128) return value;
            }
            throw new InvalidDataException("Het extensiepakket is beschadigd.");
        }
        while (pos < data.Length)
        {
            ulong tag = Varint();
            if ((tag & 7) == 0) { Varint(); continue; }
            if ((tag & 7) != 2) throw new InvalidDataException("Het extensiepakket is beschadigd.");
            ulong size = Varint();
            if (size > (ulong)(data.Length - pos)) throw new InvalidDataException("Het extensiepakket is beschadigd.");
            if (tag >> 3 == (ulong)number) result.Add(data[pos..(pos + (int)size)]);
            pos += (int)size;
        }
        return result;
    }
}

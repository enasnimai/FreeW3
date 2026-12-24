using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TransparentBrowser;

public sealed class PermissionStore
{
    private readonly string _path;
    private readonly Dictionary<string, bool> _rules;

    public PermissionStore(string path)
    {
        _path = path;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        _rules = Load();
    }

    public static string MakeKey(Uri uri, string method)
    {
        // Hash the query instead of persisting it: query strings can contain credentials or identifiers.
        var queryHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.Query)));
        return $"{uri.Scheme}://{uri.Host}:{uri.Port}{uri.AbsolutePath}|{method}|{queryHash}";
    }

    /// <summary>De hash van een adres zonder querystring.</summary>
    public static readonly string NoQuery = Convert.ToHexString(SHA256.HashData([]));

    public IReadOnlyDictionary<string, bool> All => _rules;

    public void Remove(IEnumerable<string> keys)
    {
        foreach (var key in keys.ToList()) _rules.Remove(key);
        Save();
    }

    public bool TryGet(string key, out bool allowed) => _rules.TryGetValue(key, out allowed);

    public void Set(string key, bool allowed)
    {
        _rules[key] = allowed;
        Save();
    }

    private void Save()
    {
        // Eerst een tijdelijk bestand: een crash tijdens het schrijven mag de regels niet beschadigen.
        Secrets.Write(_path, Secrets.Cover(JsonSerializer.SerializeToUtf8Bytes(_rules, new JsonSerializerOptions { WriteIndented = true })));
    }

    private Dictionary<string, bool> Load()
    {
        if (!File.Exists(_path)) return new();
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, bool>>(Secrets.Uncover(File.ReadAllBytes(_path))) ?? new();
        }
        catch (JsonException)
        {
            // Beschadigd: bewaar een kopie en begin leeg, zodat alles opnieuw gevraagd wordt.
            File.Move(_path, _path + ".beschadigd", overwrite: true);
            return new();
        }
    }
}

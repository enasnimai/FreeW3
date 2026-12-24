using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TransparentBrowser;

public enum HistoryKind { Page, Tool, Expert }

public sealed class HistoryEntry
{
    public DateTime Time { get; set; }
    public HistoryKind Kind { get; set; }
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";     // Adres, instellingen of samenvatting.
    public string Tool { get; set; } = "";
    public Dictionary<string, string>? Inputs { get; set; }
    public string[]? Columns { get; set; }
    public List<string[]>? Rows { get; set; }

    /// <summary>In de privémodus gemaakt: alleen in het geheugen, nooit op schijf.</summary>
    [JsonIgnore] public bool Private { get; set; }
}

/// <summary>Geschiedenis van websites, hulpmiddelen en Expertsessies, versleuteld op schijf.</summary>
public sealed class HistoryStore
{
    public const int MaxEntries = 20_000, MaxRows = 100_000, MaxCell = 500;
    private readonly string _path;
    private readonly Func<byte[], byte[]> _protect;
    private readonly List<HistoryEntry> _entries;
    private bool _changed;

    public HistoryStore(string path, Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect)
    {
        (_path, _protect) = (path, protect);
        _entries = Load(unprotect);
    }

    public IReadOnlyList<HistoryEntry> Entries => _entries;

    public void Add(HistoryEntry entry)
    {
        entry.Rows = entry.Rows?.Select(r => r.Select(c => c.Length > MaxCell ? c[..MaxCell] + "…" : c).ToArray()).ToList();
        _entries.Add(entry);
        _changed |= !entry.Private;
    }

    /// <summary>Een titel komt vaak pas na het adres.</summary>
    public void Rename(HistoryEntry entry, string title)
    {
        if (entry.Title == title) return;
        entry.Title = title;
        _changed |= !entry.Private;
    }

    public void Remove(IReadOnlyCollection<HistoryEntry> entries)
    {
        var gone = entries.ToHashSet();
        if (_entries.RemoveAll(gone.Contains) > 0) _changed = true;
    }

    public List<HistoryEntry> Find(HistoryKind? kind, string search, DateTime since)
    {
        var words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return _entries.Where(e => (kind is null || e.Kind == kind) && e.Time >= since && words.All(w => Matches(e, w))).OrderByDescending(e => e.Time).ToList();
    }

    private static bool Matches(HistoryEntry e, string word) => e.Title.Contains(word, StringComparison.CurrentCultureIgnoreCase)
        || e.Detail.Contains(word, StringComparison.CurrentCultureIgnoreCase)
        || e.Rows?.Any(r => r.Any(c => c.Contains(word, StringComparison.CurrentCultureIgnoreCase))) == true;

    /// <param name="days">0: altijd bewaren.</param>
    public void Prune(int days, DateTime now)
    {
        int before = _entries.Count;
        if (days > 0) _entries.RemoveAll(e => e.Time < now.AddDays(-days));
        if (_entries.Count > MaxEntries) _entries.RemoveRange(0, _entries.Count - MaxEntries);
        int rows = 0;
        for (int i = _entries.Count - 1; i >= 0; i--)
            if ((rows += _entries[i].Rows?.Count ?? 0) > MaxRows && _entries[i].Rows is not null) _entries.RemoveAt(i);
        _changed |= _entries.Count != before;
    }

    public void Save()
    {
        if (!_changed) return;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var data = JsonSerializer.SerializeToUtf8Bytes(_entries.Where(e => !e.Private));
        File.WriteAllBytes(_path + ".tmp", _protect(data));
        File.Move(_path + ".tmp", _path, overwrite: true);
        _changed = false;
    }

    private List<HistoryEntry> Load(Func<byte[], byte[]> unprotect)
    {
        if (!File.Exists(_path)) return [];
        try { return JsonSerializer.Deserialize<List<HistoryEntry>>(unprotect(File.ReadAllBytes(_path))) ?? []; }
        catch (Exception ex) when (ex is JsonException or System.Security.Cryptography.CryptographicException)
        {
            File.Move(_path, _path + ".beschadigd", overwrite: true); // Bijvoorbeeld van een andere Windows-gebruiker.
            return [];
        }
    }
}

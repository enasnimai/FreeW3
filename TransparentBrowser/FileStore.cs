using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace TransparentBrowser;

public sealed class StoredFile
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public long Size { get; set; }
    public DateTime Added { get; set; }
    public string From { get; set; } = "";
    public byte[] Key { get; set; } = [];
    public string When => Added.ToString("dd/MM/yyyy HH:mm");
    public string SizeText => FileKinds.SizeText(Size);
    public string KindText => FileKinds.TextOf(FileKinds.Of(Name));
    public override string ToString() => Name;
}

/// <summary>De bestanden in de container: elk met een eigen sleutel versleuteld, onder een nietszeggende naam.</summary>
public sealed class FileStore
{
    private readonly string _folder;
    private readonly List<StoredFile> _files;

    public FileStore(string root)
    {
        _folder = Path.Combine(root, "bestanden");
        _files = Secrets.Load<List<StoredFile>>(Index, out bool intact) ?? [];
        // Resten van een afgebroken toevoeging. Was de lijst weg of beschadigd, dan kan het een echt bestand zijn: opzij zetten, nooit wissen.
        if (Directory.Exists(_folder)) foreach (var file in Directory.GetFiles(_folder, "*.bin")) if (_files.All(f => f.Id != Path.GetFileNameWithoutExtension(file))) { if (intact) TryDelete(file); else SetAside(file); }
    }

    private void SetAside(string file)
    {
        try { File.Move(file, Path.Combine(Directory.CreateDirectory(Path.Combine(_folder, "unknown")).FullName, Path.GetFileName(file)), overwrite: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private string Index => Path.Combine(_folder, "index.dat");
    private string PathOf(string id) => Path.Combine(_folder, id + ".bin");
    public IReadOnlyList<StoredFile> Files => _files;
    public event Action? Changed;
    /// <summary>Nieuw, of met een nieuwe inhoud.</summary>
    public event Action<StoredFile>? Written;


    public async Task<StoredFile> AddAsync(Stream data, string name, string from, CancellationToken stop = default, DateTime? added = null)
    {
        Directory.CreateDirectory(_folder);
        var file = new StoredFile { Id = Guid.NewGuid().ToString("N"), Name = Unique(FileKinds.CleanName(name)), Added = added ?? DateTime.Now, From = from, Key = RandomNumberGenerator.GetBytes(32) };
        try { file.Size = await Task.Run(() => SealedFile.WriteAsync(data, PathOf(file.Id), file.Key, stop), stop); }
        catch { TryDelete(PathOf(file.Id)); throw; }
        _files.Add(file);
        try { Save(); }
        catch { _files.Remove(file); TryDelete(PathOf(file.Id)); throw; } // Niet half bewaard: dan stond het er tot de volgende start nog wel.
        Written?.Invoke(file);
        return file;
    }

    /// <summary>Een ingekort bestand valt al bij het openen op, niet pas bij het laatste stuk.</summary>
    public Stream Open(StoredFile file)
    {
        var stream = SealedFile.OpenRead(PathOf(file.Id), file.Key);
        if (stream.Length == file.Size) return stream;
        stream.Dispose();
        throw new InvalidDataException("The file is damaged or incomplete.");
    }

    /// <summary>Nieuwe inhoud onder een nieuwe sleutel; het oude bestand gaat pas weg als het nieuwe er staat.</summary>
    public async Task ReplaceAsync(StoredFile file, Stream data)
    {
        string old = file.Id, fresh = Guid.NewGuid().ToString("N");
        var key = RandomNumberGenerator.GetBytes(32);
        long size;
        try { size = await Task.Run(() => SealedFile.WriteAsync(data, PathOf(fresh), key)); }
        catch { TryDelete(PathOf(fresh)); throw; }
        (file.Id, file.Key, file.Size) = (fresh, key, size);
        Save();
        TryDelete(PathOf(old));
        Written?.Invoke(file);
    }

    /// <summary>Alles opnieuw versleutelen, na het openen met een herstelcode.</summary>
    public async Task ReencryptAsync(Action<int, int> progress)
    {
        for (int i = 0; i < _files.Count; i++)
        {
            progress(i, _files.Count);
            var buffer = Open(_files[i]);
            await using (buffer) await ReplaceAsync(_files[i], buffer);
        }
    }

    public void Rename(StoredFile file, string name)
    {
        name = FileKinds.CleanName(name);
        if (name == file.Name) return;
        file.Name = Unique(name);
        Save();
    }

    public void Remove(IReadOnlyCollection<StoredFile> files)
    {
        foreach (var file in files) _files.Remove(file);
        Save();
        foreach (var file in files) TryDelete(PathOf(file.Id));
    }

    /// <summary>Zet een leesbare kopie op de pc, met het merkteken "van internet" zodat Windows blijft opletten.</summary>
    public async Task ExportAsync(StoredFile file, string path)
    {
        await Task.Run(async () => { await using var from = Open(file); await using var to = File.Create(path); await from.CopyToAsync(to); });
        MarkFromWeb(path);
    }

    public static void MarkFromWeb(string path)
    {
        if (!OperatingSystem.IsWindows()) return;
        try { File.WriteAllText(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { } // Bijvoorbeeld een USB-stick met FAT.
    }

    private string Unique(string name)
    {
        if (_files.All(f => !f.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return name;
        for (int i = 2; ; i++)
        {
            var other = $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}";
            if (_files.All(f => !f.Name.Equals(other, StringComparison.OrdinalIgnoreCase))) return other;
        }
    }

    private void Save()
    {
        Secrets.Write(Index, Secrets.Protect(JsonSerializer.SerializeToUtf8Bytes(_files)));
        Changed?.Invoke();
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // Nog in gebruik: bij de volgende start.
    }
}

public enum FileKind { Unknown, Pdf, Office, Image, Media, Text, Page, Zip, Model, Torrent, Program }

public static class FileKinds
{
    private static readonly Dictionary<string, FileKind> Kinds = Build();

    private static Dictionary<string, FileKind> Build()
    {
        var kinds = new Dictionary<string, FileKind>(StringComparer.OrdinalIgnoreCase);
        void Add(FileKind kind, string types) { foreach (var type in types.Split(' ')) kinds["." + type] = kind; }
        Add(FileKind.Pdf, "pdf");
        Add(FileKind.Office, "doc docx docm dot dotx odt ott rtf xls xlsx xlsm ods ots ppt pptx pptm pps ppsx odp otp");
        Add(FileKind.Image, "psd png jpg jpeg jfif gif webp bmp ico avif svg heic heif tif tiff dng cr2 cr3 nef nrw arw orf rw2 raf pef srw");
        Add(FileKind.Media, "mp4 m4v webm mov mkv avi wmv flv mpg mpeg ts m2ts 3gp ogv mp3 m4a aac ogg oga opus wav flac wma mka");
        Add(FileKind.Text, "txt md log csv tsv json jsonc xml yaml yml toml ini cfg conf env properties reg srt vtt sql css scss less js mjs cjs jsx tsx py rb pl lua php java kt c h cpp hpp cs vb go rs swift r ps1 psm1 psd1 bat cmd sh bash zsh vbs wsf dockerfile gitignore tex diff patch eml ics vcf nfo asm bas");
        Add(FileKind.Page, "htm html xhtml mhtml");
        Add(FileKind.Torrent, "torrent");
        Add(FileKind.Zip, "zip nupkg vsix apk epub 7z rar tar gz tgz bz2 tbz2 xz txz");
        Add(FileKind.Model, "stl 3mf obj ply glb gcode");
        Add(FileKind.Program, "exe msi msix msixbundle appx appxbundle dll sys scr com cpl pif jar jse hta lnk url iso img vhd vhdx gadget msc application appref-ms chm xll");
        return kinds;
    }

    // Deze bekijk je hier als tekst, maar op de pc kunnen ze iets uitvoeren.
    private static readonly HashSet<string> Scripts = new("ps1 psm1 bat cmd sh bash zsh vbs wsf js jse reg py rb pl hta php docm xlsm pptm".Split(' ').Select(t => "." + t), StringComparer.OrdinalIgnoreCase);

    public static FileKind Of(string name) => Kinds.GetValueOrDefault(Path.GetExtension(name));
    public static bool CanRun(string name) => Of(name) == FileKind.Program || Scripts.Contains(Path.GetExtension(name));

    /// <summary>Een onbekend type met alleen leesbare tekens tonen we als tekst.</summary>
    public static bool LooksLikeText(ReadOnlySpan<byte> start)
    {
        if (start.Length >= 2 && (start[0] == 0xFF && start[1] == 0xFE || start[0] == 0xFE && start[1] == 0xFF)) return true;
        int odd = 0;
        foreach (var b in start) if (b == 0) return false; else if (b < 32 && b is not (9 or 10 or 12 or 13 or 27)) odd++;
        return odd * 50 <= start.Length;
    }

    public static string TextOf(FileKind kind) => kind switch
    {
        FileKind.Pdf => "Pdf", FileKind.Office => "Office", FileKind.Image => "Image", FileKind.Media => "Video or music", FileKind.Text => "Text", FileKind.Page => "Web page", FileKind.Zip => "Archive", FileKind.Model => "3D model", FileKind.Torrent => "Torrent", FileKind.Program => "Program", _ => "Unknown"
    };

    public static string SizeText(long size) => size < 1000 ? $"{size} B" : size < 1_000_000 ? $"{size / 1000.0:0.#} kB" : size < 1_000_000_000 ? $"{size / 1e6:0.#} MB" : $"{size / 1e9:0.##} GB";

    private static readonly HashSet<string> Reserved = new("CON PRN AUX NUL COM1 COM2 COM3 COM4 COM5 COM6 COM7 COM8 COM9 LPT1 LPT2 LPT3 LPT4 LPT5 LPT6 LPT7 LPT8 LPT9".Split(' '), StringComparer.OrdinalIgnoreCase);

    /// <summary>Een naam die Windows aankan en die niets verbergt.</summary>
    public static string CleanName(string name)
    {
        name = name.Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        // Ook onzichtbare tekens weg: die laten "factuur[omgekeerd]fdp.exe" eruitzien als een pdf.
        name = string.Concat(name.Where(c => !char.IsControl(c) && !"<>:\"|?*".Contains(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format)).Trim().TrimEnd('.');
        if (name.Length > 150) name = name[..(150 - Math.Min(20, Path.GetExtension(name).Length))] + (Path.GetExtension(name) is { Length: <= 20 } end ? end : "");
        if (name.Length == 0 || Reserved.Contains(Path.GetFileNameWithoutExtension(name))) name = "file" + (name.Length == 0 ? "" : "-" + name);
        return name;
    }
}

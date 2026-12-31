using System.IO;
using System.Text;

namespace TransparentBrowser;

/// <summary>Een document in een tabblad: uit de container, of van elders en dan alleen in het geheugen.</summary>
public sealed class OpenDocument
{
    private readonly FileStore? _store;
    private byte[] _data = [];
    private string _name = "";

    public OpenDocument(string name, byte[] data) => (_name, _data, Kind) = (name, data, FileKinds.Of(name));
    public OpenDocument(FileStore store, StoredFile file) => (_store, Stored, Kind) = (store, file, FileKinds.Of(file.Name));

    public string Id { get; } = Guid.NewGuid().ToString("N");
    public StoredFile? Stored { get; }
    public FileKind Kind { get; init; }
    public string Name { get => Stored?.Name ?? _name; set => _name = value; }
    public long Length => Copy?.File.Size ?? Stored?.Size ?? _data.Length;
    public Stream Open() => Copy is { } copy ? copy.Store.Open(copy.File) : Stored is null ? new MemoryStream(_data, false) : _store!.Open(Stored);
    public void Replace(byte[] data) => _data = data;

    /// <summary>Waar Bewaren naartoe schrijft; null: eerst vragen.</summary>
    public string? Target { get; set; }
    public string? Folder { get; set; }

    /// <summary>Je koos deze plaats zelf; vanaf dan bewaart Ctrl+S zonder te vragen.</summary>
    public bool Confirmed { get; set; }

    /// <summary>In miniPaint geopend, met lagen. Bewaren maakt een nieuw bestand en laat het origineel staan.</summary>
    public bool Paint { get => _paint || Name.EndsWith(".psd", StringComparison.OrdinalIgnoreCase); init => _paint = value; } // Photoshop kent alleen miniPaint.
    private readonly bool _paint;
    /// <summary>Wat miniPaint al bewaarde. Laadt het tabblad opnieuw, bijvoorbeeld na een herstart van de motor, dan gaat het daarmee verder.</summary>
    public (FileStore Store, StoredFile File)? Copy { get => _copy is { } c && c.Store.Files.Contains(c.File) ? c : null; set => _copy = value; }
    private (FileStore Store, StoredFile File)? _copy;
    /// <summary>De naam van wat er nu geladen wordt.</summary>
    public string LoadedName => Copy?.File.Name ?? Name;

    /// <summary>Het Office-bestand waarvan dit de weergave is: een pad op de pc, of een bestand in de container.</summary>
    public string? Office { get; init; }
    public StoredFile? OfficeStored { get; init; }
    public string? OfficeName => OfficeStored?.Name ?? (Office is null ? null : Path.GetFileName(Office));
}

/// <summary>De ingebouwde pdf-lezer (pdf.js van Mozilla). Alles komt uit de programmamap of het geheugen; er gaat niets over het netwerk.</summary>
public static class DocPage
{
    public const string Host = "pdf.transparentbrowser.internal";
    /// <summary>ZetaOffice maakt zelf code aan. Op een eigen adres kan die niet bij de pdf's, foto's en andere documenten die openstaan.</summary>
    public const string OfficeHost = "office.transparentbrowser.internal";
    /// <summary>miniPaint is groot en van een ander: ook dat krijgt een eigen adres.</summary>
    public const string PaintHost = "foto.transparentbrowser.internal";
    private static readonly string[] Shared = ["/editor/fw3.css", "/editor/fw3.js"]; // Wat de pagina van Office nog van de andere nodig heeft.
    private static readonly string[] PaintShared = ["/editor/fw3.js", "/editor/foto.js", "/editor/foto/utif.js", "/editor/foto/libheif.mjs"];
    private const string Policy = "Content-Security-Policy: default-src 'none'; script-src 'self' 'wasm-unsafe-eval'; worker-src 'self' blob:; style-src 'self' 'unsafe-inline'; img-src 'self' blob: data:; media-src 'self' blob:; "
        + "font-src 'self' data:; connect-src 'self' blob: data:; frame-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer";
    private static readonly Dictionary<string, string> Types = new()
    {
        [".html"] = "text/html; charset=utf-8", [".css"] = "text/css; charset=utf-8", [".mjs"] = "text/javascript; charset=utf-8", [".js"] = "text/javascript; charset=utf-8",
        [".json"] = "application/json", [".svg"] = "image/svg+xml", [".wasm"] = "application/wasm", [".ftl"] = "text/plain; charset=utf-8", [".gif"] = "image/gif", [".png"] = "image/png", [".ttf"] = "font/ttf"
    };
    private static readonly Dictionary<string, OpenDocument> Documents = new();

    public static string Folder { get; set; } = Path.Combine(AppContext.BaseDirectory, "pdfjs");
    public static string EditorFolder { get; set; } = Path.Combine(AppContext.BaseDirectory, "editor");

    /// <summary>Koos je een AI voor bestanden in de editor?</summary>
    public static Func<bool> AiForFiles { get; set; } = () => false;

    /// <summary>Waar ZetaOffice staat; null als het niet toegevoegd is.</summary>
    public static Func<string, string?> OfficeFile { get; set; } = _ => null;

    // ZetaOffice heeft gedeeld geheugen nodig en maakt zelf code aan. Dat mag alleen op deze ene pagina, en zonder internet.
    private static readonly string OfficePolicy = Policy.Replace("'wasm-unsafe-eval'", "'wasm-unsafe-eval' 'unsafe-eval'") + "\r\nCross-Origin-Opener-Policy: same-origin\r\nCross-Origin-Embedder-Policy: require-corp\r\nCross-Origin-Resource-Policy: same-origin";

    public static bool Is(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host is Host or OfficeHost or PaintHost;
    private static string HostOf(OpenDocument document) => document.Kind == FileKind.Office ? OfficeHost : document.Paint ? PaintHost : Host;

    public static string Add(OpenDocument document)
    {
        Documents[document.Id] = document;
        var page = document.Paint ? "editor/paint/index.html" : document.Kind switch
        {
            FileKind.Image => "editor/beeld.html", FileKind.Media => "editor/media.html", FileKind.Zip => "editor/zip.html", FileKind.Model => "editor/model.html", FileKind.Office => "office/office.html", FileKind.Text or FileKind.Page => "editor/tekst.html", _ => "web/viewer.html"
        };
        return $"https://{HostOf(document)}/{page}?{(document.Kind == FileKind.Page ? "bekijk=1&" : "")}id={document.Id}";
    }

    private static readonly string[] Own = ["/document/", "/bewaar/", "/inhoud/", "/bekijk/"];

    public static OpenDocument? Of(string? url)
    {
        if (!Is(url)) return null;
        var uri = new Uri(url!);
        var id = Own.Any(p => uri.AbsolutePath.StartsWith(p)) ? uri.AbsolutePath.Split('/')[^1] : uri.Query.IndexOf("id=") is > 0 and var at ? uri.Query[(at + 3)..].Split('&')[0] : "";
        // Elk adres kent alleen zijn eigen documenten.
        return Documents.GetValueOrDefault(id) is { } document && HostOf(document) == uri.Host ? document : null;
    }

    public static void Remove(OpenDocument document) => Documents.Remove(document.Id);

    /// <param name="range">De Range-header: video's vragen stukken.</param>
    public static (Stream? Content, int Status, string Headers) Get(string url, string? range = null)
    {
        var path = Uri.UnescapeDataString(new Uri(url).AbsolutePath);
        if (Own.Any(p => path.StartsWith(p)))
        {
            if (Of(url) is not { } document) return (null, 404, "");
            if (path.StartsWith("/inhoud/")) return (new MemoryStream(ZipFiles.List(document)), 200, $"Content-Type: application/json\r\nCache-Control: no-store\r\n{Policy}");
            var stream = document.Open();
            // Een webpagina van een ander: geen scripts, geen internet, en geen toegang tot onze eigen pagina's.
            if (path.StartsWith("/bekijk/")) return (stream, 200, "Content-Type: text/html\r\nCache-Control: no-store\r\nContent-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; img-src data:; font-src data:; sandbox; frame-ancestors 'self'");
            var about = $"Content-Type: {TypeOf(document)}\r\nCache-Control: no-store\r\nAccept-Ranges: bytes\r\nX-Naam: {Uri.EscapeDataString(document.LoadedName)}\r\nX-Ai: {(AiForFiles() ? 1 : 0)}\r\nX-Grootte: {document.Length}\r\n{Policy}";
            if (Range(range, document.Length) is not { } part) return (stream, 200, $"Content-Length: {document.Length}\r\n{about}");
            var data = new byte[part.Count];
            using (stream) { stream.Position = part.From; stream.ReadExactly(data); }
            return (new MemoryStream(data, false), 206, $"Content-Length: {part.Count}\r\nContent-Range: bytes {part.From}-{part.From + part.Count - 1}/{document.Length}\r\n{about}");
        }
        var host = new Uri(url).Host;
        bool office = host == OfficeHost;
        if (office ? !path.StartsWith("/office/") && !Shared.Contains(path) : path.StartsWith("/office/")) return (null, 404, "");
        if ((host == PaintHost) != path.StartsWith("/editor/paint/") && !(host == PaintHost && PaintShared.Contains(path))) return (null, 404, "");
        // Alleen bestanden uit onze eigen mappen, nooit erbuiten.
        if (path.StartsWith("/office/"))
        {
            var name = path[8..];
            if (name.Contains('/') || name.Contains('\\')) return (null, 404, "");
            var own = Path.Combine(EditorFolder, "office", name);
            if ((OfficeFile(name) ?? (File.Exists(own) ? own : null)) is not { } found) return (null, 404, "");
            return (new FileStream(found, FileMode.Open, FileAccess.Read, FileShare.Read), 200, $"Content-Type: {Types.GetValueOrDefault(Path.GetExtension(found).ToLowerInvariant(), "application/octet-stream")}\r\n{OfficePolicy}");
        }
        bool editor = path.StartsWith("/editor/");
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(editor ? EditorFolder : Folder)) + Path.DirectorySeparatorChar;
        var file = Path.GetFullPath(Path.Combine(root, (editor ? path[8..] : path.TrimStart('/')).Replace('/', Path.DirectorySeparatorChar)));
        if (!file.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(file)) return (null, 404, "");
        return (new MemoryStream(File.ReadAllBytes(file), false), 200, $"Content-Type: {Types.GetValueOrDefault(Path.GetExtension(file).ToLowerInvariant(), "application/octet-stream")}\r\n{(office ? OfficePolicy : Policy)}");
    }

    /// <summary>Hoogstens 4 MB per keer; de speler vraagt vanzelf het volgende stuk.</summary>
    public static (long From, int Count)? Range(string? header, long length)
    {
        const int Most = 4 << 20;
        if (header is null || !header.StartsWith("bytes=") || length == 0) return null;
        var parts = header[6..].Split(',')[0].Split('-');
        if (parts.Length != 2) return null;
        long from, to;
        if (parts[0].Length == 0) { if (!long.TryParse(parts[1], out long last) || last <= 0) return null; (from, to) = (Math.Max(0, length - last), length - 1); }
        else { if (!long.TryParse(parts[0], out from) || from < 0 || from >= length) return null; to = long.TryParse(parts[1], out long until) ? Math.Min(until, length - 1) : length - 1; }
        return to < from ? null : (from, (int)Math.Min(Most, to - from + 1));
    }

    private static readonly Dictionary<string, string> MediaTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".jfif"] = "image/jpeg", [".png"] = "image/png", [".gif"] = "image/gif", [".webp"] = "image/webp", [".bmp"] = "image/bmp", [".ico"] = "image/x-icon", [".avif"] = "image/avif", [".svg"] = "image/svg+xml",
        [".mp4"] = "video/mp4", [".m4v"] = "video/mp4", [".mov"] = "video/mp4", [".webm"] = "video/webm", [".mkv"] = "video/x-matroska", [".ogv"] = "video/ogg", [".mp3"] = "audio/mpeg", [".m4a"] = "audio/mp4", [".aac"] = "audio/aac", [".ogg"] = "audio/ogg", [".oga"] = "audio/ogg", [".opus"] = "audio/ogg", [".wav"] = "audio/wav", [".flac"] = "audio/flac"
    };
    // Tekst en webpagina's nooit als pagina: anders zou een document op ons eigen adres iets kunnen uitvoeren.
    private static string TypeOf(OpenDocument document) => MediaTypes.GetValueOrDefault(document.Kind == FileKind.Pdf ? ".pdf" : Path.GetExtension(document.LoadedName), "application/octet-stream");

    public static bool IsPdf(byte[] data) => Encoding.ASCII.GetString(data, 0, Math.Min(1024, data.Length)).Contains("%PDF-");

    /// <summary>Schrijft eerst een nieuw bestand en zet het dan op zijn plaats: een storing laat het oude bestand heel.</summary>
    public static void Write(string path, byte[] data)
    {
        var temporary = path + ".freew3-nieuw";
        try
        {
            File.WriteAllBytes(temporary, data);
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

/// <summary>De inhoud van een zip, zonder iets uit te pakken.</summary>
public static class ZipFiles
{
    public const long Most = 4L << 30; // Beschermt tegen een zip die zich eindeloos uitpakt.

    public static byte[] List(OpenDocument document)
    {
        using var zip = new System.IO.Compression.ZipArchive(document.Open());
        return System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(zip.Entries.Select((e, i) => (e, i)).Where(x => x.e.Name.Length > 0).Take(20_000).Select(x => new { naam = x.e.FullName, grootte = x.e.Length, nummer = x.i }));
    }

    public static async Task<StoredFile> TakeAsync(OpenDocument document, int number, FileStore store)
    {
        using var zip = new System.IO.Compression.ZipArchive(document.Open());
        if (number < 0 || number >= zip.Entries.Count) throw new InvalidDataException("That file is not in the archive.");
        var entry = zip.Entries[number];
        await using var data = new Limited(entry.Open(), Math.Min(Most, entry.Length));
        return await store.AddAsync(data, entry.Name, "from " + document.Name);
    }

    private sealed class Limited(Stream inner, long most) : Stream
    {
        private long _read;
        public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken stop = default) => Count(await inner.ReadAsync(buffer, stop));
        private int Count(int read) => (_read += read) > most ? throw new InvalidDataException("The archive contains more than it claims.") : read;
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _read; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
    }
}

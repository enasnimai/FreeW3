using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

/// <summary>Een antwoord van een site dat de browser zou gaan downloaden, herkend voor er iets op schijf komt.</summary>
public sealed record DownloadAnswer(string Url, string Method, int Status, IReadOnlyDictionary<string, string> Headers)
{
    /// <summary>Tot hier leest FreeW3 het antwoord zelf mee, in het tabblad. Groter: apart ophalen, zodat je intussen verder kunt surfen.</summary>
    public const long Small = 100L << 20;

    private string Get(string name) => Headers.GetValueOrDefault(name, "");
    private string Disposition => Get("content-disposition").Trim();
    private string Type => Get("content-type").Split(';')[0].Trim().ToLowerInvariant();

    // Wat de browser zelf toont. Bij twijfel beslist de motor, zoals altijd.
    private static readonly string[] Files = ["application/octet-stream", "application/zip", "application/x-zip-compressed", "application/x-msdownload", "application/x-msi", "application/x-ms-installer", "application/vnd.microsoft.portable-executable", "application/x-dosexec",
        "application/x-7z-compressed", "application/vnd.rar", "application/x-rar-compressed", "application/gzip", "application/x-gzip", "application/x-tar", "application/x-bzip2", "application/x-xz", "application/x-iso9660-image", "application/java-archive",
        "application/msword", "application/vnd.ms-excel", "application/vnd.ms-powerpoint", "application/rtf", "application/epub+zip", "application/x-bittorrent", "application/force-download", "application/x-download", "binary/octet-stream"];

    public bool IsDownload => Status == 200 && Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)
        && (Disposition.StartsWith("attachment", StringComparison.OrdinalIgnoreCase)
            || Disposition.Length == 0 && (Files.Contains(Type) || Type.StartsWith("application/vnd.openxmlformats-") || Type.StartsWith("application/vnd.oasis.opendocument.")));

    /// <summary>0: niet bekend. Ingepakt verstuurd zegt de lengte niets over het bestand zelf.</summary>
    public long Length => Get("content-encoding") is "" or "identity" && long.TryParse(Get("content-length"), out long n) && n > 0 ? n : 0;

    /// <summary>Mag je dit gerust nog eens vragen, en in stukken?</summary>
    public bool Repeatable => Method == "GET" && Length > 0 && Get("accept-ranges").Equals("bytes", StringComparison.OrdinalIgnoreCase) && Mark.Length > 0;

    /// <summary>Een gewone vraag: valt het tabblad weg, dan mag FreeW3 het bestand zelf nog eens vragen.</summary>
    public bool AskAgain => Method == "GET";

    /// <summary>Waaraan je ziet dat het nog hetzelfde bestand is. Een zwakke etag telt niet.</summary>
    public string Mark => Get("etag") is { Length: > 0 } tag && !tag.StartsWith("W/") ? tag : Get("last-modified");

    public string Name
    {
        get
        {
            if (Regex.Match(Disposition, @"filename\*\s*=\s*([\w-]+)'[^']*'([^;]+)", RegexOptions.IgnoreCase) is { Success: true } coded && coded.Groups[1].Value.Equals("utf-8", StringComparison.OrdinalIgnoreCase))
                return FileKinds.CleanName(WebUtility.UrlDecode(coded.Groups[2].Value.Trim().Trim('"').Replace("+", "%2B")));
            if (Regex.Match(Disposition, "filename\\s*=\\s*(?:\"((?:\\\\.|[^\"])*)\"|([^;]+))", RegexOptions.IgnoreCase) is { Success: true } plain)
            {
                var text = (plain.Groups[1].Success ? Regex.Replace(plain.Groups[1].Value, "\\\\([\\\\\"])", "$1") : plain.Groups[2].Value).Trim();
                // Veel servers sturen gewoon utf-8; de motor geeft dat door als losse bytes.
                if (text.Any(c => c > 127) && text.All(c => c < 256)) try { text = new UTF8Encoding(false, true).GetString(Encoding.Latin1.GetBytes(text)); } catch (ArgumentException) { }
                if (text.Contains('%')) text = WebUtility.UrlDecode(text.Replace("+", "%2B"));
                if (text.Length > 0) return FileKinds.CleanName(Path.GetFileName(text.Replace('\\', '/')));
            }
            var last = WebUtility.UrlDecode(new Uri(Url).AbsolutePath.TrimEnd('/').Split('/')[^1].Replace("+", "%2B"));
            return FileKinds.CleanName(last.Length > 0 ? last : "download");
        }
    }
}

/// <summary>Even wachten en weer verder, voor de knop Pause.</summary>
public sealed class PauseGate
{
    private TaskCompletionSource? _wait;
    public void Pause() => _wait ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void Resume() { var wait = _wait; _wait = null; wait?.TrySetResult(); }
    public Task PassAsync(CancellationToken stop) => _wait?.Task.WaitAsync(stop) ?? Task.CompletedTask;
}

/// <summary>Een stroom die alleen vooruit leest.</summary>
public abstract class ForwardStream : Stream
{
    public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken stop) => ReadAsync(buffer.AsMemory(offset, count), stop).AsTask();
    public abstract override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken stop = default);
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>Een gewone stroom, met een knop om even te wachten.</summary>
public sealed class PausableStream(Stream inner, PauseGate gate) : ForwardStream
{
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken stop = default)
    {
        await gate.PassAsync(stop);
        return await inner.ReadAsync(buffer, stop);
    }
    protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
}

/// <summary>Leest een bestand van een server, en gaat na een verbroken verbinding verder waar het gebleven was.</summary>
/// <param name="ask">Maakt een verzoek met dezelfde aanmelding als de browser.</param>
/// <param name="lost">De verbinding is weg en vanzelf lukt het niet meer: wachten tot je op Resume drukt.</param>
public sealed class ResumingStream(HttpClient http, Func<HttpRequestMessage> ask, long length, string mark, PauseGate gate, Action<bool> lost, TimeSpan? rest = null, long from = 0) : ForwardStream
{
    private HttpResponseMessage? _answer;
    private Stream? _body;
    private long _have = from;
    private int _fails;

    /// <summary>De eerste aanvraag, apart: lukt die niet, dan kan de browser het nog op de gewone manier doen.</summary>
    public async Task BeginAsync(CancellationToken stop) => await ConnectAsync(stop);

    private async Task ConnectAsync(CancellationToken stop)
    {
        Drop();
        using var request = ask();
        if (_have > 0) { request.Headers.Range = new RangeHeaderValue(_have, null); request.Headers.TryAddWithoutValidation("If-Range", mark); }
        _answer = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop);
        bool same = _have == 0 ? _answer.StatusCode == HttpStatusCode.OK && _answer.Content.Headers.ContentLength == length
            : _answer.StatusCode == HttpStatusCode.PartialContent && _answer.Content.Headers.ContentRange is { From: { } from, Length: var all } && from == _have && all == length;
        if (!same) { int code = (int)_answer.StatusCode; Drop(); throw code >= 500 ? new IOException($"The server responds with {code}.") : new InvalidDataException("The file changed on the server. Download it again."); }
        _body = await _answer.Content.ReadAsStreamAsync(stop);
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken stop = default)
    {
        while (_have < length)
        {
            await gate.PassAsync(stop);
            try
            {
                if (_body is null) await ConnectAsync(stop);
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(TimeSpan.FromSeconds(60)); // Een dode verbinding meldt zich niet altijd.
                int read = await _body!.ReadAsync(buffer[..(int)Math.Min(buffer.Length, length - _have)], limit.Token);
                if (read > 0) { _have += read; _fails = 0; return read; }
                throw new IOException("The connection was lost.");
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException or OperationCanceledException && !stop.IsCancellationRequested)
            {
                Drop();
                if (++_fails <= 3) { await Task.Delay((rest ?? TimeSpan.FromSeconds(2)) * _fails, stop); continue; }
                _fails = 0;
                gate.Pause();
                lost(true);
                await gate.PassAsync(stop);
                lost(false);
            }
        }
        return 0;
    }

    private void Drop() { _body?.Dispose(); _answer?.Dispose(); (_body, _answer) = (null, null); }
    protected override void Dispose(bool disposing) { if (disposing) Drop(); base.Dispose(disposing); }
}

/// <summary>Leest een antwoord in stukken van de browsermotor.</summary>
/// <param name="next">Het volgende stuk, en of het het laatste is.</param>
public sealed class PiecesStream(Func<CancellationToken, Task<(byte[] Data, bool Last)>> next, PauseGate gate, long length) : ForwardStream
{
    private byte[] _piece = [];
    private int _at;
    private bool _last;
    private long _have;

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken stop = default)
    {
        while (_at == _piece.Length)
        {
            if (_last) return length == 0 || _have == length ? 0 : throw new IOException("The connection was lost before the file was complete.");
            await gate.PassAsync(stop);
            ((_piece, _last), _at) = (await next(stop), 0);
        }
        int count = Math.Min(buffer.Length, _piece.Length - _at);
        _piece.AsMemory(_at, count).CopyTo(buffer);
        (_at, _have) = (_at + count, _have + count);
        return count;
    }
}

/// <summary>Leest eerst uit het tabblad. Valt dat weg, dan komt de rest ergens anders vandaan.</summary>
/// <param name="rest">Geeft de rest: hoeveel er al is, en de hash daarvan.</param>
public sealed class HandoverStream(Stream first, Func<long, byte[], CancellationToken, Task<Stream>> rest) : ForwardStream
{
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private Stream? _rest;
    private long _have;

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken stop = default)
    {
        if (_rest is null)
            try
            {
                int read = await first.ReadAsync(buffer, stop);
                _hash.AppendData(buffer.Span[..read]);
                _have += read;
                return read;
            }
            catch (IOException) when (!stop.IsCancellationRequested) { _rest = await rest(_have, _hash.GetCurrentHash(), stop); }
        return await _rest.ReadAsync(buffer, stop);
    }

    /// <summary>De server kan niet halverwege beginnen: opnieuw vragen, en het begin overslaan als dat nog hetzelfde is.</summary>
    public static async Task<Stream> SkipAsync(HttpClient http, HttpRequestMessage ask, long have, byte[] hash, long length, PauseGate gate, CancellationToken stop)
    {
        var answer = await http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, stop);
        try
        {
            if (answer.StatusCode != HttpStatusCode.OK || length > 0 && answer.Content.Headers.ContentLength != length) throw new IOException("The site gives this file only once. Download it again and leave the page open.");
            var body = await answer.Content.ReadAsStreamAsync(stop);
            using var again = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[1 << 16];
            for (long left = have; left > 0;)
            {
                await gate.PassAsync(stop);
                int read = await body.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, left)), stop);
                if (read == 0) break;
                again.AppendData(buffer, 0, read);
                left -= read;
            }
            if (!again.GetCurrentHash().AsSpan().SequenceEqual(hash)) throw new IOException("The file changed on the server. Download it again.");
            return new Rest(answer, body, gate);
        }
        catch { answer.Dispose(); throw; }
    }

    private sealed class Rest(HttpResponseMessage answer, Stream body, PauseGate gate) : ForwardStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken stop = default) { await gate.PassAsync(stop); return await body.ReadAsync(buffer, stop); }
        protected override void Dispose(bool disposing) { if (disposing) answer.Dispose(); base.Dispose(disposing); }
    }

    protected override void Dispose(bool disposing) { if (disposing) { first.Dispose(); _rest?.Dispose(); _hash.Dispose(); } base.Dispose(disposing); }
}

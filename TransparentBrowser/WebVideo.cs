using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;

namespace TransparentBrowser;

public enum VideoKind { File, Playlist }

/// <summary>Een video die een pagina ophaalde.</summary>
public sealed record FoundVideo(string Url, VideoKind Kind, long Size)
{
    /// <summary>Is dit antwoord een video, en geen los stukje van een stream?</summary>
    public static FoundVideo? From(string url, int status, string type, string length, string range)
    {
        if (status is not (200 or 206) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return null;
        type = type.Split(';')[0].Trim().ToLowerInvariant();
        var end = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
        if (type.Contains("mpegurl") || end == ".m3u8") return new(url, VideoKind.Playlist, 0);
        if (!(type.StartsWith("video/") || type == "application/octet-stream" && end is ".mp4" or ".webm" or ".m4v" or ".mov") || type == "video/mp2t" || end is ".ts" or ".m4s" or ".cmfv" or ".cmfa") return null;
        long size = range.Contains('/') && long.TryParse(range[(range.LastIndexOf('/') + 1)..], out var all) ? all : status == 200 && long.TryParse(length, out var own) ? own : 0;
        return size is > 0 and < 300_000 ? null : new(url, VideoKind.File, size); // Een stukje van een stream is klein.
    }
}

public sealed record StreamVariant(string Url, long Bandwidth, int Height, string Audio)
{
    public override string ToString() => Height > 0 ? $"{Height}p" : Bandwidth > 0 ? $"{Bandwidth / 1000} kbit/s" : "stream";
}

public sealed record StreamPart(Uri Url, long From, long Length);

/// <summary>Een afspeellijst (HLS). Alleen open streams: is er een sleutel nodig, dan weigert FreeW3.</summary>
public static partial class StreamList
{
    [GeneratedRegex("""([A-Z0-9-]+)=("[^"]*"|[^,]*)""")] private static partial Regex Attribute();
    private static Dictionary<string, string> Attributes(string line) => Attribute().Matches(line[(line.IndexOf(':') + 1)..]).GroupBy(m => m.Groups[1].Value).ToDictionary(g => g.Key, g => g.First().Groups[2].Value.Trim('"'));
    private static IEnumerable<string> Lines(string text) => text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);
    public static bool IsList(string text) => text.TrimStart('\uFEFF', ' ', '\r', '\n').StartsWith("#EXTM3U", StringComparison.Ordinal);

    /// <summary>De kwaliteiten, beste eerst. Leeg: dit is zelf al de lijst met stukken.</summary>
    public static List<StreamVariant> Variants(string text, Uri home)
    {
        var sounds = new Dictionary<string, string>();
        foreach (var line in Lines(text).Where(l => l.StartsWith("#EXT-X-MEDIA:")))
            if (Attributes(line) is var a && a.GetValueOrDefault("TYPE") == "AUDIO" && a.GetValueOrDefault("URI") is { Length: > 0 } uri && (a.GetValueOrDefault("DEFAULT") == "YES" || !sounds.ContainsKey(a.GetValueOrDefault("GROUP-ID", "")))) sounds[a.GetValueOrDefault("GROUP-ID", "")] = new Uri(home, uri).AbsoluteUri;
        var found = new List<StreamVariant>();
        Dictionary<string, string>? next = null;
        foreach (var line in Lines(text))
        {
            if (line.StartsWith("#EXT-X-STREAM-INF:")) next = Attributes(line);
            else if (line[0] != '#' && next is { } a)
            {
                long.TryParse(a.GetValueOrDefault("BANDWIDTH"), out long rate);
                int.TryParse(a.GetValueOrDefault("RESOLUTION")?.Split('x').Last(), out int height);
                found.Add(new(new Uri(home, line).AbsoluteUri, rate, height, a.GetValueOrDefault("AUDIO") is { } group ? sounds.GetValueOrDefault(group, "") : ""));
                next = null;
            }
        }
        return found.OrderByDescending(v => v.Height).ThenByDescending(v => v.Bandwidth).DistinctBy(v => v.Height > 0 ? v.Height : v.Bandwidth).ToList();
    }

    /// <summary>Alle stukken op volgorde, met vooraan het begin van een mp4-stream.</summary>
    public static (List<StreamPart> Parts, bool Mp4) Parts(string text, Uri home)
    {
        if (!text.Contains("#EXT-X-ENDLIST")) throw new InvalidDataException("Dit is een live-uitzending. Die kan FreeW3 niet opslaan.");
        var parts = new List<StreamPart>();
        bool mp4 = false;
        long from = 0, length = 0, after = 0;
        string map = "";
        void Range(string text) { var p = text.Split('@'); length = long.Parse(p[0], CultureInfo.InvariantCulture); from = p.Length > 1 ? long.Parse(p[1], CultureInfo.InvariantCulture) : after; }
        foreach (var line in Lines(text))
        {
            if (line.StartsWith("#EXT-X-KEY:") && Attributes(line).GetValueOrDefault("METHOD") != "NONE") throw new InvalidDataException("Deze video is beveiligd. FreeW3 slaat alleen open video's op.");
            else if (line.StartsWith("#EXT-X-BYTERANGE:")) Range(line[17..]);
            else if (line.StartsWith("#EXT-X-MAP:"))
            {
                var a = Attributes(line);
                if (map == line) continue;
                if (map.Length > 0) throw new InvalidDataException("Deze stream bestaat uit losse delen die niet aan elkaar passen, bijvoorbeeld met reclame ertussen.");
                (map, mp4) = (line, true);
                (from, length) = (0, 0);
                if (a.TryGetValue("BYTERANGE", out var range)) Range(range);
                parts.Add(new(new Uri(home, a["URI"]), from, length));
                (from, length) = (0, 0);
            }
            else if (line[0] != '#') { parts.Add(new(new Uri(home, line), from, length)); (after, from, length) = (from + length, 0, 0); }
        }
        if (parts.Count == 0 || parts.Count > 100_000 || parts.Any(p => p.Url.Scheme is not ("http" or "https"))) throw new InvalidDataException("In deze stream zit geen bruikbare video.");
        return (parts, mp4);
    }

    /// <summary>Een bruikbare bestandsnaam uit de titel van de pagina.</summary>
    public static string NameFor(string title, string extension)
    {
        var name = FileKinds.CleanName(title.Trim());
        return (name.Length > 100 ? name[..100].Trim() : name.Length == 0 ? "video" : name) + extension;
    }
}

/// <summary>Leest de stukken van een stream achter elkaar, alsof het één bestand is. Er komt niets op schijf.</summary>
public sealed class PartsStream(HttpClient http, IReadOnlyList<StreamPart> parts, Func<Uri, bool> allowed, Action<int, long> progress, CancellationToken stop) : Stream
{
    private int _next;
    private long _total;
    private MemoryStream _now = new();

    private async Task<bool> LoadAsync()
    {
        if (_next >= parts.Count) return false;
        var part = parts[_next];
        if (!allowed(part.Url)) throw new IOException($"Geweigerd: een stuk van de video staat op {part.Url.Host}.");
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, part.Url);
                if (part.Length > 0) request.Headers.Range = new RangeHeaderValue(part.From, part.From + part.Length - 1);
                using var answer = await http.SendAsync(request, stop).ConfigureAwait(false);
                if (answer.RequestMessage?.RequestUri is { } end && !allowed(end)) throw new IOException($"Geweigerd: een stuk van de video staat op {end.Host}."); // Na een doorverwijzing.
                answer.EnsureSuccessStatusCode();
                var data = await answer.Content.ReadAsByteArrayAsync(stop).ConfigureAwait(false);
                // Een server die het bereik negeert, stuurt alles.
                if (part.Length > 0 && answer.StatusCode == System.Net.HttpStatusCode.OK && data.Length > part.Length) data = data.AsSpan((int)part.From, (int)part.Length).ToArray();
                _now = new MemoryStream(data);
                progress(++_next, _total += data.Length);
                return true;
            }
            catch (HttpRequestException ex) when (attempt < 4) { await Task.Delay(attempt * 700, stop).ConfigureAwait(false); _ = ex; }
        }
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
    {
        while (true)
        {
            int read = _now.Read(buffer.Span);
            if (read > 0 || buffer.Length == 0) return read;
            if (!await LoadAsync().ConfigureAwait(false)) return 0;
        }
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token) => ReadAsync(buffer.AsMemory(offset, count), token).AsTask();
    public override int Read(byte[] buffer, int offset, int count) => Task.Run(() => ReadAsync(buffer, offset, count, stop)).GetAwaiter().GetResult();
    public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

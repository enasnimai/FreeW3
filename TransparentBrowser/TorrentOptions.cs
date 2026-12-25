using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace TransparentBrowser;

/// <summary>Alle instellingen van torrents. Snelheden in kB per seconde; 0 is onbeperkt.</summary>
public sealed class TorrentOptions
{
    public int MaxDown { get; set; }
    public int MaxUp { get; set; }
    public bool Slow { get; set; } // De trage stand, met de hand aangezet.
    public int SlowDown { get; set; } = 500;
    public int SlowUp { get; set; } = 50;
    public bool Planned { get; set; }
    public string PlanFrom { get; set; } = "08:00";
    public string PlanTo { get; set; } = "23:00";
    public int PlanDays { get; set; } = 127; // Eén bit per dag; bit 0 is maandag.
    public bool PlanStops { get; set; }      // Tijdens het plan stilleggen in plaats van vertragen.
    public int MaxDownloads { get; set; } = 5;
    public int MaxSeeds { get; set; } = 3;
    public int MaxConnections { get; set; } = 200;
    public int MaxPerTorrent { get; set; } = 60;
    public int UploadSlots { get; set; } = 8;
    public int Encryption { get; set; } = 1; // 0: maakt niet uit, 1: liefst, 2: altijd.
    public bool Dht { get; set; } = true;
    public bool Exchange { get; set; } = true;
    public bool Listen { get; set; }
    public int Port { get; set; } = 51413;
    public bool Upnp { get; set; }
    public int SeedAfter { get; set; } // 0: stoppen, 1: tot het doel, 2: blijven delen.
    public int SeedRatio { get; set; } = 100; // Procent; 0 telt niet.
    public int SeedMinutes { get; set; } = 0; // 0 telt niet.
    public bool KeepFinished { get; set; }
    public bool Choose { get; set; } = true;
    public bool StartPaused { get; set; }
    public bool StayAwake { get; set; } = true;
    public string ExtraTrackers { get; set; } = "";
    public int CacheMb { get; set; } = 16;
    public bool UseBlocklist { get; set; }
    public string BlocklistUrl { get; set; } = "";
    public List<TorrentFeed> Feeds { get; set; } = new();
    public int FeedMinutes { get; set; } = 30;

    public static bool TryTime(string text, out TimeSpan time) => TimeSpan.TryParseExact(text.Trim(), ["h\\:mm", "hh\\:mm"], null, out time) && time < TimeSpan.FromDays(1);

    /// <summary>Loopt het plan nu? Een plan over middernacht hoort bij de dag waarop het begon.</summary>
    public bool InPlan(DateTime now)
    {
        if (!Planned || !TryTime(PlanFrom, out var from) || !TryTime(PlanTo, out var to)) return false;
        bool On(DateTime day) => (PlanDays >> (((int)day.DayOfWeek + 6) % 7) & 1) == 1;
        var time = now.TimeOfDay;
        if (from == to) return On(now);
        return from < to ? On(now) && time >= from && time < to : On(now) && time >= from || On(now.AddDays(-1)) && time < to;
    }

    public (int Down, int Up, bool Stop) Limits(DateTime now)
    {
        bool plan = InPlan(now);
        return Slow || plan && !PlanStops ? (SlowDown, SlowUp, false) : (MaxDown, MaxUp, plan && PlanStops);
    }

    public static List<string> Trackers(string text) => text.Split((char[])['\r', '\n', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Where(t => Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "udp").Distinct().ToList();
}

public sealed class TorrentFeed
{
    public string Url { get; set; } = "";
    public string Want { get; set; } = "";
    public string Avoid { get; set; } = "";
    public bool Auto { get; set; }
    public string Label { get; set; } = "";
    public List<string> Seen { get; set; } = new();
}

public sealed record FeedItem(string Title, string Link, DateTime When)
{
    public override string ToString() => Title;

    /// <summary>Leest RSS en Atom. Verwijzingen naar andere bestanden in de xml worden nooit gevolgd.</summary>
    public static List<FeedItem> Parse(Stream data)
    {
        using var reader = XmlReader.Create(data, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = 20_000_000 });
        var items = new List<FeedItem>();
        foreach (var item in XDocument.Load(reader).Descendants().Where(e => e.Name.LocalName is "item" or "entry"))
        {
            string Text(string name) => item.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim() ?? "";
            var links = item.Descendants().Where(e => e.Name.LocalName == "magnetURI").Select(e => e.Value.Trim())
                .Concat(item.Elements().Where(e => e.Name.LocalName == "enclosure").Select(e => (string?)e.Attribute("url") ?? ""))
                .Concat(item.Elements().Where(e => e.Name.LocalName == "link").Select(e => (string?)e.Attribute("href") ?? e.Value.Trim())).Append(Text("guid"))
                .Where(l => Uri.TryCreate(l, UriKind.Absolute, out var u) && u.Scheme is "magnet" or "http" or "https").ToList();
            var link = links.FirstOrDefault(l => l.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase)) ?? links.FirstOrDefault();
            var date = Text("pubDate") is { Length: > 0 } p ? p : Text("published") is { Length: > 0 } q ? q : Text("updated");
            if (link is not null && Text("title") is { Length: > 0 } title) items.Add(new(title, link, DateTimeOffset.TryParse(date, System.Globalization.CultureInfo.InvariantCulture, out var when) ? when.LocalDateTime : default));
        }
        return items;
    }

    /// <summary>Alle gevraagde woorden moeten erin staan, en geen enkel ongewenst.</summary>
    public bool Fits(string want, string avoid)
    {
        static string[] Words(string text) => text.Split((char[])[' ', ','], StringSplitOptions.RemoveEmptyEntries);
        return Words(want) is { Length: > 0 } words && (words is ["*"] || words.All(w => Title.Contains(w, StringComparison.OrdinalIgnoreCase))) && !Words(avoid).Any(w => Title.Contains(w, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Een lijst van adressen waarmee je niet wilt verbinden: ipfilter.dat (eMule), P2P-lijsten en gewone adressen of netwerken, ook in gzip of zip.</summary>
public sealed partial class IpFilter
{
    private readonly uint[] _from, _to;
    public int Count => _from.Length;
    private IpFilter(uint[] from, uint[] to) => (_from, _to) = (from, to);

    [GeneratedRegex(@"(\d{1,3}(?:\.\d{1,3}){3})\s*-\s*(\d{1,3}(?:\.\d{1,3}){3})(?:\s*,\s*(\d+))?")] private static partial Regex RangeLine();
    [GeneratedRegex(@"^\s*(\d{1,3}(?:\.\d{1,3}){3})(?:/(\d{1,2}))?\s*(?:[#;].*)?$")] private static partial Regex PlainLine();

    /// <summary>De lijsten vullen aan met nullen: 001.002.003.004. .NET zou dat als octaal lezen.</summary>
    private static uint? Number(string text)
    {
        uint value = 0;
        foreach (var part in text.Split('.')) { if (!uint.TryParse(part, out var n) || n > 255) return null; value = value << 8 | n; }
        return value;
    }

    public static IpFilter Parse(Stream data)
    {
        using var copy = new MemoryStream();
        Copy(data, copy);
        var bytes = copy.ToArray();
        if (bytes is [0x1F, 0x8B, ..]) { using var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress); return Parse(gzip); }
        if (bytes is [0x50, 0x4B, 3, 4, ..]) { using var zip = new ZipArchive(new MemoryStream(bytes)); using var inside = (zip.Entries.FirstOrDefault(e => e.Length > 0) ?? throw new InvalidDataException("Dit zip-bestand is leeg.")).Open(); return Parse(inside); }
        var ranges = new List<(uint From, uint To)>();
        using var reader = new StreamReader(new MemoryStream(bytes), System.Text.Encoding.Latin1);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] is '#' or ';') continue;
            if (RangeLine().Match(line) is { Success: true } r)
            {
                if (r.Groups[3].Success && int.Parse(r.Groups[3].Value) > 127) continue; // In ipfilter.dat betekent dat: toegelaten.
                if (Number(r.Groups[1].Value) is { } a && Number(r.Groups[2].Value) is { } b && a <= b) ranges.Add((a, b));
            }
            else if (PlainLine().Match(line) is { Success: true } p && Number(p.Groups[1].Value) is { } ip)
            {
                int bits = p.Groups[2].Success ? int.Parse(p.Groups[2].Value) : 32;
                if (bits is < 1 or > 32) continue;
                uint mask = uint.MaxValue << (32 - bits);
                ranges.Add((ip & mask, ip | ~mask));
            }
        }
        ranges.Sort();
        var joined = new List<(uint From, uint To)>();
        foreach (var range in ranges)
            if (joined.Count > 0 && range.From <= joined[^1].To) joined[^1] = (joined[^1].From, Math.Max(joined[^1].To, range.To)); else joined.Add(range);
        return joined.Count == 0 ? throw new InvalidDataException("Hier staan geen IP-adressen in.") : new([.. joined.Select(j => j.From)], [.. joined.Select(j => j.To)]);
    }

    private static void Copy(Stream from, MemoryStream to)
    {
        var buffer = new byte[81920];
        for (int n; (n = from.Read(buffer)) > 0;) { to.Write(buffer, 0, n); if (to.Length > 200_000_000) throw new InvalidDataException("Deze lijst is te groot."); }
    }

    public bool Blocks(string host)
    {
        if (!IPAddress.TryParse(host.Trim('[', ']'), out var ip)) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        uint value = BinaryPrimitives.ReadUInt32BigEndian(ip.GetAddressBytes());
        int at = Array.BinarySearch(_from, value);
        if (at < 0) at = ~at - 1;
        return at >= 0 && value <= _to[at];
    }
}

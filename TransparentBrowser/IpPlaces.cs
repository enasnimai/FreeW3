using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;

namespace TransparentBrowser;

/// <summary>Land en provider bij een IP-adres, uit de gratis Lite-bestanden van DB-IP (CC BY 4.0). Opzoeken gebeurt volledig op deze pc.</summary>
public sealed class IpPlaces
{
    public const string Credit = "IP-gegevens van DB-IP (db-ip.com), licentie CC BY 4.0";
    private static readonly string[] Kinds = ["country", "asn"];
    private readonly Table _countries, _providers;
    public DateTime Date { get; private init; }

    private IpPlaces(Table countries, Table providers) => (_countries, _providers) = (countries, providers);

    /// <summary>Bijvoorbeeld "BE · Proximus NV", of leeg.</summary>
    public string Describe(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (Subnet.IsPrivate(ip)) return "lokaal netwerk";
        return string.Join(" · ", new[] { Country(ip), Provider(ip) }.Where(x => x.Length > 0));
    }

    public string Country(IPAddress ip) => _countries.Find(ip) is { Length: > 0 } code && code != "ZZ" ? code : "";
    public string Provider(IPAddress ip) => _providers.Find(ip);

    public static string CountryName(string code)
    {
        try { return code.Length == 2 ? new RegionInfo(code).DisplayName : code; }
        catch (ArgumentException) { return code; }
    }

    private static string FileOf(string folder, string kind) => Path.Combine(folder, $"dbip-{kind}-lite.csv.gz");
    public static bool HasFiles(string folder) => Kinds.All(k => File.Exists(FileOf(folder, k)));
    public static bool NeedsDownload(string folder) => Kinds.Any(k => !File.Exists(FileOf(folder, k)) || DateTime.UtcNow - File.GetLastWriteTimeUtc(FileOf(folder, k)) > TimeSpan.FromDays(35));

    public static async Task DownloadAsync(string folder, HttpClient http, Action<string> log, CancellationToken stop)
    {
        Directory.CreateDirectory(folder);
        foreach (var kind in Kinds)
        {
            HttpResponseMessage? response = null;
            // In de eerste dagen van een maand kan het nieuwe bestand nog ontbreken.
            foreach (int back in (int[])[0, 1])
            {
                var url = $"https://download.db-ip.com/free/dbip-{kind}-lite-{DateTime.UtcNow.AddMonths(-back):yyyy-MM}.csv.gz";
                log($"GET     {url}");
                response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stop);
                if (response.StatusCode != HttpStatusCode.NotFound) break;
            }
            using (response!.EnsureSuccessStatusCode())
            await using (var target = File.Create(FileOf(folder, kind) + ".tmp"))
                await response.Content.CopyToAsync(target, stop);
            File.Move(FileOf(folder, kind) + ".tmp", FileOf(folder, kind), overwrite: true);
        }
    }

    public static IpPlaces Load(string folder)
    {
        Table Read(string kind)
        {
            using var file = File.OpenRead(FileOf(folder, kind));
            using var reader = new StreamReader(new GZipStream(file, CompressionMode.Decompress));
            return Table.Read(reader);
        }
        try { return new(Read("country"), Read("asn")) { Date = File.GetLastWriteTime(FileOf(folder, "country")) }; }
        catch (InvalidDataException)
        {
            foreach (var kind in Kinds) File.Delete(FileOf(folder, kind)); // Kapot: volgende keer opnieuw ophalen.
            throw;
        }
    }

    public static IpPlaces Parse(string countries, string providers) => new(Table.Read(new StringReader(countries)), Table.Read(new StringReader(providers)));

    /// <summary>Gesorteerde reeksen, IPv4 en IPv6 apart. De laatste kolom is de tekst.</summary>
    private sealed class Table
    {
        private readonly List<uint> _start4 = [], _end4 = [];
        private readonly List<UInt128> _start6 = [], _end6 = [];
        private readonly List<string> _text4 = [], _text6 = [];

        public static Table Read(TextReader reader)
        {
            var table = new Table();
            var known = new Dictionary<string, string>();
            while (reader.ReadLine() is { } line)
            {
                int a = line.IndexOf(','), b = a < 0 ? -1 : line.IndexOf(',', a + 1);
                if (b < 0 || !IPAddress.TryParse(line.AsSpan(0, a).Trim('"'), out var from) || !IPAddress.TryParse(line.AsSpan(a + 1, b - a - 1).Trim('"'), out var to)) continue;
                var text = line[(b + 1)..];
                if (text.IndexOf(',') is >= 0 and var c && text.AsSpan(0, c).Trim('"').IndexOfAnyExceptInRange('0', '9') < 0) text = text[(c + 1)..]; // AS-nummer overslaan.
                text = text.Trim('"').Replace("\"\"", "\"");
                if (!known.TryGetValue(text, out var shared)) known[text] = shared = text;
                if (from.GetAddressBytes().Length == 4) { table._start4.Add((uint)Subnet.Number(from)); table._end4.Add((uint)Subnet.Number(to)); table._text4.Add(shared); }
                else { table._start6.Add(Subnet.Number(from)); table._end6.Add(Subnet.Number(to)); table._text6.Add(shared); }
            }
            if (table._start4.Count == 0) throw new InvalidDataException("Het bestand van DB-IP is niet leesbaar.");
            return table;
        }

        public string Find(IPAddress ip) => ip.GetAddressBytes().Length == 4
            ? Find(_start4, _end4, _text4, (uint)Subnet.Number(ip)) : Find(_start6, _end6, _text6, Subnet.Number(ip));

        private static string Find<T>(List<T> start, List<T> end, List<string> text, T value) where T : IComparable<T>
        {
            int i = start.BinarySearch(value);
            if (i < 0) i = ~i - 1;
            return i >= 0 && value.CompareTo(end[i]) <= 0 ? text[i] : "";
        }
    }
}

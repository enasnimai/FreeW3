using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace TransparentBrowser;

public sealed record DnsRecord(string Name, string Type, uint Ttl, string Data);
public sealed record DnsAnswer(string Status, bool Verified, IReadOnlyList<DnsRecord> Records);

/// <summary>Stelt een DNS-vraag rechtstreeks aan een gekozen server; Windows kan dat niet per server.</summary>
public static class DnsQuery
{
    private static readonly Dictionary<string, ushort> Types = new()
    {
        ["A"] = 1, ["NS"] = 2, ["CNAME"] = 5, ["SOA"] = 6, ["PTR"] = 12, ["MX"] = 15, ["TXT"] = 16, ["AAAA"] = 28, ["SRV"] = 33, ["DS"] = 43, ["HTTPS"] = 65, ["CAA"] = 257
    };
    public static readonly string[] TypeNames = ["A", "AAAA", "MX", "NS", "TXT", "CNAME", "SOA", "CAA", "SRV", "PTR"];

    public static IReadOnlyList<IPAddress> SystemServers() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
        .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Count)
        .SelectMany(n => n.GetIPProperties().DnsAddresses).Where(a => !a.IsIPv6SiteLocal).Distinct().ToList();

    /// <summary>Voor PTR mag je gewoon het IP-adres geven.</summary>
    public static string ReverseName(IPAddress ip)
    {
        var bytes = ip.GetAddressBytes();
        return bytes.Length == 4 ? string.Join('.', bytes.Reverse()) + ".in-addr.arpa"
            : string.Join('.', bytes.Reverse().SelectMany(b => new[] { (b & 15).ToString("x"), (b >> 4).ToString("x") })) + ".ip6.arpa";
    }

    public static async Task<DnsAnswer> AskAsync(IPAddress server, string name, string type, TimeSpan timeout, CancellationToken stop)
    {
        ushort id = (ushort)RandomNumberGenerator.GetInt32(65536);
        var question = Build(id, name, Types[type]);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(timeout);
        try
        {
            using (var udp = new Socket(server.AddressFamily, SocketType.Dgram, ProtocolType.Udp))
            {
                await udp.ConnectAsync(new IPEndPoint(server, 53), limit.Token); // Verbonden: antwoorden van een ander adres tellen niet.
                await udp.SendAsync(question, limit.Token);
                var buffer = new byte[4096];
                while (true)
                {
                    int length = await udp.ReceiveAsync(buffer, limit.Token);
                    if (length < 12 || BinaryPrimitives.ReadUInt16BigEndian(buffer) != id) continue;
                    if ((buffer[2] & 2) == 0) return Parse(buffer.AsSpan(0, length));
                    break; // Te lang voor UDP: opnieuw via TCP.
                }
            }
            using var tcp = new TcpClient(server.AddressFamily);
            await tcp.ConnectAsync(server, 53, limit.Token);
            var stream = tcp.GetStream();
            var size = new byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(size, (ushort)question.Length);
            await stream.WriteAsync((byte[])[.. size, .. question], limit.Token);
            await stream.ReadExactlyAsync(size, limit.Token);
            var answer = new byte[BinaryPrimitives.ReadUInt16BigEndian(size)];
            await stream.ReadExactlyAsync(answer, limit.Token);
            return Parse(answer);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new TimeoutException("geen antwoord"); }
        catch (SocketException) { throw new IOException("niet bereikbaar"); }
    }

    public static byte[] Build(ushort id, string name, ushort type)
    {
        var m = new List<byte> { (byte)(id >> 8), (byte)id, 1, 0x20, 0, 1, 0, 0, 0, 0, 0, 1 }; // Recursie, en vraag of DNSSEC klopte.
        foreach (var label in name.TrimEnd('.').Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var bytes = Encoding.ASCII.GetBytes(label);
            if (bytes.Length > 63) throw new FormatException("Een deel van de naam is te lang.");
            m.Add((byte)bytes.Length);
            m.AddRange(bytes);
        }
        m.AddRange([0, (byte)(type >> 8), (byte)type, 0, 1]);
        m.AddRange([0, 0, 41, 4, 0xD0, 0, 0, 0, 0, 0, 0]); // EDNS: antwoorden tot 1232 bytes.
        return m.ToArray();
    }

    public static DnsAnswer Parse(ReadOnlySpan<byte> m)
    {
        try
        {
            int code = m[3] & 15, at = 12;
            for (int i = BinaryPrimitives.ReadUInt16BigEndian(m[4..]); i > 0; i--) { ReadName(m, ref at); at += 4; }
            var records = new List<DnsRecord>();
            for (int i = BinaryPrimitives.ReadUInt16BigEndian(m[6..]); i > 0; i--)
            {
                var name = ReadName(m, ref at);
                ushort type = BinaryPrimitives.ReadUInt16BigEndian(m[at..]);
                uint ttl = BinaryPrimitives.ReadUInt32BigEndian(m[(at + 4)..]);
                int length = BinaryPrimitives.ReadUInt16BigEndian(m[(at + 8)..]);
                at += 10;
                var label = Types.FirstOrDefault(t => t.Value == type).Key ?? $"TYPE{type}";
                records.Add(new(name, label, ttl, Data(m, at, length, type)));
                at += length;
            }
            var status = code switch { 0 => "", 1 => "foute vraag", 2 => "fout bij de server", 3 => "bestaat niet", 5 => "geweigerd", _ => $"fout {code}" };
            return new(status, (m[3] & 0x20) != 0, records);
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException) { throw new IOException("onleesbaar antwoord"); }
    }

    private static string Data(ReadOnlySpan<byte> m, int at, int length, ushort type)
    {
        var d = m.Slice(at, length);
        switch (type)
        {
            case 1 or 28: return new IPAddress(d).ToString();
            case 2 or 5 or 12: return ReadName(m, ref at);
            case 15: { int p = at + 2; return $"{BinaryPrimitives.ReadUInt16BigEndian(d)} {ReadName(m, ref p)}"; }
            case 33: { int p = at + 6; return $"{BinaryPrimitives.ReadUInt16BigEndian(d)} {BinaryPrimitives.ReadUInt16BigEndian(d[2..])} poort {BinaryPrimitives.ReadUInt16BigEndian(d[4..])} {ReadName(m, ref p)}"; }
            case 6: { int p = at; var main = ReadName(m, ref p); return $"{main} {ReadName(m, ref p)} serienummer {BinaryPrimitives.ReadUInt32BigEndian(m[p..])}"; }
            case 257: { int tag = d[1]; return $"{Text(d.Slice(2, tag))} {Text(d[(2 + tag)..])}"; }
            case 16:
                var text = new StringBuilder();
                for (int i = 0; i < d.Length; i += d[i] + 1) text.Append(Text(d.Slice(i + 1, d[i])));
                return text.ToString();
            default: return Convert.ToHexString(d);
        }
    }

    // Stuurtekens uit een antwoord horen niet op het scherm.
    private static string Text(ReadOnlySpan<byte> bytes) => string.Concat(Encoding.UTF8.GetString(bytes).Select(c => char.IsControl(c) ? '·' : c));

    private static string ReadName(ReadOnlySpan<byte> m, ref int at)
    {
        var name = new StringBuilder();
        int p = at, jumps = 0;
        bool jumped = false;
        while (true)
        {
            int length = m[p++];
            if (length == 0) break;
            if ((length & 0xC0) == 0xC0)
            {
                if (++jumps > 20) throw new IOException("onleesbaar antwoord"); // Een kwaadwillig antwoord kan in een kring verwijzen.
                int target = (length & 0x3F) << 8 | m[p++];
                if (!jumped) at = p;
                jumped = true;
                p = target;
                continue;
            }
            if (name.Length > 0) name.Append('.');
            name.Append(Text(m.Slice(p, length)));
            p += length;
        }
        if (!jumped) at = p;
        return name.Length == 0 ? "." : name.ToString();
    }
}

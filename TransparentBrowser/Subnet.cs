using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Numerics;

namespace TransparentBrowser;

/// <summary>Een IPv4- of IPv6-netwerk, zoals 192.168.1.0/24.</summary>
public sealed record Subnet(IPAddress Address, int Prefix)
{
    public bool IsV4 => Address.AddressFamily == AddressFamily.InterNetwork;
    private int Bits => IsV4 ? 32 : 128;
    private UInt128 HostMask => Prefix == Bits ? 0 : (IsV4 ? uint.MaxValue : UInt128.MaxValue) >> Prefix;

    public IPAddress First => From(Number(Address) & ~HostMask);
    public IPAddress Last => From(Number(Address) | HostMask);
    public BigInteger Size => BigInteger.One << (Bits - Prefix);
    public IPAddress Mask => From((IsV4 ? uint.MaxValue : UInt128.MaxValue) & ~HostMask);
    public IPAddress Wildcard => From(HostMask);

    /// <summary>Toestellen: zonder netwerk- en broadcastadres, behalve bij /31 en /32.</summary>
    public (IPAddress First, IPAddress Last) Hosts => IsV4 && Prefix < 31 ? (Next(First, 1), Next(Last, -1)) : (First, Last);

    public IEnumerable<IPAddress> AllHosts()
    {
        var (first, last) = Hosts;
        for (var n = Number(first); n <= Number(last); n++) yield return From(n);
    }

    public static Subnet Parse(string text)
    {
        var parts = text.Split([' ', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is 1 or 2 && IPAddress.TryParse(parts[0], out var ip) && (ip.AddressFamily == AddressFamily.InterNetworkV6 || parts[0].Count(c => c == '.') == 3))
        {
            ip = new IPAddress(ip.GetAddressBytes()); // Zonder zone-aanduiding.
            int bits = ip.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
            if (parts.Length == 1) return new(ip, bits == 32 ? 24 : 64);
            if (int.TryParse(parts[1], out int prefix) && prefix >= 0 && prefix <= bits) return new(ip, prefix);
            if (bits == 32 && parts[1].Count(c => c == '.') == 3 && IPAddress.TryParse(parts[1], out var mask))
            {
                uint value = (uint)Number(mask);
                int ones = BitOperations.PopCount(value);
                if (ones == 32 || value == ~(uint.MaxValue >> ones)) return new(ip, ones);
            }
        }
        throw new FormatException("Gebruik bijvoorbeeld 192.168.1.20/24, 10.0.0.1 255.255.0.0 of 2001:db8::1/48.");
    }

    public static bool IsPrivate(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal) return true;
        var b = ip.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || b[0] == 172 && b[1] is >= 16 and < 32 || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254);
    }

    public static UInt128 Number(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return b.Length == 4 ? BinaryPrimitives.ReadUInt32BigEndian(b) : BinaryPrimitives.ReadUInt128BigEndian(b);
    }

    private IPAddress From(UInt128 n)
    {
        var b = new byte[IsV4 ? 4 : 16];
        if (IsV4) BinaryPrimitives.WriteUInt32BigEndian(b, (uint)(n & uint.MaxValue)); else BinaryPrimitives.WriteUInt128BigEndian(b, n);
        return new IPAddress(b);
    }

    private IPAddress Next(IPAddress ip, int step) => From(step > 0 ? Number(ip) + 1 : Number(ip) - 1);
}

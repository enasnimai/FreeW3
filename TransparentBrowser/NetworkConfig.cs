using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace TransparentBrowser;

public enum MacMode { Keep, Original, Random, Fixed }

/// <summary>Een gevraagde wijziging aan een Windows-netwerkadapter. Bevat geen Windows-aanroepen, zodat de controle testbaar is.</summary>
public sealed record NetworkChange
{
    public string AdapterId { get; init; } = "";
    public bool Dhcp { get; init; } = true;
    public string Address { get; init; } = "";
    public string Mask { get; init; } = "";
    public string Gateway { get; init; } = "";
    public bool AutoDns { get; init; } = true;
    public string Dns1 { get; init; } = "";
    public string Dns2 { get; init; } = "";
    public MacMode Mac { get; init; }
    public string MacAddress { get; init; } = "";
    public bool RandomMacAtBoot { get; init; }

    /// <returns>Een foutmelding, of null als alles klopt.</returns>
    public string? Validate()
    {
        if (!Guid.TryParse(AdapterId, out _)) return "Kies een netwerkadapter.";
        if (!Dhcp)
        {
            if (ParseIPv4(Address) is not { } address || address >> 24 is 0 or 127 or >= 224) return "Het IP-adres klopt niet.";
            if (ParseIPv4(Mask) is not { } mask || mask is 0 or uint.MaxValue || (~mask & (~mask + 1)) != 0)
                return "Het subnetmasker klopt niet. Meestal is het 255.255.255.0.";
            if (Gateway.Length > 0)
            {
                if (ParseIPv4(Gateway) is not { } gateway) return "De gateway klopt niet.";
                if ((gateway & mask) != (address & mask)) return "De gateway ligt niet in hetzelfde netwerk als het IP-adres.";
                if (gateway == address) return "De gateway mag niet hetzelfde zijn als het IP-adres.";
            }
            if (AutoDns) return "Met een vast IP-adres moet je ook een DNS-server invullen.";
        }
        if (!AutoDns)
        {
            if (ParseIPv4(Dns1) is null) return "De eerste DNS-server klopt niet.";
            if (Dns2.Length > 0 && ParseIPv4(Dns2) is null) return "De tweede DNS-server klopt niet.";
        }
        if (Mac == MacMode.Fixed && NormalizeMac(MacAddress) is null)
            return "Het MAC-adres klopt niet. Gebruik 12 hexadecimale tekens met als tweede teken 2, 6, A of E, bijvoorbeeld 02-1A-2B-3C-4D-5E.";
        return null;
    }

    private static uint? ParseIPv4(string text)
    {
        // IPAddress.Parse aanvaardt ook "1" of "10.1"; hier zijn vier delen verplicht.
        if (text.Split('.').Length != 4 || !IPAddress.TryParse(text, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork) return null;
        var b = ip.GetAddressBytes();
        return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    }

    /// <summary>02-1a-2b-3c-4d-5e → 021A2B3C4D5E. Alleen lokaal beheerde adressen: die botsen nooit met een echte fabrikant.</summary>
    public static string? NormalizeMac(string text)
    {
        var hex = text.Trim().Replace("-", "").Replace(":", "").ToUpperInvariant();
        return hex.Length == 12 && hex.All(char.IsAsciiHexDigit) && (Convert.ToByte(hex[..2], 16) & 3) == 2 ? hex : null;
    }

    public static string RandomMac()
    {
        var bytes = RandomNumberGenerator.GetBytes(6);
        bytes[0] = (byte)(bytes[0] & 0xFC | 0x02);
        return Convert.ToHexString(bytes);
    }

    public static string FormatMac(string hex) => string.Join('-', hex.Chunk(2).Select(c => new string(c)));
}

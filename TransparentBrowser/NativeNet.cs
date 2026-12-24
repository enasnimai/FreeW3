using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;

namespace TransparentBrowser;

public sealed record Connection(string Program, int Pid, string Protocol, IPEndPoint Local, IPEndPoint? Remote, string State);
public sealed record WifiNetwork(string Name, string Bssid, int Signal, int Rssi, int Frequency, string Security);

/// <summary>Netwerkgegevens die alleen Windows zelf kan geven.</summary>
public static class NativeNet
{
    // ---- Verbindingen per programma ----

    [DllImport("iphlpapi.dll")] private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sort, int family, int kind, uint reserved);
    [DllImport("iphlpapi.dll")] private static extern uint GetExtendedUdpTable(IntPtr table, ref int size, bool sort, int family, int kind, uint reserved);

    private static readonly string[] States = ["", "gesloten", "luistert", "verbinden", "verbinden", "verbonden", "sluit", "sluit", "sluit", "sluit", "sluit", "sluit", "gesloten"];

    public static List<Connection> Connections()
    {
        var names = new Dictionary<int, string>();
        string Name(int pid)
        {
            if (names.TryGetValue(pid, out var known)) return known;
            string name;
            try { name = pid is 0 or 4 ? "Windows" : Process.GetProcessById(pid).ProcessName; }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { name = "(gestopt)"; }
            return names[pid] = name;
        }
        var list = new List<Connection>();
        foreach (var (tcp, v6) in ((bool, bool)[])[(true, false), (true, true), (false, false), (false, true)])
        {
            var data = Table(tcp, v6 ? 23 : 2);
            int width = (tcp, v6) switch { (true, false) => 24, (true, true) => 56, (false, false) => 12, _ => 28 };
            int rows = data.Length < 4 ? 0 : BitConverter.ToInt32(data);
            for (int i = 0; i < rows && 4 + (i + 1) * width <= data.Length; i++)
            {
                var r = data.AsSpan(4 + i * width, width);
                IPEndPoint End(ReadOnlySpan<byte> x, int address, int port) => new(new IPAddress(x.Slice(address, v6 ? 16 : 4)), BinaryPrimitives.ReadUInt16BigEndian(x[port..]));
                int pid = BitConverter.ToInt32(r[^4..]);
                if (!tcp) { list.Add(new(Name(pid), pid, "UDP", End(r, 0, v6 ? 20 : 4), null, "")); continue; }
                int state = BitConverter.ToInt32(v6 ? r[48..] : r);
                var remote = v6 ? End(r, 24, 44) : End(r, 12, 16);
                list.Add(new(Name(pid), pid, "TCP", v6 ? End(r, 0, 20) : End(r, 4, 8), state == 2 ? null : remote, States[Math.Clamp(state, 0, 12)]));
            }
        }
        return list;
    }

    private static byte[] Table(bool tcp, int family)
    {
        int size = 0;
        uint Call(IntPtr p, ref int s) => tcp ? GetExtendedTcpTable(p, ref s, true, family, 5, 0) : GetExtendedUdpTable(p, ref s, true, family, 1, 0);
        Call(IntPtr.Zero, ref size);
        for (int attempt = 0; attempt < 5; attempt++)
        {
            size += 4096; // Er kunnen intussen verbindingen bijgekomen zijn.
            var memory = Marshal.AllocHGlobal(size);
            try
            {
                if (Call(memory, ref size) != 0) continue;
                var data = new byte[size];
                Marshal.Copy(memory, data, 0, size);
                return data;
            }
            finally { Marshal.FreeHGlobal(memory); }
        }
        return [];
    }

    // ---- MAC-adres van een toestel in hetzelfde netwerk ----

    [DllImport("iphlpapi.dll")] private static extern int SendARP(uint target, uint source, byte[] mac, ref int length);

    public static string? MacOf(IPAddress ip)
    {
        var mac = new byte[6];
        int length = 6;
        return SendARP(BitConverter.ToUInt32(ip.GetAddressBytes()), 0, mac, ref length) == 0 && length == 6 ? Convert.ToHexString(mac) : null;
    }

    // ---- Wifi ----

    [DllImport("wlanapi.dll")] private static extern int WlanOpenHandle(uint version, IntPtr reserved, out uint negotiated, out IntPtr handle);
    [DllImport("wlanapi.dll")] private static extern int WlanCloseHandle(IntPtr handle, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern int WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll")] private static extern int WlanScan(IntPtr handle, ref Guid adapter, IntPtr ssid, IntPtr ie, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern int WlanGetNetworkBssList(IntPtr handle, ref Guid adapter, IntPtr ssid, int type, bool security, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll")] private static extern void WlanFreeMemory(IntPtr memory);

    public static async Task<List<WifiNetwork>> WifiAsync(CancellationToken stop)
    {
        int code;
        IntPtr handle;
        try { code = WlanOpenHandle(2, IntPtr.Zero, out _, out handle); }
        catch (DllNotFoundException) { code = 1; handle = IntPtr.Zero; }
        if (code != 0) throw new IOException("Deze pc heeft geen wifi, of de wifi-dienst van Windows draait niet.");
        try
        {
            Check(WlanEnumInterfaces(handle, IntPtr.Zero, out var adapters));
            var ids = new List<Guid>();
            for (int i = 0, n = Marshal.ReadInt32(adapters); i < n; i++) ids.Add(Marshal.PtrToStructure<Guid>(adapters + 8 + i * 532));
            WlanFreeMemory(adapters);
            if (ids.Count == 0) throw new IOException("Deze pc heeft geen wifi-adapter.");
            foreach (var id in ids) { var adapter = id; WlanScan(handle, ref adapter, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); }
            await Task.Delay(4000, stop); // Zo lang mag een scan volgens Windows duren.
            var found = new List<WifiNetwork>();
            foreach (var id in ids)
            {
                var adapter = id;
                Check(WlanGetNetworkBssList(handle, ref adapter, IntPtr.Zero, 3, false, IntPtr.Zero, out var list));
                var data = new byte[Marshal.ReadInt32(list)];
                Marshal.Copy(list, data, 0, data.Length);
                WlanFreeMemory(list);
                found.AddRange(ParseBssList(data));
            }
            return found.OrderByDescending(w => w.Rssi).ToList();
        }
        finally { WlanCloseHandle(handle, IntPtr.Zero); }

        static void Check(int code)
        {
            if (code == 5) throw new IOException("Windows geeft de wifi-lijst pas vrij als Locatie aan staat: Instellingen → Privacy en beveiliging → Locatie, ook voor bureaublad-apps.");
            if (code != 0) throw new IOException($"Windows geeft de wifi-lijst niet (fout {code}).");
        }
    }

    /// <summary>WLAN_BSS_LIST: een kop van 8 bytes en dan regels van 360 bytes.</summary>
    public static List<WifiNetwork> ParseBssList(ReadOnlySpan<byte> data)
    {
        var found = new List<WifiNetwork>();
        int count = BitConverter.ToInt32(data[4..]);
        for (int i = 0; i < count && 8 + (i + 1) * 360 <= data.Length; i++)
        {
            int start = 8 + i * 360;
            var e = data.Slice(start, 360);
            var name = Encoding.UTF8.GetString(e.Slice(4, Math.Clamp(BitConverter.ToInt32(e), 0, 32))).TrimEnd('\0');
            int offset = BitConverter.ToInt32(e[352..]), size = BitConverter.ToInt32(e[356..]);
            var elements = offset >= 0 && size >= 0 && (long)start + offset + size <= data.Length ? data.Slice(start + offset, size) : default;
            bool secret = (BitConverter.ToUInt16(e[88..]) & 0x10) != 0;
            found.Add(new(name, string.Join(':', e.Slice(40, 6).ToArray().Select(b => b.ToString("X2"))), BitConverter.ToInt32(e[60..]),
                BitConverter.ToInt32(e[56..]), BitConverter.ToInt32(e[92..]) / 1000, Security(elements, secret)));
        }
        return found;
    }

    private static string Security(ReadOnlySpan<byte> elements, bool secret)
    {
        bool wpa1 = false;
        while (elements.Length >= 2 && elements.Length >= 2 + elements[1])
        {
            var body = elements.Slice(2, elements[1]);
            if (elements[0] == 48 && body.Length >= 8)
            {
                int pairs = BitConverter.ToUInt16(body[6..]), at = 8 + pairs * 4;
                if (at + 2 <= body.Length)
                {
                    var kinds = new HashSet<int>();
                    for (int i = 0, n = BitConverter.ToUInt16(body[at..]); i < n && at + 6 + i * 4 <= body.Length; i++) kinds.Add(body[at + 5 + i * 4]);
                    bool wpa3 = kinds.Overlaps([8, 9, 24, 25]), wpa2 = kinds.Overlaps([1, 2, 3, 4, 5, 6]);
                    return kinds.Contains(18) ? "open, wel versleuteld (OWE)" : wpa3 && wpa2 ? "WPA2/WPA3" : wpa3 ? "WPA3" : "WPA2";
                }
            }
            if (elements[0] == 221 && body.Length >= 4 && body[..4].SequenceEqual((byte[])[0, 0x50, 0xF2, 1])) wpa1 = true;
            elements = elements[(2 + elements[1])..];
        }
        return wpa1 ? "WPA (verouderd)" : secret ? "WEP (onveilig)" : "open";
    }

    public static string Channel(int mhz) => mhz switch
    {
        2484 => "14 (2,4 GHz)",
        >= 2412 and <= 2472 => $"{(mhz - 2407) / 5} (2,4 GHz)",
        >= 5955 => $"{(mhz - 5950) / 5} (6 GHz)",
        >= 5000 => $"{(mhz - 5000) / 5} (5 GHz)",
        _ => $"{mhz} MHz"
    };
}

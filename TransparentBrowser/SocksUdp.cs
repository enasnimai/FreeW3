using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace TransparentBrowser;

/// <summary>
/// Losse UDP-pakketjes door de VPN (SOCKS5, UDP ASSOCIATE). Namen worden aan het andere eind opgezocht, dus er vertrekt niets buiten de tunnel.
/// wireproxy houdt per bestemming een buffer vast tot dit sluit: gebruik er daarom telkens kort een nieuwe.
/// </summary>
public sealed class SocksUdp : IDisposable
{
    private readonly Socket _control, _data;

    private SocksUdp(Socket control, Socket data) => (_control, _data) = (control, data);

    public static async Task<SocksUdp> OpenAsync(VpnRoute route, CancellationToken stop)
    {
        if (route.Scheme != "socks5") throw new IOException("This type of proxy cannot carry UDP.");
        var control = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        Socket? data = null;
        try
        {
            await control.ConnectAsync(route.Host, route.Port, stop);
            var there = ((IPEndPoint)control.RemoteEndPoint!).Address;
            if (there.IsIPv4MappedToIPv6) there = there.MapToIPv4();
            data = new Socket(there.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            var here = ((IPEndPoint)control.LocalEndPoint!).Address;
            data.Bind(new IPEndPoint(here.IsIPv4MappedToIPv6 ? here.MapToIPv4() : here, 0));
            await Socks.SendAsync(control, [5, 1, 0], stop);
            if (await Socks.ReadAsync(control, 2, stop) is not [5, 0]) throw new IOException("The VPN refuses the connection.");
            // Wij zeggen vanwaar we sturen: niemand anders mag dit doorgeefluik gebruiken.
            var mine = (IPEndPoint)data.LocalEndPoint!;
            await Socks.SendAsync(control, [5, 3, 0, .. Head(mine.Address.ToString(), mine.Port)], stop);
            var answer = await Socks.ReadAsync(control, 4, stop);
            if (answer[0] != 5 || answer[1] != 0) throw new IOException($"The VPN does not carry UDP (code {answer[1]}).");
            var rest = await Socks.ReadAsync(control, (answer[3] switch { 1 => 4, 4 => 16, _ => throw new IOException("Unexpected answer from the VPN.") }) + 2, stop);
            var relay = new IPAddress(rest.AsSpan(0, rest.Length - 2));
            if (relay.IsIPv4MappedToIPv6) relay = relay.MapToIPv4();
            if (relay.Equals(IPAddress.Any) || relay.Equals(IPAddress.IPv6Any)) relay = there;
            await data.ConnectAsync(new IPEndPoint(relay, rest[^2] << 8 | rest[^1]), stop);
            return new SocksUdp(control, data);
        }
        catch { control.Dispose(); data?.Dispose(); throw; }
    }

    private static byte[] Head(string host, int port)
    {
        byte[] target = IPAddress.TryParse(host.Trim('[', ']'), out var ip) ? [ip.AddressFamily == AddressFamily.InterNetwork ? (byte)1 : (byte)4, .. ip.GetAddressBytes()] : Socks.Name(host);
        return [.. target, (byte)(port >> 8), (byte)port];
    }

    public async Task SendAsync(string host, int port, ReadOnlyMemory<byte> message, CancellationToken stop)
    {
        byte[] packet = [0, 0, 0, .. Head(host, port), .. message.Span];
        await _data.SendAsync(packet, SocketFlags.None, stop);
    }

    /// <summary>Het volgende antwoord, met de naam of het adres waarnaar je stuurde.</summary>
    public async Task<(string Host, int Port, byte[] Message)> ReceiveAsync(CancellationToken stop)
    {
        var buffer = new byte[65536];
        while (true)
        {
            int count = await _data.ReceiveAsync(buffer, SocketFlags.None, stop);
            if (Read(buffer.AsSpan(0, count)) is { } answer) return answer;
        }
    }

    /// <summary>Haalt de kop van een pakketje weg. Null als het niet klopt of een stukje van een groter geheel is.</summary>
    public static (string Host, int Port, byte[] Message)? Read(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 5 || packet[2] != 0) return null;
        int length = packet[3] switch { 1 => 4, 4 => 16, 3 => packet[4], _ => -1 }, start = packet[3] == 3 ? 5 : 4;
        if (length < 0 || packet.Length < start + length + 2) return null;
        var place = packet.Slice(start, length);
        var host = packet[3] == 3 ? Encoding.ASCII.GetString(place) : new IPAddress(place).ToString();
        return (host, packet[start + length] << 8 | packet[start + length + 1], packet[(start + length + 2)..].ToArray());
    }

    public void Dispose() { _control.Dispose(); _data.Dispose(); }
}

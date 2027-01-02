using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace TransparentBrowser;

/// <summary>Een gewone TCP-verbinding, rechtstreeks of door de VPN van FreeW3. Namen worden dan aan het andere eind opgezocht.</summary>
public static class Socks
{
    public static async Task<Socket> ConnectAsync(VpnRoute? route, string host, int port, CancellationToken stop)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            if (route is null) { await socket.ConnectAsync(await SecureDns.LookUpAsync(host.Trim('[', ']'), stop), port, stop); return socket; }
            await socket.ConnectAsync(route.Host, route.Port, stop);
            if (route.Scheme == "socks5") await SocksAsync(socket, host, port, stop);
            else if (route.Scheme == "http") await HttpAsync(socket, host, port, stop);
            else throw new IOException("This type of proxy does not work here. Use WireGuard, socks5 or http.");
            return socket;
        }
        catch { socket.Dispose(); throw; }
    }

    private static async Task SocksAsync(Socket socket, string host, int port, CancellationToken stop)
    {
        await SendAsync(socket, [5, 1, 0], stop);
        if (await ReadAsync(socket, 2, stop) is not [5, 0]) throw new IOException("The VPN refuses the connection.");
        byte[] target = IPAddress.TryParse(host.Trim('[', ']'), out var ip) ? [ip.AddressFamily == AddressFamily.InterNetwork ? (byte)1 : (byte)4, .. ip.GetAddressBytes()] : Name(host);
        await SendAsync(socket, [5, 1, 0, .. target, (byte)(port >> 8), (byte)port], stop);
        var head = await ReadAsync(socket, 4, stop);
        if (head[0] != 5 || head[1] != 0) throw new IOException($"The VPN could not reach {host} (code {head[1]}).");
        int rest = head[3] switch { 1 => 4, 4 => 16, 3 => (await ReadAsync(socket, 1, stop))[0], _ => throw new IOException("Unexpected answer from the VPN.") };
        await ReadAsync(socket, rest + 2, stop);
    }

    /// <summary>Een naam zoals SOCKS5 ze verwacht: soort 3, lengte, tekst.</summary>
    internal static byte[] Name(string host)
    {
        var name = Encoding.ASCII.GetBytes(new System.Globalization.IdnMapping().GetAscii(host));
        return name.Length is > 0 and < 256 ? [3, (byte)name.Length, .. name] : throw new IOException("Invalid server name.");
    }

    private static async Task HttpAsync(Socket socket, string host, int port, CancellationToken stop)
    {
        if (host.Any(c => char.IsControl(c) || char.IsWhiteSpace(c))) throw new IOException("Invalid server name.");
        var target = host.Contains(':') && !host.StartsWith('[') ? $"[{host}]:{port}" : $"{host}:{port}";
        await SendAsync(socket, Encoding.ASCII.GetBytes($"CONNECT {target} HTTP/1.1\r\nHost: {target}\r\n\r\n"), stop);
        var answer = new StringBuilder();
        while (answer.Length < 8192 && !answer.ToString().EndsWith("\r\n\r\n")) answer.Append((char)(await ReadAsync(socket, 1, stop))[0]);
        if (answer.ToString().Split(' ', 3) is not [_, "200", ..]) throw new IOException($"The proxy could not reach {host}.");
    }

    internal static async Task SendAsync(Socket socket, byte[] data, CancellationToken stop)
    {
        for (int sent = 0; sent < data.Length;) sent += await socket.SendAsync(data.AsMemory(sent), stop);
    }

    internal static async Task<byte[]> ReadAsync(Socket socket, int count, CancellationToken stop)
    {
        var data = new byte[count];
        for (int have = 0; have < count;)
        {
            int read = await socket.ReceiveAsync(data.AsMemory(have), stop);
            have += read > 0 ? read : throw new IOException("The connection was lost.");
        }
        return data;
    }
}

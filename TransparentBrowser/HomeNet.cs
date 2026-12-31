using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace TransparentBrowser;

/// <summary>Verbindingen met een toestel in huis: langs de VPN, maar dan ook echt alleen naar je eigen netwerk.</summary>
public static class HomeNet
{
    /// <param name="pin">Het certificaat (SHA-256) dat je eerder zelf goedkeurde. Een NAS heeft er thuis zelden een dat algemeen erkend is.</param>
    /// <param name="unknown">Krijgt het certificaat dat niet erkend en niet goedgekeurd is. De verbinding gaat dan niet door.</param>
    public static HttpClient Create(string pin = "", Action<string>? unknown = null) => new(new SocketsHttpHandler
    {
        UseProxy = false, AllowAutoRedirect = false,
        SslOptions = new SslClientAuthenticationOptions
        {
            RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
            {
                if (certificate is null) return false;
                var seen = Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData()));
                // Keurde je er een goed, dan telt alleen dat ene: ook een ander dat Windows wel vertrouwt, wordt geweigerd.
                if (pin.Length > 0 ? CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(seen), System.Text.Encoding.ASCII.GetBytes(pin)) : errors == SslPolicyErrors.None) return true;
                unknown?.Invoke(seen);
                return false;
            }
        },
        ConnectCallback = async (context, stop) =>
        {
            var found = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, stop);
            var home = found.Where(Subnet.IsPrivate).ToArray();
            if (home.Length == 0) throw new HttpRequestException("That address is not on this PC or your home network.");
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try { await socket.ConnectAsync(home, context.DnsEndPoint.Port, stop); return new NetworkStream(socket, ownsSocket: true); }
            catch { socket.Dispose(); throw; }
        }
    });
}

using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;

namespace TransparentBrowser;

public sealed record IrcMessage(string From, string Command, string[] Args)
{
    public string Nick => From.Split('!')[0];
    public string Last => Args.Length > 0 ? Args[^1] : "";

    /// <summary>[@tags] [:afzender] OPDRACHT woorden [:laatste met spaties]</summary>
    public static IrcMessage? Parse(string line)
    {
        line = line.TrimEnd('\r', '\n');
        if (line.StartsWith('@')) line = Rest(line);
        var from = "";
        if (line.StartsWith(':')) (from, line) = (line[1..].Split(' ')[0], Rest(line));
        string? tail = null;
        if (line.IndexOf(" :", StringComparison.Ordinal) is >= 0 and var at) (line, tail) = (line[..at], line[(at + 2)..]);
        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0 ? null : new(from, words[0].ToUpperInvariant(), tail is null ? words[1..] : [.. words[1..], tail]);
        static string Rest(string text) => text.IndexOf(' ') is >= 0 and var i ? text[(i + 1)..].TrimStart(' ') : "";
    }

    /// <summary>Haalt kleuren en opmaak weg.</summary>
    public static string Plain(string text)
    {
        var result = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\x03') // Kleur: hoogstens twee cijfers, komma, twee cijfers.
            {
                for (int n = 0; n < 2 && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1]); n++) i++;
                if (i + 2 < text.Length && text[i + 1] == ',' && char.IsAsciiDigit(text[i + 2])) { i++; for (int n = 0; n < 2 && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1]); n++) i++; }
            }
            else if (text[i] == '\x04') { for (int n = 0; n < 6 && i + 1 < text.Length && char.IsAsciiHexDigit(text[i + 1]); n++) i++; }
            else if (!char.IsControl(text[i])) result.Append(text[i]);
        }
        return result.ToString();
    }
}

public sealed record IrcLogin(string Server, int Port, bool Secure, string Nick, string Password, string Channels);

/// <summary>Een kleine IRC-client. Gebeurtenissen komen op de thread waar ConnectAsync begon.</summary>
public sealed class IrcClient : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _sending = new(1, 1);
    private Stream? _stream;
    private bool _registered;
    public string Nick { get; private set; } = "";
    public event Action<IrcMessage>? Received;
    public event Action<string>? Closed;

    public static bool IsNick(string nick) => nick.Length is > 0 and <= 30 && !char.IsAsciiDigit(nick[0]) && nick[0] != '-' && nick.All(c => char.IsAsciiLetterOrDigit(c) || "-_[]\\`^{}|".Contains(c));

    public async Task ConnectAsync(IrcLogin login, VpnRoute? route, RemoteCertificateValidationCallback? trust = null)
    {
        Nick = login.Nick;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        var socket = await Socks.ConnectAsync(route, login.Server, login.Port, limit.Token);
        _stream = new NetworkStream(socket, ownsSocket: true);
        if (login.Secure)
        {
            var secure = new SslStream(_stream, false, trust);
            _stream = secure;
            await secure.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = login.Server }, limit.Token);
        }
        bool sasl = login.Password.Length > 0;
        if (sasl) await SendAsync("CAP REQ :sasl");
        await SendAsync($"NICK {login.Nick}");
        await SendAsync($"USER {login.Nick} 0 * :{login.Nick}"); // Niets over de pc of jouw echte naam.
        _ = ReadAsync(login);
    }

    private async Task ReadAsync(IrcLogin login)
    {
        var reason = "De server sloot de verbinding.";
        try
        {
            var buffer = new byte[16384];
            var line = new List<byte>();
            while (true)
            {
                using var quiet = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                quiet.CancelAfter(TimeSpan.FromMinutes(5)); // Servers sturen geregeld PING; stilte betekent dat de lijn dood is.
                int count = await _stream!.ReadAsync(buffer, quiet.Token);
                if (count == 0) break;
                foreach (var b in buffer.AsSpan(0, count).ToArray())
                {
                    if (b != '\n') { if (line.Count < 16384) line.Add(b); continue; }
                    var message = IrcMessage.Parse(Decode([.. line]));
                    line.Clear();
                    if (message is not null) await HandleAsync(message, login);
                }
            }
        }
        catch (OperationCanceledException) { reason = _stop.IsCancellationRequested ? "" : "De server antwoordt niet meer."; }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException) { reason = _stop.IsCancellationRequested ? "" : ex.Message; }
        Closed?.Invoke(reason);
    }

    private static string Decode(byte[] data)
    {
        try { return new UTF8Encoding(false, true).GetString(data); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(data); }
    }

    private async Task HandleAsync(IrcMessage message, IrcLogin login)
    {
        switch (message.Command)
        {
            case "PING": await SendAsync($"PONG :{message.Last}"); return;
            case "CAP" when message.Args.Length > 1 && message.Args[1].Equals("ACK", StringComparison.OrdinalIgnoreCase): await SendAsync("AUTHENTICATE PLAIN"); return;
            case "CAP" when message.Args.Length > 1 && message.Args[1].Equals("NAK", StringComparison.OrdinalIgnoreCase): await SendAsync("CAP END"); break;
            case "AUTHENTICATE" when message.Last == "+":
                await SendAsync("AUTHENTICATE " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"\0{login.Nick}\0{login.Password}")));
                return;
            case "903" or "902" or "904" or "905" or "906" or "908": await SendAsync("CAP END"); break; // Aangemeld, of geweigerd: dan zonder verder.
            case "433" when !_registered: // Naam bezet.
                Nick = Nick.Length < 28 ? Nick + "_" : Nick[..20] + Random.Shared.Next(100, 999);
                await SendAsync($"NICK {Nick}");
                break;
            case "001":
                _registered = true;
                if (message.Args.Length > 0) Nick = message.Args[0];
                foreach (var channel in login.Channels.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries)) await SendAsync($"JOIN {(channel[0] is '#' or '&' ? channel : "#" + channel)}");
                break;
            case "NICK" when message.Nick.Equals(Nick, StringComparison.OrdinalIgnoreCase): Nick = message.Last; break;
        }
        Received?.Invoke(message);
    }

    /// <summary>Eén regel, nooit meer: een regeleinde in de tekst zou anders een tweede opdracht worden.</summary>
    public async Task SendAsync(string line)
    {
        if (_stream is null) return;
        line = line.Split('\r', '\n', '\0')[0];
        var data = Encoding.UTF8.GetBytes(line);
        if (data.Length > 510) data = data[..Cut(data, 510)];
        await _sending.WaitAsync(_stop.Token);
        try { await _stream.WriteAsync((byte[])[.. data, 13, 10], _stop.Token); await _stream.FlushAsync(_stop.Token); }
        finally { _sending.Release(); }
    }

    private static int Cut(byte[] data, int at) { while (at > 0 && (data[at] & 0xC0) == 0x80) at--; return at; }

    /// <summary>Knipt een lang bericht in stukken die de server aankan.</summary>
    public static IEnumerable<string> Pieces(string text, int most = 400)
    {
        foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var data = Encoding.UTF8.GetBytes(line);
            for (int from = 0; from < data.Length;)
            {
                int to = data.Length - from <= most ? data.Length : from + Cut(data[from..], most);
                yield return Encoding.UTF8.GetString(data, from, to - from);
                from = to;
            }
        }
    }

    public void Dispose()
    {
        if (_stop.IsCancellationRequested) return;
        try { if (_stream is not null) _stream.Write("QUIT\r\n"u8); } catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException or NotSupportedException) { }
        _stop.Cancel();
        _stream?.Dispose();
    }
}

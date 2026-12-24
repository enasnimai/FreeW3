using System.Collections.Concurrent;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace TransparentBrowser;

/// <summary>Een bewaarde server. Een wachtwoord zit er nooit in.</summary>
public sealed record SshServer(string Name, string Host, int Port, string User, string KeyName = "", string Key = "")
{
    public override string ToString() => Name.Length > 0 ? Name : $"{User}@{Host}{(Port == 22 ? "" : $":{Port}")}";
}

/// <summary>Bewaarde servers, sleutels en de vingerafdrukken van servers die je vertrouwt.</summary>
public sealed class SshBook
{
    public List<SshServer> Servers { get; set; } = new();
    /// <summary>"adres:poort" → vingerafdrukken, zoals known_hosts.</summary>
    public Dictionary<string, List<string>> Known { get; set; } = new();
    private string _path = "";

    public static SshBook Load(string path)
    {
        SshBook? book = null;
        try { if (File.Exists(path)) book = JsonSerializer.Deserialize<SshBook>(Secrets.Unprotect(File.ReadAllBytes(path))); }
        catch (Exception ex) when (ex is JsonException or CryptographicException or InvalidDataException) { File.Move(path, path + ".beschadigd", overwrite: true); }
        book ??= new SshBook();
        book._path = path;
        return book;
    }

    public void Save() => Secrets.Write(_path, Secrets.Protect(JsonSerializer.SerializeToUtf8Bytes(this)));

    public static string Place(string host, int port) => $"{host.ToLowerInvariant()}:{port}";

    public void Put(SshServer server)
    {
        Servers.RemoveAll(s => s.ToString() == server.ToString());
        Servers.Add(server);
        Servers.Sort((a, b) => string.Compare(a.ToString(), b.ToString(), StringComparison.CurrentCultureIgnoreCase));
    }
}

public enum SshTrust { Known, New, Changed }

/// <summary>De sleutel waarmee een server zich voorstelt.</summary>
public sealed record SshHostKey(string Type, string Fingerprint, SshTrust Trust)
{
    public string Line => $"{Type} SHA256:{Fingerprint}";

    /// <summary>Dezelfde RSA-sleutel kan onder een andere naam langskomen, dus alleen de vingerafdruk telt. Een andere soort sleutel dan we kennen, is ook een verandering: anders kon een aanvaller gewoon een nieuwe soort aanbieden.</summary>
    public static SshHostKey Judge(string type, string fingerprint, IReadOnlyCollection<string>? known)
    {
        return new(type, fingerprint, known is null || known.Count == 0 ? SshTrust.New : known.Any(k => k.EndsWith($" SHA256:{fingerprint}", StringComparison.Ordinal)) ? SshTrust.Known : SshTrust.Changed);
    }
}

public sealed record SshLogin(string Host, int Port, string User, string Password, byte[]? Key, string Passphrase);

/// <summary>Eén verbinding met een shell op een server.</summary>
public sealed class SshSession : IDisposable
{
    private const int Most = 1 << 20; // Zoveel mag er onderweg zijn naar het scherm; daarna wacht de server.
    private SshClient? _client;
    private ShellStream? _shell;
    private readonly BlockingCollection<byte[]> _typed = new(1000);
    private readonly SemaphoreSlim _room = new(0);
    private int _onScreen;
    private int _closed;

    /// <summary>Komt op een andere draad binnen.</summary>
    public event Action<byte[]>? Received;
    public event Action<string>? Closed;

    /// <param name="trust">Mag deze server? Wordt op een andere draad gevraagd en mag wachten.</param>
    /// <param name="ask">Een extra vraag van de server, zoals een code van een app.</param>
    public async Task ConnectAsync(SshLogin login, VpnRoute? route, IReadOnlyCollection<string>? known, Func<SshHostKey, bool> trust, Func<string, bool, string?> ask, int columns, int rows, CancellationToken stop)
    {
        var ways = new List<AuthenticationMethod>();
        if (login.Key is not null)
        {
            using var stream = new MemoryStream(login.Key, false);
            ways.Add(new PrivateKeyAuthenticationMethod(login.User, new PrivateKeyFile(stream, login.Passphrase.Length > 0 ? login.Passphrase : null)));
        }
        if (login.Password.Length > 0) ways.Add(new PasswordAuthenticationMethod(login.User, login.Password));
        var talk = new KeyboardInteractiveAuthenticationMethod(login.User);
        bool used = false;
        talk.AuthenticationPrompt += (_, e) =>
        {
            foreach (var prompt in e.Prompts)
            {
                // De eerste verborgen vraag is bijna altijd het wachtwoord; een tweede is een code, of het was fout.
                bool own = !prompt.IsEchoed && !used && login.Password.Length > 0;
                used |= own;
                prompt.Response = own ? login.Password : ask(string.Join(' ', new[] { e.Instruction, prompt.Request }.Where(x => !string.IsNullOrWhiteSpace(x))).Trim(), prompt.IsEchoed) ?? throw new OperationCanceledException();
            }
        };
        ways.Add(talk);
        var info = route is null ? new ConnectionInfo(login.Host, login.Port, login.User, [.. ways])
            : new ConnectionInfo(login.Host, login.Port, login.User, route.Scheme.StartsWith("http") ? ProxyTypes.Http : ProxyTypes.Socks5, route.Host, route.Port, "", "", [.. ways]);
        info.Timeout = TimeSpan.FromSeconds(60); // Sommige servers doen lang over een eerste aanmelding. Stoppen kan altijd.
        // Verouderde manieren die niet meer veilig zijn, bieden we niet aan.
        foreach (var weak in info.HostKeyAlgorithms.Keys.Where(k => k.Contains("dss") || k is "ssh-rsa" or "ssh-rsa-cert-v01@openssh.com").ToList()) info.HostKeyAlgorithms.Remove(weak);
        foreach (var weak in info.KeyExchangeAlgorithms.Keys.Where(k => k.EndsWith("group1-sha1") || k.EndsWith("exchange-sha1")).ToList()) info.KeyExchangeAlgorithms.Remove(weak);
        foreach (var weak in info.Encryptions.Keys.Where(k => k.Contains("3des") || k.Contains("cbc")).ToList()) info.Encryptions.Remove(weak);
        foreach (var weak in info.HmacAlgorithms.Keys.Where(k => k.Contains("md5") || k == "hmac-sha1").ToList()) info.HmacAlgorithms.Remove(weak);

        var client = _client = new SshClient(info) { KeepAliveInterval = TimeSpan.FromSeconds(30) };
        bool refused = false;
        client.HostKeyReceived += (_, e) => { e.CanTrust = trust(SshHostKey.Judge(e.HostKeyName, e.FingerPrintSHA256, known)); refused = !e.CanTrust; };
        client.ErrorOccurred += (_, e) => End(Explain(e.Exception));
        try { await client.ConnectAsync(stop); }
        catch (Exception) when (refused) { throw new OperationCanceledException("Je hebt deze server niet vertrouwd."); }
        _shell = client.CreateShellStream("xterm-256color", (uint)columns, (uint)rows, 0, 0, 65536);
        _shell.Closed += (_, _) => { };
        new Thread(ReadLoop) { IsBackground = true, Name = "SSH lezen" }.Start();
        new Thread(WriteLoop) { IsBackground = true, Name = "SSH schrijven" }.Start();
    }

    private void ReadLoop()
    {
        var buffer = new byte[32768];
        try
        {
            while (_shell!.Read(buffer, 0, buffer.Length) is > 0 and int count)
            {
                Received?.Invoke(buffer[..count]);
                if (Interlocked.Add(ref _onScreen, count) > Most) while (Volatile.Read(ref _onScreen) > Most / 2 && _closed == 0) _room.Wait(1000);
            }
            End("");
        }
        catch (Exception ex) when (ex is ObjectDisposedException or SshException or IOException or InvalidOperationException) { End(Explain(ex)); }
    }

    /// <summary>Het scherm heeft zoveel getoond; er mag weer meer komen.</summary>
    public void Shown(int count) { if (Interlocked.Add(ref _onScreen, -count) <= Most / 2 && _room.CurrentCount == 0) _room.Release(); }

    public void Send(byte[] data) { if (_closed == 0 && _shell is not null) _typed.TryAdd(data); }

    private void WriteLoop()
    {
        try
        {
            foreach (var data in _typed.GetConsumingEnumerable()) { _shell!.Write(data, 0, data.Length); _shell.Flush(); }
        }
        catch (Exception ex) when (ex is ObjectDisposedException or SshException or IOException or SocketException) { End(Explain(ex)); }
    }

    public void Resize(int columns, int rows)
    {
        try { if (_closed == 0) _shell?.ChangeWindowSize((uint)columns, (uint)rows, 0, 0); }
        catch (Exception ex) when (ex is ObjectDisposedException or SshException or InvalidOperationException) { }
    }

    private void End(string why)
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0) return;
        _typed.CompleteAdding();
        Closed?.Invoke(why);
    }

    public static string Explain(Exception ex) => ex switch
    {
        SshPassPhraseNullOrEmptyException => "Dit sleutelbestand heeft een wachtwoordzin. Vul die in.",
        SshAuthenticationException => "Aanmelden is geweigerd. Kijk je gebruikersnaam, wachtwoord of sleutel na.",
        SshOperationTimeoutException or TimeoutException => "De server antwoordt niet.",
        ProxyException => $"De VPN geraakt niet bij deze server: {ex.Message}",
        SocketException s => s.SocketErrorCode switch
        {
            SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain => "Deze naam is niet gevonden.", SocketError.ConnectionRefused => "De server weigert de verbinding op deze poort. Draait SSH daar wel?",
            SocketError.TimedOut or SocketError.HostUnreachable or SocketError.NetworkUnreachable => "De server is niet bereikbaar.", _ => ex.Message
        },
        SshConnectionException c when c.Message.Contains("algorithm", StringComparison.OrdinalIgnoreCase) || c.Message.Contains("negotiat", StringComparison.OrdinalIgnoreCase) => "Deze server kent alleen verouderde versleuteling. FreeW3 gebruikt die niet.",
        SshException when ex.Message.Contains("key", StringComparison.OrdinalIgnoreCase) => $"Dit sleutelbestand is niet te lezen: {ex.Message}",
        _ => ex.Message
    };

    public void Dispose()
    {
        End("");
        var client = _client;
        _client = null;
        _ = Task.Run(() => { try { _shell?.Dispose(); client?.Dispose(); } catch (Exception ex) when (ex is SshException or ObjectDisposedException or SocketException or IOException) { } }); // Netjes afmelden kan even duren.
    }
}

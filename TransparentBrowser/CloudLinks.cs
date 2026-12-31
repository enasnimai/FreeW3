using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace TransparentBrowser;

public enum CloudKind { Google, OneDrive, WebDav, Synology }

public sealed record CloudFile(string Id, string Name, long Size, DateTime Changed)
{
    public string Text => $"{Name}  ({FileKinds.SizeText(Size)}, {Changed:dd/MM/yyyy HH:mm})";
    public override string ToString() => Text;
}

/// <summary>Een koppeling die jij gemaakt hebt. Secret: de vernieuwsleutel, of het app-wachtwoord bij WebDAV.</summary>
public sealed class CloudLink
{
    public CloudKind Kind { get; set; }
    public string Account { get; set; } = "";
    public string Address { get; set; } = ""; // Alleen WebDAV, ook bij Synology.
    /// <summary>Het certificaat van een toestel in huis dat je zelf goedkeurde.</summary>
    public string Pin { get; set; } = "";
    public string Secret { get; set; } = "";
    public DateTime Since { get; set; }
    public DateTime LastBackup { get; set; }
    public string Name => Kind switch { CloudKind.Google => "Google Drive", CloudKind.OneDrive => "OneDrive", CloudKind.Synology => "Synology NAS", _ => "Nextcloud or WebDAV" };
    public bool IsDav => Kind is CloudKind.WebDav or CloudKind.Synology;
    /// <summary>Een server in huis is niet langs de VPN te bereiken.</summary>
    public bool AtHome => IsDav && Uri.TryCreate(Address, UriKind.Absolute, out var uri) && Firewall.IsLocal(uri.IdnHost);
}

/// <summary>De koppelingen, versleuteld bewaard. Zonder slot blijven ze niet staan.</summary>
public sealed class CloudBook(string path)
{
    public List<CloudLink> Links { get; } = Secrets.Vault is null ? [] : Secrets.Load<List<CloudLink>>(path, out _) ?? [];

    public void Save()
    {
        if (Secrets.Vault is null) return;
        if (Links.Count == 0) { File.Delete(path); return; }
        Secrets.Write(path, Secrets.Protect(JsonSerializer.SerializeToUtf8Bytes(Links)));
    }
}

/// <summary>Als wie FreeW3 zich bij Google en Microsoft voorstelt. Leeg: in deze versie nog niet geregistreerd.</summary>
public sealed record CloudApps(string GoogleId, string GoogleSecret, string MicrosoftId)
{
    public static CloudApps Read()
    {
        using var stream = typeof(CloudApps).Assembly.GetManifestResourceStream("cloud.json");
        if (stream is null) return new("", "", "");
        using var json = JsonDocument.Parse(stream);
        string Text(string name) => json.RootElement.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";
        return new(Text("googleId"), Text("googleSecret"), Text("microsoftId"));
    }

    public bool Has(CloudKind kind) => kind switch { CloudKind.Google => GoogleId.Length > 0, CloudKind.OneDrive => MicrosoftId.Length > 0, _ => true };
}

/// <summary>Aanmelden in een gewoon tabblad, volgens OAuth met PKCE. FreeW3 vangt alleen de terugkeer naar dit adres op; er luistert geen server.</summary>
public sealed class CloudSignIn(CloudKind kind, CloudApps apps)
{
    private static string Random() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private readonly string _verifier = Random(), _state = Random();
    public CloudKind Kind => kind;
    public string Return { get; } = kind == CloudKind.Google ? "http://127.0.0.1:47653/freew3" : "http://localhost/freew3";

    public string Address
    {
        get
        {
            var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(_verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            var parts = new Dictionary<string, string>
            {
                ["client_id"] = kind == CloudKind.Google ? apps.GoogleId : apps.MicrosoftId, ["response_type"] = "code", ["redirect_uri"] = Return,
                ["scope"] = CloudClient.ScopeOf(kind), ["state"] = _state, ["code_challenge"] = challenge, ["code_challenge_method"] = "S256"
            };
            if (kind == CloudKind.Google) (parts["access_type"], parts["prompt"]) = ("offline", "consent");
            return (kind == CloudKind.Google ? "https://accounts.google.com/o/oauth2/v2/auth?" : "https://login.microsoftonline.com/common/oauth2/v2.0/authorize?")
                + string.Join('&', parts.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));
        }
    }

    /// <summary>De code uit het terugkeeradres; null als dit adres er geen is. Een andere state is niet onze aanvraag.</summary>
    public (string? Code, string? Problem)? Take(string url)
    {
        if (!url.StartsWith(Return + "?", StringComparison.Ordinal)) return null;
        var query = new Uri(url).Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.First().Length > 1 ? Uri.UnescapeDataString(g.First()[1].Replace('+', ' ')) : "");
        if (query.GetValueOrDefault("state") != _state) return (null, "That answer does not belong to this sign-in.");
        if (query.GetValueOrDefault("code") is { Length: > 0 } code) return (code, null);
        return (null, query.GetValueOrDefault("error") == "access_denied" ? "You did not give permission." : "Signing in did not work.");
    }

    public async Task<CloudLink> FinishAsync(HttpClient http, string code, CancellationToken stop)
    {
        var answer = await CloudClient.TokenAsync(http, kind, apps, new() { ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = Return, ["code_verifier"] = _verifier }, stop);
        if (answer.Refresh.Length == 0) throw new InvalidDataException("The service did not give lasting access.");
        var link = new CloudLink { Kind = kind, Secret = answer.Refresh, Since = DateTime.Now };
        link.Account = await new CloudClient(http, link, apps).AccountAsync(stop);
        return link;
    }
}

/// <summary>Bestanden zetten, tonen, halen en wissen. Overal enkel in de eigen map van FreeW3.</summary>
public sealed class CloudClient(HttpClient http, CloudLink link, CloudApps apps, Action? secretChanged = null)
{
    private const string Graph = "https://graph.microsoft.com/v1.0/me/drive/", Drive = "https://www.googleapis.com/drive/v3/", DavFolder = "FreeW3 backups";
    private const int Piece = 16 * 320 * 1024; // Google wil veelvouden van 256 kB, Microsoft van 320 kB.
    private string _access = "";
    private DateTime _until;

    /// <summary>Zo weinig mogelijk: alleen wat FreeW3 zelf maakte.</summary>
    public static string ScopeOf(CloudKind kind) => kind == CloudKind.Google ? "https://www.googleapis.com/auth/drive.file" : "Files.ReadWrite.AppFolder offline_access";

    public static async Task<(string Access, string Refresh, int Seconds)> TokenAsync(HttpClient http, CloudKind kind, CloudApps apps, Dictionary<string, string> form, CancellationToken stop)
    {
        form["client_id"] = kind == CloudKind.Google ? apps.GoogleId : apps.MicrosoftId;
        if (kind == CloudKind.Google) form["client_secret"] = apps.GoogleSecret; else form["scope"] = ScopeOf(kind);
        using var answer = await http.PostAsync(kind == CloudKind.Google ? "https://oauth2.googleapis.com/token" : "https://login.microsoftonline.com/common/oauth2/v2.0/token", new FormUrlEncodedContent(form), stop);
        if (answer.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized) throw new InvalidDataException("The connection has expired or was withdrawn. Connect again.");
        await CheckAsync(answer);
        using var json = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(stop));
        string Text(string name) => json.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        return (Text("access_token"), Text("refresh_token"), json.RootElement.TryGetProperty("expires_in", out var s) && s.TryGetInt32(out int n) ? n : 0);
    }

    private static Task CheckAsync(HttpResponseMessage answer) => answer.IsSuccessStatusCode ? Task.CompletedTask : throw new HttpRequestException(answer.StatusCode switch
    {
        HttpStatusCode.Unauthorized => "The server does not accept this sign-in.", HttpStatusCode.Forbidden => "The server does not allow this.", HttpStatusCode.NotFound => "That folder or file is not there.",
        HttpStatusCode.InsufficientStorage or HttpStatusCode.RequestEntityTooLarge => "There is not enough space there.", _ => $"The server responds with {(int)answer.StatusCode}."
    });

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, HttpContent? content, CancellationToken stop, Action<HttpRequestMessage>? more = null, bool check = true)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        if (link.IsDav) request.Headers.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{link.Account}:{link.Secret}")));
        else
        {
            if (_access.Length == 0 || DateTime.UtcNow > _until)
            {
                var fresh = await TokenAsync(http, link.Kind, apps, new() { ["grant_type"] = "refresh_token", ["refresh_token"] = link.Secret }, stop);
                (_access, _until) = (fresh.Access, DateTime.UtcNow.AddSeconds(Math.Max(30, fresh.Seconds - 120)));
                if (fresh.Refresh.Length > 0 && fresh.Refresh != link.Secret) { link.Secret = fresh.Refresh; secretChanged?.Invoke(); } // Microsoft geeft telkens een nieuwe.
            }
            request.Headers.Authorization = new("Bearer", _access);
        }
        more?.Invoke(request);
        HttpResponseMessage answer;
        try { answer = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop); }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.SecureConnectionError)
        {
            throw new HttpRequestException(HttpRequestError.SecureConnectionError, link.Pin.Length > 0 ? "Your NAS shows another certificate than the one you approved. Did you renew it? Then disconnect and connect again. Otherwise something is wrong on your network."
                : "The server has no certificate that is recognized.", ex);
        }
        if (check) try { await CheckAsync(answer); } catch { answer.Dispose(); throw; }
        return answer;
    }

    private async Task<JsonDocument> JsonAsync(HttpMethod method, string url, HttpContent? content, CancellationToken stop)
    {
        using var answer = await SendAsync(method, url, content, stop);
        return JsonDocument.Parse(await answer.Content.ReadAsStringAsync(stop));
    }

    private static StringContent Json(object value) => new(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");

    /// <summary>Alleen https; een thuisserver zonder certificaat zou je wachtwoord leesbaar versturen.</summary>
    public static string? DavProblem(string address) => !Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Host.Length == 0 ? "Type the full address, starting with https://."
        : uri.Scheme != "https" ? "Use an address that starts with https://. Otherwise your password travels in the open." : uri.UserInfo.Length > 0 || uri.Query.Length > 0 ? "Type the address without a name, password or question mark." : null;

    /// <summary>Alleen de naam van een Nextcloud is genoeg; de rest van het adres vullen we zelf aan.</summary>
    public static string DavAddress(string address, string user) => new Uri(address) is { AbsolutePath: "/" } uri ? $"{uri.GetLeftPart(UriPartial.Authority)}/remote.php/dav/files/{Uri.EscapeDataString(user)}" : address.TrimEnd('/');

    /// <summary>Van 192.168.1.20 of nas.example.com en een gedeelde map naar het volledige adres. De WebDAV Server van Synology gebruikt poort 5006 voor https.</summary>
    /// <returns>null als het adres niet kan.</returns>
    public static string? SynologyAddress(string text, string folder)
    {
        text = text.Trim();
        if (!text.Contains("://")) text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || DavProblem(text) is not null || uri.Fragment.Length > 0) return null;
        // 5000 en 5001 zijn de poorten van de beheerpagina; daar zit geen WebDAV achter.
        int port = uri.IsDefaultPort && !uri.Authority.EndsWith(":443", StringComparison.Ordinal) && !text.TrimEnd('/').EndsWith(":443", StringComparison.Ordinal) || uri.Port is 5000 or 5001 ? 5006 : uri.Port;
        var parts = folder.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Any(p => p is "." or "..")) return null;
        return $"https://{(uri.HostNameType == UriHostNameType.IPv6 ? uri.Host : uri.IdnHost)}:{port}/{string.Join('/', (parts.Length == 0 ? ["home"] : parts).Select(Uri.EscapeDataString))}";
    }

    private string DavRoot => link.Address.TrimEnd('/') + "/" + Uri.EscapeDataString(DavFolder) + "/";

    public async Task<string> AccountAsync(CancellationToken stop)
    {
        switch (link.Kind)
        {
            case CloudKind.Google:
                using (var about = await JsonAsync(HttpMethod.Get, Drive + "about?fields=user(emailAddress)", null, stop)) return about.RootElement.GetProperty("user").GetProperty("emailAddress").GetString() ?? "";
            case CloudKind.OneDrive:
                using (var root = await JsonAsync(HttpMethod.Get, Graph + "special/approot", null, stop))
                    return root.RootElement.TryGetProperty("createdBy", out var by) && by.TryGetProperty("user", out var user) && user.TryGetProperty("displayName", out var name) ? name.GetString() ?? "" : "";
            default:
                using (var made = await SendAsync(new("MKCOL"), DavRoot, null, stop, check: false))
                    if (made.StatusCode is not (HttpStatusCode.Created or HttpStatusCode.MethodNotAllowed)) await CheckAsync(made); // 405: de map bestaat al.
                await ListAsync(stop);
                return link.Account;
        }
    }

    public async Task<List<CloudFile>> ListAsync(CancellationToken stop)
    {
        var found = new List<CloudFile>();
        if (link.IsDav)
        {
            using var answer = await SendAsync(new("PROPFIND"), DavRoot, new StringContent("<?xml version=\"1.0\"?><d:propfind xmlns:d=\"DAV:\"><d:prop><d:getcontentlength/><d:getlastmodified/></d:prop></d:propfind>", Encoding.UTF8, "application/xml"), stop, r => r.Headers.Add("Depth", "1"));
            found = DavList(await answer.Content.ReadAsStringAsync(stop));
        }
        else
        {
            string? next = link.Kind == CloudKind.Google ? Drive + "files?pageSize=100&q=trashed%3Dfalse&fields=nextPageToken,files(id,name,size,modifiedTime)" : Graph + "special/approot/children?$select=id,name,size,lastModifiedDateTime&$top=200", first = next;
            for (int page = 0; next is not null && page < 20; page++)
            {
                using var json = await JsonAsync(HttpMethod.Get, next, null, stop);
                foreach (var item in json.RootElement.GetProperty(link.Kind == CloudKind.Google ? "files" : "value").EnumerateArray())
                    found.Add(new(item.GetProperty("id").GetString()!, item.GetProperty("name").GetString()!, item.TryGetProperty("size", out var size) ? size.ValueKind == JsonValueKind.String ? long.Parse(size.GetString()!) : size.GetInt64() : 0,
                        item.GetProperty(link.Kind == CloudKind.Google ? "modifiedTime" : "lastModifiedDateTime").GetDateTime().ToLocalTime()));
                next = link.Kind == CloudKind.Google ? json.RootElement.TryGetProperty("nextPageToken", out var token) ? $"{first}&pageToken={Uri.EscapeDataString(token.GetString()!)}" : null
                    : json.RootElement.TryGetProperty("@odata.nextLink", out var more) && more.GetString() is { } go && go.StartsWith("https://graph.microsoft.com/") ? go : null;
            }
        }
        return found.Where(f => f.Name.EndsWith(Backup.Extension, StringComparison.OrdinalIgnoreCase)).OrderByDescending(f => f.Changed).ToList();
    }

    public static List<CloudFile> DavList(string xml)
    {
        XNamespace d = "DAV:";
        using var reader = System.Xml.XmlReader.Create(new StringReader(xml), new() { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader).Descendants(d + "response").Select(r => (Name: Uri.UnescapeDataString((r.Element(d + "href")?.Value ?? "").TrimEnd('/').Split('/')[^1]), Row: r))
            .Where(r => r.Name.Length > 0 && r.Row.Descendants(d + "getcontentlength").Any())
            .Select(r => new CloudFile(r.Name, r.Name, long.TryParse(r.Row.Descendants(d + "getcontentlength").First().Value, out long size) ? size : 0,
                DateTime.TryParse(r.Row.Descendants(d + "getlastmodified").FirstOrDefault()?.Value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var when) ? when : default)).ToList();
    }

    public async Task UploadAsync(string file, string name, IProgress<double> progress, CancellationToken stop)
    {
        await using var data = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        long length = data.Length; // Na het versturen sluit .NET het bestand zelf.
        if (link.IsDav)
        {
            // Eerst onder een andere naam: wat er half staat, ziet er nooit uit als een back-up.
            var part = DavRoot + Uri.EscapeDataString(name + ".part");
            var body = new StreamContent(new Counted(data, progress)); body.Headers.ContentLength = length;
            (await SendAsync(HttpMethod.Put, part, body, stop)).Dispose();
            (await SendAsync(new("MOVE"), part, null, stop, r => { r.Headers.Add("Destination", DavRoot + Uri.EscapeDataString(name)); r.Headers.Add("Overwrite", "F"); })).Dispose();
        }
        else
        {
            string place;
            if (link.Kind == CloudKind.Google)
            {
                using var begin = await SendAsync(HttpMethod.Post, "https://www.googleapis.com/upload/drive/v3/files?uploadType=resumable", Json(new { name, mimeType = "application/octet-stream" }), stop);
                place = begin.Headers.Location?.AbsoluteUri ?? throw new InvalidDataException("Google gave no place for the backup.");
            }
            else
            {
                using var begin = await JsonAsync(HttpMethod.Post, $"{Graph}special/approot:/{Uri.EscapeDataString(name)}:/createUploadSession", Json(new Dictionary<string, object> { ["item"] = new Dictionary<string, object> { ["@microsoft.graph.conflictBehavior"] = "fail" } }), stop);
                place = begin.RootElement.GetProperty("uploadUrl").GetString()!;
            }
            if (!place.StartsWith("https://")) throw new InvalidDataException("The service gave an address without https.");
            var buffer = new byte[Piece];
            for (long at = 0; at < length;)
            {
                data.Position = at;
                int count = await data.ReadAtLeastAsync(buffer, buffer.Length, false, stop);
                for (int turn = 1; ; turn++)
                {
                    // Dit adres is zelf de sleutel; ons toegangsbewijs hoeft er niet bij.
                    using var put = new HttpRequestMessage(HttpMethod.Put, place) { Content = new ByteArrayContent(buffer, 0, count) };
                    put.Content.Headers.ContentRange = new(at, at + count - 1, length);
                    try
                    {
                        using var answer = await http.SendAsync(put, stop);
                        if (answer.IsSuccessStatusCode || (int)answer.StatusCode == 308) break;
                        if (turn == 5 || (int)answer.StatusCode < 500) await CheckAsync(answer);
                    }
                    catch (HttpRequestException) when (turn < 5) { }
                    await Task.Delay(1000 * turn, stop);
                }
                progress.Report((double)(at += count) / length);
            }
        }
        // Pas gelukt als het daar ook echt volledig staat.
        if ((await ListAsync(stop)).FirstOrDefault(f => f.Name == name)?.Size != length) throw new InvalidDataException("The backup did not arrive completely.");
    }

    private string PlaceOf(CloudFile file) => link.Kind switch
    {
        CloudKind.Google => $"{Drive}files/{Uri.EscapeDataString(file.Id)}", CloudKind.OneDrive => $"{Graph}items/{Uri.EscapeDataString(file.Id)}", _ => DavRoot + Uri.EscapeDataString(file.Id)
    };

    public async Task DownloadAsync(CloudFile file, string to, IProgress<double> progress, CancellationToken stop)
    {
        using var answer = await SendAsync(HttpMethod.Get, PlaceOf(file) + link.Kind switch { CloudKind.Google => "?alt=media", CloudKind.OneDrive => "/content", _ => "" }, null, stop, check: false);
        var body = answer;
        if ((int)answer.StatusCode is >= 300 and < 400 && answer.Headers.Location is { Scheme: "https" } next) body = await http.GetAsync(next, HttpCompletionOption.ResponseHeadersRead, stop); // Zonder ons toegangsbewijs.
        await CheckAsync(body);
        await using var from = new Counted(await body.Content.ReadAsStreamAsync(stop), progress, file.Size);
        await using var target = File.Create(to);
        await from.CopyToAsync(target, stop);
        if (target.Length != file.Size) throw new InvalidDataException("The backup did not arrive completely.");
    }

    public async Task DeleteAsync(CloudFile file, CancellationToken stop) => (await SendAsync(HttpMethod.Delete, PlaceOf(file), null, stop)).Dispose();

    /// <summary>Bij Google de toegang ook daar intrekken. Microsoft kent dat niet voor één programma; daar wijzen we de weg.</summary>
    public async Task RevokeAsync(CancellationToken stop)
    {
        if (link.Kind != CloudKind.Google) return;
        using var answer = await http.PostAsync("https://oauth2.googleapis.com/revoke", new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = link.Secret }), stop);
        await CheckAsync(answer);
    }

    private sealed class Counted(Stream inner, IProgress<double> progress, long total = 0) : Stream
    {
        private readonly long _total = total > 0 ? total : inner.CanSeek ? inner.Length : 0;
        private long _done;
        private int Count(int read) { _done += read; if (_total > 0) progress.Report(Math.Min(1, (double)_done / _total)); return read; }
        public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken stop = default) => Count(await inner.ReadAsync(buffer, stop));
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => _total; public override long Position { get => _done; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
    }
}

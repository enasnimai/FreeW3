using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TransparentBrowser;

public sealed class SavedLogin
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public string User { get; set; } = "";
    public string Password { get; set; } = "";
    public string Note { get; set; } = "";
    public DateTime Changed { get; set; } = DateTime.Now;

    [System.Text.Json.Serialization.JsonIgnore] public string Host => HostOf(Url);
    [System.Text.Json.Serialization.JsonIgnore] public string Key => $"{Host}\n{User}";
    public static string HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? Bare(u.IdnHost.ToLowerInvariant()) + (u.IsDefaultPort ? "" : ":" + u.Port) : "";
    private static string Bare(string host) => host.StartsWith("www.") ? host[4..] : host;
    public override string ToString() => $"{Host}  {User}"; // Nooit het wachtwoord: schermlezers en tests lezen dit.
}

/// <summary>Wat er gebeurt als je een lijst uit een andere browser naast de kluis legt.</summary>
public sealed record LoginCompare(List<SavedLogin> New, List<(SavedLogin Mine, SavedLogin Theirs)> Different, List<SavedLogin> OnlyMine, int Same, int Skipped);

/// <summary>De wachtwoordkluis. Staat versleuteld in wachtwoorden.dat, met het slot van FreeW3.</summary>
public sealed class PasswordBook
{
    public List<SavedLogin> Logins { get; set; } = new();
    private string _path = "";

    public static PasswordBook Load(string path)
    {
        // Anders dan bij andere bestanden: een onleesbare kluis blijft staan en wordt nooit door een lege vervangen.
        var book = File.Exists(path) ? JsonSerializer.Deserialize<PasswordBook>(Secrets.Unprotect(File.ReadAllBytes(path))) ?? new() : new();
        book._path = path;
        return book;
    }

    public void Save()
    {
        Logins.Sort((a, b) => string.Compare(a.ToString(), b.ToString(), StringComparison.CurrentCultureIgnoreCase));
        Secrets.Write(_path, Secrets.Protect(JsonSerializer.SerializeToUtf8Bytes(this)));
    }

    /// <summary>De aanmeldingen voor deze pagina: hetzelfde adres eerst, dan een hoger of lager adres van dezelfde site. Nooit op een lijkend adres, en nooit zonder https als ze met https bewaard is.</summary>
    public List<SavedLogin> For(string page)
    {
        if (!Uri.TryCreate(page, UriKind.Absolute, out var uri) || SavedLogin.HostOf(page) is not { Length: > 0 } here) return [];
        bool Related(string there) => there == here || !there.Contains(':') && !here.Contains(':') && (Under(here, there) || Under(there, here));
        return Logins.Where(l => l.Host.Length > 0 && Related(l.Host) && (uri.Scheme == "https" || l.Url.StartsWith("http:", StringComparison.OrdinalIgnoreCase))).OrderByDescending(l => l.Host == here).ToList();
    }

    /// <summary>"mail.voorbeeld.be" hoort onder "voorbeeld.be", maar niets hoort onder "co.uk" of een IP-adres.</summary>
    private static bool Under(string child, string parent) => child.EndsWith("." + parent, StringComparison.Ordinal) && Domains.Registrable(parent) == Domains.Registrable(child) && parent.Contains('.') && !System.Net.IPAddress.TryParse(child, out _);

    /// <returns>true als er iets veranderde.</returns>
    public bool Put(string url, string user, string password, string name = "")
    {
        var fresh = new SavedLogin { Url = new Uri(url).GetLeftPart(UriPartial.Authority) + "/", User = user, Password = password, Name = name };
        if (Logins.FirstOrDefault(l => l.Key == fresh.Key) is { } old)
        {
            if (old.Password == password) return false;
            (old.Password, old.Changed) = (password, DateTime.Now);
        }
        else Logins.Add(fresh);
        Save();
        return true;
    }

    // ---- Chrome, Edge, Firefox en Bitwarden ----

    public static List<List<string>> Csv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false, started = false;
        text = text.TrimStart('\uFEFF');
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted) { if (c != '"') cell.Append(c); else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; } else quoted = false; continue; }
            if (c == '"' && cell.Length == 0) { quoted = started = true; continue; }
            if (c == ',') { row.Add(cell.ToString()); cell.Clear(); started = true; continue; }
            if (c is '\r' or '\n') { if (started || cell.Length > 0) { row.Add(cell.ToString()); rows.Add(row); row = []; cell.Clear(); started = false; } continue; }
            cell.Append(c); started = true;
        }
        if (started || cell.Length > 0) { row.Add(cell.ToString()); rows.Add(row); }
        return rows;
    }

    public static List<SavedLogin> Read(string text, out int skipped)
    {
        skipped = 0;
        var rows = Csv(text);
        if (rows.Count == 0) throw new InvalidDataException("Dit bestand is leeg.");
        var head = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
        int Find(params string[] names) => names.Select(n => head.IndexOf(n)).FirstOrDefault(i => i >= 0, -1);
        int url = Find("url", "login_uri", "web site", "website"), user = Find("username", "login_username", "login", "user"), password = Find("password", "login_password"), name = Find("name", "title"), note = Find("note", "notes", "comments");
        if (url < 0 || password < 0) throw new InvalidDataException("Dit is geen wachtwoordenlijst uit Chrome, Edge, Firefox of Bitwarden.");
        var found = new List<SavedLogin>();
        foreach (var row in rows.Skip(1))
        {
            string At(int i) => i >= 0 && i < row.Count ? row[i] : "";
            // Bitwarden kan meer adressen in één vak zetten.
            var login = new SavedLogin { Url = At(url).Split(',')[0].Trim(), User = At(user), Password = At(password), Name = At(name), Note = At(note) };
            if (login.Host.Length == 0 || login.Password.Length == 0) skipped++; else found.Add(login);
        }
        return found.GroupBy(l => l.Key).Select(g => g.Last()).ToList();
    }

    public static string Write(IEnumerable<SavedLogin> logins)
    {
        static string Cell(string text) => text.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
        return "name,url,username,password,note\r\n" + string.Concat(logins.Select(l => string.Join(',', new[] { l.Name.Length > 0 ? l.Name : l.Host, l.Url, l.User, l.Password, l.Note }.Select(Cell)) + "\r\n"));
    }

    public LoginCompare Compare(IReadOnlyCollection<SavedLogin> theirs, int skipped)
    {
        var mine = Logins.GroupBy(l => l.Key).ToDictionary(g => g.Key, g => g.First());
        var different = theirs.Where(t => mine.TryGetValue(t.Key, out var m) && m.Password != t.Password).Select(t => (mine[t.Key], t)).ToList();
        var keys = theirs.Select(t => t.Key).ToHashSet();
        return new(theirs.Where(t => !mine.ContainsKey(t.Key)).ToList(), different, Logins.Where(l => !keys.Contains(l.Key)).ToList(), theirs.Count(t => mine.TryGetValue(t.Key, out var m) && m.Password == t.Password), skipped);
    }

    // ---- Hulp ----

    public static string Generate(int length = 20)
    {
        const string Lower = "abcdefghijkmnopqrstuvwxyz", Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ", Digits = "23456789", Signs = "!@#$%*-_=+?";
        while (true)
        {
            var password = RandomNumberGenerator.GetString(Lower + Upper + Digits + Signs, length);
            if (new[] { Lower, Upper, Digits, Signs }.All(set => password.Any(set.Contains))) return password; // Veel sites eisen van elk minstens één.
        }
    }

    public string Advice(SavedLogin login) => login.Password.Length < 10 ? "kort" : Logins.Any(l => l != login && l.Password == login.Password && l.Host != login.Host) ? "ook elders gebruikt" : "";
}

/// <summary>De scripts die in de pagina invullen en lezen. Alles staat er als JSON in, zodat een wachtwoord nooit code kan worden.</summary>
public static class LoginScript
{
    private const string Fields = """
        const seen = e => { const r = e.getBoundingClientRect(); return r.width > 0 && r.height > 0 && getComputedStyle(e).visibility !== 'hidden' && !e.disabled && !e.readOnly; };
        const all = [...document.querySelectorAll('input')].filter(seen);
        const secrets = all.filter(e => e.type === 'password');
        const active = document.activeElement;
        const secret = secrets.includes(active) ? active : secrets[0];
        const names = all.filter(e => ['text', 'email', 'tel', ''].includes(e.type) && !/search|zoek|captcha|otp|code/i.test(e.name + e.id + e.autocomplete));
        const near = secret ? names.filter(e => (!secret.form || e.form === secret.form) && (e.compareDocumentPosition(secret) & 4)) : names;
        const user = near.find(e => /username|email/i.test(e.autocomplete)) || (secret ? near[near.length - 1] : near.find(e => e.type === 'email' || /user|login|mail|gebruiker/i.test(e.name + e.id)));
        """;

    public static string Fill(string host, string user, string password, bool fresh) => $$"""
        (() => {
          const d = {{JsonSerializer.Serialize(new { host, user, password, fresh })}};
          if (location.host !== d.host) return 'adres';
          {{Fields}}
          const put = (e, v) => { e.focus(); Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(e, v); for (const t of ['input', 'change']) e.dispatchEvent(new Event(t, { bubbles: true })); };
          if (d.fresh) { if (!secret) return 'geen'; secrets.forEach(e => { if (!/current/i.test(e.autocomplete)) put(e, d.password); }); return 'ok'; }
          if (user && d.user) put(user, d.user);
          if (secret) put(secret, d.password);
          return secret ? 'ok' : user ? 'naam' : 'geen';
        })()
        """;

    public static string Take(string host) => $$"""
        (() => { if (location.host !== {{JsonSerializer.Serialize(host)}}) return null; {{Fields}} const full = secrets.filter(e => e.value); const p = full.find(e => /new/i.test(e.autocomplete)) || full[0]; return p ? { user: user ? user.value : '', password: p.value } : null; })()
        """;
}

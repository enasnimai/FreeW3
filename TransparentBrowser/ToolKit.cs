using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace TransparentBrowser;

/// <summary>Langs waar het verkeer van een hulpmiddel gaat.</summary>
public enum Reach
{
    None,   // Alleen deze pc of een berekening.
    Web,    // HTTPS, door de VPN als die aan staat.
    Direct  // Rechtstreeks: ping en dergelijke kunnen niet door de VPN van alleen deze browser.
}

public enum InputKind { Text, Password, Choice, Check }

public sealed record ToolInput(string Key, string Label, string Default = "", InputKind Kind = InputKind.Text, params string[] Choices);

public sealed record Tool(string Id, string Name, string Icon, string Info, Reach Reach, string[] Columns, ToolInput[] Inputs, Func<ToolRun, Task> Run)
{
    public string Chart { get; init; } = ""; // Eenheid van de grafiek, of leeg.
    public int[] OwnNames { get; init; } = [];     // Kolommen met namen van eigen toestellen of wifi.
    public int[] OwnAddresses { get; init; } = []; // Kolommen waar ook een publiek adres van jezelf is.
    public bool RunsAtOnce { get; init; }    // Zonder invoer meteen starten.
}

/// <summary>Een regel met resultaten; het venster volgt wijzigingen vanzelf.</summary>
public sealed class ToolRow(string[] cells) : INotifyPropertyChanged
{
    public string this[int index]
    {
        get => index < cells.Length ? cells[index] : "";
        set { cells[index] = value; PropertyChanged?.Invoke(this, new("Item[]")); }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
    public override string ToString() => string.Join("  ", cells.Where(c => c.Length > 0));
    public string ToTabs() => string.Join('\t', cells);
}

/// <summary>Wat een hulpmiddel van zijn venster krijgt. Alles loopt op de draad van het venster.</summary>
public sealed class ToolRun(IReadOnlyDictionary<string, string> inputs, VpnRoute? route, CancellationToken stop)
{
    public VpnRoute? Route => route;
    public CancellationToken Stop => stop;
    public Action<ToolRow> OnRow { get; init; } = _ => { };
    public Action<ToolRow> OnRemove { get; init; } = _ => { };
    public Action<string> OnStatus { get; init; } = _ => { };
    public Action<double?> OnPoint { get; init; } = _ => { };
    public Action<string> OnRequest { get; init; } = _ => { };
    public Func<Task<IpPlaces>>? Places { get; init; }
    public Func<string, CancellationToken, Task<string>>? BrowserText { get; init; }        // Opent een adres in de browser zelf.
    public Func<CancellationToken, Task<string[]>>? BrowserWebRtc { get; init; }

    public string this[string key] => inputs.TryGetValue(key, out var value) ? value.Trim() : "";
    public string Raw(string key) => inputs.GetValueOrDefault(key, "");
    public bool Is(string key) => this[key] == "True";
    public string Need(string key, string what) => this[key] is { Length: > 0 } value ? value : throw new FormatException($"Vul eerst {what} in.");

    public int Number(string key, int min, int max) =>
        int.TryParse(this[key], NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= min && n <= max ? n
            : throw new FormatException($"Gebruik een getal van {min} tot {max}.");

    public ToolRow Add(params string[] cells)
    {
        var row = new ToolRow(cells);
        OnRow(row);
        return row;
    }

    public void Remove(ToolRow row) => OnRemove(row);

    public void Say(string text) => OnStatus(text);

    public HttpClient Http(bool direct = false)
    {
        var http = VpnRoute.CreateHttpClient(direct ? null : route);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("FreeW3");
        return http;
    }

    public async Task<string> GetAsync(string url, bool direct = false)
    {
        OnRequest($"GET     {url}");
        using var http = Http(direct);
        return await http.GetStringAsync(url, stop);
    }

    /// <summary>Aanvaardt een naam, een adres of een volledige URL.</summary>
    public static string HostOf(string text)
    {
        text = text.Trim();
        if (text.Contains("://") && Uri.TryCreate(text, UriKind.Absolute, out var uri)) return uri.IdnHost.Trim('[', ']');
        if (IPAddress.TryParse(text.Trim('[', ']'), out var ip)) return ip.ToString();
        text = text.Split('/')[0].TrimEnd('.');
        return Uri.CheckHostName(text) is UriHostNameType.Dns ? new IdnMapping().GetAscii(text).ToLowerInvariant()
            : throw new FormatException($"'{text}' is geen geldige naam of geldig IP-adres.");
    }

    /// <summary>Zoekt een naam op via Windows. Met de VPN aan gebeurt dat niet: die vraag zou erbuiten gaan.</summary>
    public async Task<IPAddress> ResolveAsync(string host, bool alwaysDirect = false)
    {
        if (IPAddress.TryParse(host, out var ip)) return ip;
        if (route is not null && !alwaysDirect) throw new FormatException("Met de VPN aan heb je hier een IP-adres nodig: de naam opzoeken zou buiten de VPN om gaan.");
        try
        {
            var found = await Dns.GetHostAddressesAsync(host, stop);
            return found.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? found.First();
        }
        catch (SocketException) { throw new IOException($"{host} is niet gevonden in DNS."); }
    }
}

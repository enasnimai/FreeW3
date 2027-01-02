using System.Collections;
using System.Net;
using TransparentBrowser;

/// <summary>Een nagebootste dienst voor versleutelde DNS.</summary>
sealed class FakeDns : HttpMessageHandler, IEnumerable
{
    private readonly Dictionary<string, (string? Four, string? Six)> _names = [];
    public int Asked;
    public string Last = "", Lost = "";
    public bool Broken, Stall;
    public byte Life = 200;
    public int Hiccups; // Zoveel keer eerst een storing.
    public (string?, string?) this[string name] { set => _names[name] = value; }
    public IEnumerator GetEnumerator() => _names.GetEnumerator();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
    {
        Interlocked.Increment(ref Asked);
        Last = request.RequestUri!.ToString();
        if (Broken || Interlocked.Decrement(ref Hiccups) >= 0) return new(HttpStatusCode.ServiceUnavailable);
        var ask = await request.Content!.ReadAsByteArrayAsync(stop);
        int at = 12;
        var labels = new List<string>();
        while (ask[at] > 0) { labels.Add(System.Text.Encoding.ASCII.GetString(ask, at + 1, ask[at])); at += ask[at] + 1; }
        bool six = ask[at + 2] == 28;
        if (Lost == (six ? "AAAA" : "A")) return new(HttpStatusCode.BadGateway);
        bool known = _names.TryGetValue(string.Join('.', labels), out var found);
        var address = (six ? found.Six : found.Four) is { } text ? IPAddress.Parse(text).GetAddressBytes() : null;
        List<byte> answer = [0, 0, 0x81, (byte)(known ? 0x80 : 0x83), 0, 1, 0, (byte)(address is null ? 0 : 1), 0, 0, 0, 0, .. ask[12..(at + 5)]];
        if (address is not null) answer.AddRange([0xC0, 12, 0, (byte)(six ? 28 : 1), 0, 1, 0, 0, 0, Life, 0, (byte)address.Length, .. address]);
        var reply = new HttpResponseMessage(HttpStatusCode.OK) { Content = Stall ? new StreamContent(new Endless()) : new ByteArrayContent([.. answer]) };
        reply.Content.Headers.ContentType = new("application/dns-message");
        return reply;
    }
}

/// <summary>Begint te antwoorden en zwijgt dan.</summary>
sealed class Endless : MemoryStream
{
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken stop = default) { await Task.Delay(-1, stop); return 0; }
    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken stop) { await Task.Delay(-1, stop); return 0; }
    public override Task CopyToAsync(Stream to, int size, CancellationToken stop) => Task.Delay(-1, stop);
}

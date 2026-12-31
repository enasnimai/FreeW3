using System.Net;

/// <summary>Doet zich voor als een AI-dienst.</summary>
sealed class FakeAi : HttpMessageHandler
{
    public string Reply = "", Url = "", Auth = "", XKey = "", Body = "";
    public HttpStatusCode Code = HttpStatusCode.OK;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
    {
        Url = request.RequestUri!.ToString();
        Auth = request.Headers.Authorization?.ToString() ?? "";
        XKey = request.Headers.TryGetValues("x-api-key", out var key) ? key.Single() : "";
        Body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(stop);
        return new(Code) { Content = new StringContent(Reply) };
    }
}

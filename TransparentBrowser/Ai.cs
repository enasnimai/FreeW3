using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace TransparentBrowser;

/// <summary>Een AI-dienst die FreeW3 kent.</summary>
/// <param name="Web">De website, waar je met je eigen account werkt. Leeg: er is alleen een API.</param>
/// <param name="Fresh">Aan dit pad herkennen we een nieuwe, lege chat.</param>
/// <param name="Chat">Aan dit pad herkennen we een lopende chat.</param>
/// <param name="Api">Het beginadres van de API. Leeg: die is er niet.</param>
/// <param name="Keys">Waar je een sleutel maakt.</param>
public sealed record AiMaker(string Id, string Name, string Web, string Fresh, string Chat, string Api, string Keys)
{
    public static readonly AiMaker[] All =
    [
        new("claude", "Claude", "https://claude.ai/new", "^/(new)?$", @"^/chat/[\w-]+", "https://api.anthropic.com/v1", "https://platform.claude.com/settings/keys"),
        new("chatgpt", "ChatGPT", "https://chatgpt.com/", "^/$", @"^/c/[\w-]+", "https://api.openai.com/v1", "https://platform.openai.com/api-keys"),
        new("gemini", "Gemini", "https://gemini.google.com/app", @"^(/u/\d+)?/app/?$", @"^(/u/\d+)?/app/[\w-]+", "https://generativelanguage.googleapis.com/v1beta/openai", "https://aistudio.google.com/apikey"),
        new("copilot", "Copilot", "https://copilot.microsoft.com/", "^/(chats/?)?$", @"^/chats/[\w-]+", "", ""),
        new("mistral", "Mistral", "https://chat.mistral.ai/chat", "^/chat/?$", @"^/chat/[\w-]+", "https://api.mistral.ai/v1", "https://console.mistral.ai/api-keys"),
        new("grok", "Grok", "https://grok.com/", "^/$", @"^/(c|chat)/[\w-]+", "https://api.x.ai/v1", "https://console.x.ai/"),
        new(Own, "Own address", "", "", "", "", "")
    ];

    public const string Own = "own";
    public static AiMaker? Of(string id) => All.FirstOrDefault(m => m.Id == id);

    public bool IsHere(string? url) => Web.Length > 0 && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.Host == new Uri(Web).Host;
    public bool IsChat(string? url) => IsHere(url) && System.Text.RegularExpressions.Regex.IsMatch(new Uri(url!).AbsolutePath, Chat);
}

/// <summary>Een koppeling met een API: de sleutel, het model, de grenzen en wat er deze maand verbruikt is.</summary>
public sealed class AiLink
{
    public string Id { get; set; } = Guid.NewGuid().ToString("n");
    public string Maker { get; set; } = "";
    public string Name { get; set; } = "";
    public string Address { get; set; } = ""; // Alleen bij een eigen adres.
    public string Model { get; set; } = "";
    public string Key { get; set; } = "";

    /// <summary>Per maand. 0: geen grens.</summary>
    public int MaxQuestions { get; set; } = 200;
    public decimal MaxEuro { get; set; }
    /// <summary>Euro per miljoen tokens, zoals jij ze invulde.</summary>
    public decimal PriceIn { get; set; }
    public decimal PriceOut { get; set; }

    public string Month { get; set; } = "";
    public int Questions { get; set; }
    public long TokensIn { get; set; }
    public long TokensOut { get; set; }
    public decimal Euro { get; set; }

    /// <summary>Zoals het nu is. Wijzig je de koppeling terwijl een vraag loopt, dan geldt voor die vraag nog het oude.</summary>
    public AiLink Copy() => (AiLink)MemberwiseClone();

    [System.Text.Json.Serialization.JsonIgnore] public string Base => Maker == AiMaker.Own ? Address : AiMaker.Of(Maker)?.Api ?? "";
    [System.Text.Json.Serialization.JsonIgnore] public bool AtHome => Uri.TryCreate(Base, UriKind.Absolute, out var uri) && Firewall.IsLocal(uri.IdnHost);
}

/// <summary>De teller en de maandgrenzen.</summary>
public static class AiMeter
{
    /// <summary>Een nieuwe maand begint weer op nul.</summary>
    public static void Roll(AiLink link, DateTime now)
    {
        var month = now.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        if (link.Month == month) return;
        (link.Month, link.Questions, link.TokensIn, link.TokensOut, link.Euro) = (month, 0, 0, 0, 0);
    }

    public static decimal Cost(AiLink link, long tokensIn, long tokensOut) => (tokensIn * link.PriceIn + tokensOut * link.PriceOut) / 1_000_000m;

    /// <summary>Ruw en eerder te hoog dan te laag, voor als de dienst zelf niets meldt.</summary>
    public static long Guess(string text) => (text.Length + 2) / 3;

    /// <summary>Hoeveel van de strengste grens op is: 1 is alles.</summary>
    public static double Part(AiLink link) => Math.Max(link.MaxQuestions > 0 ? (double)link.Questions / link.MaxQuestions : 0, link.MaxEuro > 0 ? (double)(link.Euro / link.MaxEuro) : 0);

    private const int ShortestAnswer = 300;

    /// <summary>Hoe lang het antwoord mag worden om binnen het bedrag te blijven. Null: er is geen grens in euro.</summary>
    public static int? Room(AiLink link, long tokensIn)
    {
        if (link.MaxEuro <= 0) return null;
        var left = link.MaxEuro - link.Euro - Cost(link, tokensIn, 0);
        return left <= 0 ? 0 : link.PriceOut <= 0 ? null : (int)Math.Min(100_000, Math.Floor(left / link.PriceOut * 1_000_000m));
    }

    /// <returns>Waarom deze vraag niet meer mag; null als het nog kan.</returns>
    public static string? Refusal(AiLink link, long tokensIn) =>
        link.MaxQuestions > 0 && link.Questions >= link.MaxQuestions ? $"You have reached your limit of {link.MaxQuestions} questions this month for {link.Name}. Nothing was sent."
        : Room(link, tokensIn) < ShortestAnswer ? $"This question and its answer would pass your limit of € {link.MaxEuro:0.00} this month for {link.Name}. Nothing was sent."
        : null;

    public static string Text(AiLink link)
    {
        var parts = new List<string> { link.MaxQuestions > 0 ? $"{link.Questions} of {link.MaxQuestions} questions" : $"{link.Questions} {(link.Questions == 1 ? "question" : "questions")}" };
        if (link.PriceIn > 0 || link.PriceOut > 0 || link.MaxEuro > 0) parts.Add(link.MaxEuro > 0 ? $"about € {link.Euro:0.00} of € {link.MaxEuro:0.00}" : $"about € {link.Euro:0.00}");
        parts.Add($"{link.TokensIn + link.TokensOut:N0} tokens");
        return $"This month: {string.Join(", ", parts)}";
    }
}

/// <summary>De koppelingen, versleuteld bewaard. Zonder slot zijn er geen.</summary>
public sealed class AiBook(string path)
{
    public List<AiLink> Links { get; } = Secrets.Vault is null ? [] : Secrets.Load<List<AiLink>>(path, out _) ?? [];
    /// <summary>Koppelingen waar een vraag loopt: eentje tegelijk, anders gaan er samen meer over de grens dan je koos.
    /// Van het hele programma: na een ander slot is er een nieuw boek, maar de vraag loopt nog.</summary>
    public static HashSet<string> Waiting { get; } = [];
    public AiLink? Find(string id) => Links.FirstOrDefault(l => l.Id == id);

    public void Save()
    {
        if (Secrets.Vault is null) return;
        if (Links.Count == 0) { File.Delete(path); return; }
        Secrets.Write(path, Secrets.Protect(JsonSerializer.SerializeToUtf8Bytes(Links)));
    }
}

/// <summary>Waar een vraag naartoe gaat: een website, een koppeling, of (allebei leeg) een koppeling die er niet meer is.</summary>
public sealed record AiTarget(AiMaker? Site, AiLink? Link)
{
    public string Name => Site?.Name ?? Link?.Name ?? "";
}

/// <summary>Welke AI voor welke taak.</summary>
public static class AiChoice
{
    public const string None = "none";

    public static readonly (string Id, string Name)[] Tasks =
    [
        ("page", "Summarize a page"), ("source", "Explain source code"), ("security", "How secure is this site?"), ("traffic", "Network traffic and requests"),
        ("engine", "Engine traffic"), ("tools", "Network tools"), ("file", "Files in the editor")
    ];

    public static string Of(BrowserSettings settings, string task) => settings.AiTasks.TryGetValue(task, out var own) && own.Length > 0 ? own : settings.AiDefault;

    /// <summary>Een AI die je via haar website gebruikt, zonder sleutel.</summary>
    public static bool IsService(string id) => AiMaker.Of(id) is { Web.Length: > 0 };

    /// <returns>null: geen AI voor deze taak.</returns>
    public static AiTarget? Resolve(BrowserSettings settings, AiBook book, string task)
    {
        var id = Of(settings, task);
        if (id is None or "") return null;
        return AiMaker.Of(id) is { Web.Length: > 0 } site ? new(site, null) : new(null, book.Find(id));
    }

    /// <summary>Een koppeling verdwijnt: taken volgen weer de gewone keuze, en was dat zij zelf, dan is er geen AI meer.</summary>
    public static void Forget(BrowserSettings settings, string id)
    {
        foreach (var task in settings.AiTasks.Where(t => t.Value == id).Select(t => t.Key).ToList()) settings.AiTasks.Remove(task);
        if (settings.AiDefault == id) settings.AiDefault = None;
    }
}

public sealed record AiMessage(bool Mine, string Text);

/// <param name="Cut">Het antwoord is afgebroken omdat het te lang werd.</param>
public sealed record AiAnswer(string Text, long TokensIn, long TokensOut, bool Cut);

/// <summary>De dienst zelf zei nee. Zo'n vraag telt niet mee.</summary>
public sealed class AiRefusedException(string message) : Exception(message);

/// <summary>Praat met de API van een dienst. Die van Anthropic heeft een eigen vorm, alle andere die van OpenAI.</summary>
public sealed class AiClient(HttpClient http, AiLink given)
{
    private readonly AiLink link = given.Copy();
    private const int Largest = 8 * 1024 * 1024;
    private bool Anthropic => link.Maker == "claude";

    /// <summary>Kijkt een eigen adres na en maakt er de vorm van die we gebruiken. Zonder versleuteling mag alleen in huis.</summary>
    public static string CleanAddress(string text)
    {
        text = text.Trim();
        if (!text.Contains("://")) text = (Firewall.IsLocal(text.Split('/')[0].Split(':')[0]) ? "http://" : "https://") + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.Host.Length == 0 || uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            throw new FormatException("Use an address such as http://localhost:11434 or https://ai.example.com/v1.");
        if (uri.Scheme == "http" && !Firewall.IsLocal(uri.IdnHost)) throw new FormatException("Use https. Without encryption is only possible on this PC or your home network.");
        var path = uri.AbsolutePath.TrimEnd('/');
        foreach (var end in new[] { "/chat/completions", "/models" }) if (path.EndsWith(end, StringComparison.Ordinal)) path = path[..^end.Length];
        return uri.GetLeftPart(UriPartial.Authority) + (path.Length == 0 ? "/v1" : path);
    }

    private async Task<JsonDocument> SendAsync(HttpMethod method, string path, object? body, CancellationToken stop)
    {
        using var ask = new HttpRequestMessage(method, link.Base + path);
        if (body is not null) ask.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        if (Anthropic) { ask.Headers.TryAddWithoutValidation("x-api-key", link.Key); ask.Headers.Add("anthropic-version", "2023-06-01"); }
        else if (link.Key.Length > 0) ask.Headers.TryAddWithoutValidation("Authorization", $"Bearer {link.Key}");
        using var answer = await http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, stop);
        var data = await ReadAsync(answer.Content, stop);
        if (!answer.IsSuccessStatusCode) throw new AiRefusedException(Explain(answer.StatusCode, data));
        try { return JsonDocument.Parse(data); }
        catch (JsonException) { throw new InvalidDataException("The answer is not what an AI service sends. Check the address."); }
    }

    private static async Task<byte[]> ReadAsync(HttpContent content, CancellationToken stop)
    {
        await using var from = await content.ReadAsStreamAsync(stop);
        using var all = new MemoryStream();
        var part = new byte[16 * 1024];
        for (int n; (n = await from.ReadAsync(part, stop)) > 0;)
        {
            all.Write(part, 0, n);
            if (all.Length > Largest) throw new InvalidDataException("The answer is too large.");
        }
        return all.ToArray();
    }

    private string Explain(HttpStatusCode code, byte[] data)
    {
        var text = code switch
        {
            HttpStatusCode.Unauthorized => "The service does not accept this key.", HttpStatusCode.PaymentRequired => "There is no credit left at the service.",
            HttpStatusCode.Forbidden => "The service does not allow this.", HttpStatusCode.NotFound => "The service does not know this model or address.",
            HttpStatusCode.TooManyRequests => "The service says: too many questions, or no credit left.", HttpStatusCode.RequestEntityTooLarge => "The question is too long for this model.",
            >= HttpStatusCode.Moved and < HttpStatusCode.BadRequest => "The service refers to another address. FreeW3 does not send your key there.",
            >= HttpStatusCode.InternalServerError => $"The service has a problem ({(int)code}). Try again later.", _ => $"The service refuses this question ({(int)code})."
        };
        try
        {
            using var json = JsonDocument.Parse(data);
            var root = json.RootElement;
            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0) root = root[0]; // Zo doet Google het.
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var error))
            {
                var said = error.ValueKind == JsonValueKind.String ? error.GetString() : error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : "";
                said = string.Join(' ', (said ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                if (link.Key.Length > 0) said = said.Replace(link.Key, "[key]");
                if (said.Length > 300) said = said[..300] + "…";
                if (said.Length > 0) text += $" It says: {said}";
            }
        }
        catch (JsonException) { }
        return text;
    }

    public async Task<List<string>> ModelsAsync(CancellationToken stop)
    {
        using var json = await SendAsync(HttpMethod.Get, Anthropic ? "/models?limit=1000" : "/models", null, stop);
        if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) throw new InvalidDataException("The service does not say which models it has. Type the name yourself.");
        return data.EnumerateArray().Select(m => m.ValueKind == JsonValueKind.Object && m.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "")
            .Select(id => id.StartsWith("models/", StringComparison.Ordinal) ? id[7..] : id).Where(id => id.Length is > 0 and < 200).Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <param name="most">Hoogstens zoveel tokens in het antwoord.</param>
    public async Task<AiAnswer> AskAsync(IReadOnlyList<AiMessage> talk, CancellationToken stop, int? most = null)
    {
        var messages = talk.Select(m => new { role = m.Mine ? "user" : "assistant", content = m.Text }).ToList();
        var body = new Dictionary<string, object> { ["model"] = link.Model, ["messages"] = messages };
        if (Anthropic) body["max_tokens"] = Math.Min(8192, most ?? 8192);
        else
        {
            body["stream"] = false;
            // OpenAI kent alleen nog de nieuwe naam, de andere diensten de oude.
            if (most is { } limit) body[link.Maker == "chatgpt" ? "max_completion_tokens" : "max_tokens"] = limit;
        }
        using var json = await SendAsync(HttpMethod.Post, Anthropic ? "/messages" : "/chat/completions", body, stop);
        var root = json.RootElement;
        string text = "", end = "";
        long used = 0, made = 0;
        if (root.ValueKind == JsonValueKind.Object)
        {
            if (Anthropic)
            {
                if (root.TryGetProperty("content", out var content)) text = Join(content);
                end = Word(root, "stop_reason");
            }
            else if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0 && choices[0].ValueKind == JsonValueKind.Object)
            {
                if (choices[0].TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object)
                {
                    if (message.TryGetProperty("content", out var content)) text = Join(content);
                    if (text.Length == 0) text = Word(message, "refusal");
                }
                end = Word(choices[0], "finish_reason");
            }
            if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
            {
                if (Anthropic) (used, made) = (Number(usage, "input_tokens") + Number(usage, "cache_creation_input_tokens") + Number(usage, "cache_read_input_tokens"), Number(usage, "output_tokens"));
                else
                {
                    used = Number(usage, "prompt_tokens");
                    // Bij sommige diensten zit het denkwerk enkel in het totaal, en dat betaal je ook.
                    made = Math.Max(Number(usage, "completion_tokens"), Number(usage, "total_tokens") - used);
                }
            }
        }
        if (used == 0) used = talk.Sum(m => AiMeter.Guess(m.Text));
        if (made == 0) made = AiMeter.Guess(text);
        if (text.Trim().Length == 0) text = "(The service sent an empty answer.)";
        return new(text.Trim(), used, made, end is "length" or "max_tokens");
    }

    private static string Word(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
    private static long Number(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n) && n > 0 ? n : 0;

    private static string Join(JsonElement content) => content.ValueKind switch
    {
        JsonValueKind.String => content.GetString()!,
        JsonValueKind.Array => string.Concat(content.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.Object && Word(p, "type") == "text").Select(p => Word(p, "text"))),
        _ => ""
    };
}

/// <summary>Verdeelt een antwoord in gewone tekst en blokken code.</summary>
public static class AiText
{
    public sealed record Part(bool Code, string Text);

    public static List<Part> Split(string answer)
    {
        var parts = new List<Part>();
        var now = new StringBuilder();
        bool code = false;
        foreach (var line in answer.ReplaceLineEndings("\n").Split('\n'))
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal)) { Close(); code = !code; continue; }
            now.Append(line).Append('\n');
        }
        Close();
        return parts;

        void Close()
        {
            var text = now.ToString().Trim('\n');
            if (text.Trim().Length > 0) parts.Add(new(code, text));
            now.Clear();
        }
    }

    /// <summary>Vette stukken en code in een regel.</summary>
    public static IEnumerable<(string Text, bool Bold, bool Code)> Pieces(string line)
    {
        int from = 0;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(line, @"\*\*(?<b>[^*]+)\*\*|`(?<c>[^`]+)`"))
        {
            if (m.Index > from) yield return (line[from..m.Index], false, false);
            yield return m.Groups["b"].Success ? (m.Groups["b"].Value, true, false) : (m.Groups["c"].Value, false, true);
            from = m.Index + m.Length;
        }
        if (from < line.Length) yield return (line[from..], false, false);
    }
}

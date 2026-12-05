using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Japr.Core;

/// <summary>Talks to the Japr engine (engine/dictation_engine/app.py), directly or through Cloudflare.</summary>
public sealed class EngineBackend : IBackend
{
    readonly HttpClient _http;
    readonly string _base;
    readonly string? _token;
    readonly string? _cfId, _cfSecret;

    public EngineBackend(HttpClient http, string baseUrl, string? token, string? cfAccessId = null, string? cfAccessSecret = null)
    {
        _http = http;
        _base = baseUrl.Trim().TrimEnd('/');
        _token = string.IsNullOrWhiteSpace(token) ? null : token.Trim();
        _cfId = string.IsNullOrWhiteSpace(cfAccessId) ? null : cfAccessId.Trim();
        _cfSecret = string.IsNullOrWhiteSpace(cfAccessSecret) ? null : cfAccessSecret.Trim();
    }

    public string Describe => $"Spark engine at {_base}";

    HttpRequestMessage Req(HttpMethod m, string path, HttpContent? content = null)
    {
        var r = new HttpRequestMessage(m, _base + path) { Content = content };
        if (_token != null) r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        if (_cfId != null && _cfSecret != null)
        {
            r.Headers.TryAddWithoutValidation("CF-Access-Client-Id", _cfId);
            r.Headers.TryAddWithoutValidation("CF-Access-Client-Secret", _cfSecret);
        }
        return r;
    }

    async Task<string> Send(HttpRequestMessage req, CancellationToken ct = default)
    {
        using (req)
        {
            HttpResponseMessage res;
            try { res = await _http.SendAsync(req, ct); }
            catch (HttpRequestException e) { throw new BackendException($"Cannot reach the engine at {_base} ({e.Message})", null, e); }
            catch (TaskCanceledException e) when (!ct.IsCancellationRequested) { throw new BackendException("The engine timed out", null, e); }
            using (res)
            {
                var body = await res.Content.ReadAsStringAsync(ct);
                if (res.IsSuccessStatusCode)
                {
                    // Cloudflare Access returns its login page with 200 when the service token is missing.
                    if (body.TrimStart().StartsWith("<", StringComparison.Ordinal))
                        throw new BackendException("Got an HTML page instead of the engine. Is Cloudflare Access in front of it? Add the service token in Settings.");
                    return body;
                }
                var code = (int)res.StatusCode;
                var hint = code switch
                {
                    401 => "Wrong or missing engine token.",
                    403 => "Blocked by Cloudflare Access. Check the service token.",
                    413 => "Recording too large.",
                    429 => "Daily limit reached on this shared engine.",
                    502 => "The engine is up but a model server on the Spark failed.",
                    530 or 1033 => "Cloudflare tunnel is down. Is cloudflared running on the Spark?",
                    _ => "",
                };
                throw new BackendException($"Engine HTTP {code}. {hint} {Detail(body)}".Trim(), code);
            }
        }
    }

    static string Detail(string body)
    {
        try { return JsonDocument.Parse(body).RootElement.GetProperty("detail").ToString(); }
        catch { return OpenAiClient.Shorten(body); }
    }

    async Task<T> Get<T>(string path) => JsonSerializer.Deserialize<T>(await Send(Req(HttpMethod.Get, path)), Json.Options)!;

    Task<string> PostJson(string path, object body, HttpMethod? method = null) =>
        Send(Req(method ?? HttpMethod.Post, path, JsonContent.Create(body, options: Json.Options)));

    public async Task<string> CheckAsync(CancellationToken ct = default)
    {
        var health = await Send(Req(HttpMethod.Get, "/health"), ct);
        using var doc = JsonDocument.Parse(health);
        var version = doc.RootElement.TryGetProperty("version", out var v) ? v.ToString() : "?";
        // /health is open; prove the token works too. /v1/me also says who we are on a shared engine.
        try
        {
            using var me = JsonDocument.Parse(await Send(Req(HttpMethod.Get, "/v1/me"), ct));
            return $"Connected to engine {version}" + DescribeMe(me.RootElement);
        }
        catch (BackendException e) when (e.Status == 404)
        {
            await Send(Req(HttpMethod.Get, "/v1/styles"), ct); // engines before 0.2 have no /v1/me
            return $"Connected to engine {version}";
        }
    }

    internal static string DescribeMe(JsonElement me)
    {
        var name = me.TryGetProperty("name", out var n) ? n.GetString() : null;
        if (name is null or "owner") return "";
        var limit = me.TryGetProperty("daily_minutes", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetDouble() : 0;
        var used = me.TryGetProperty("used_minutes_today", out var u) && u.ValueKind == JsonValueKind.Number ? u.GetDouble() : 0;
        return limit > 0 ? $" as {name} · {used:0.#} of {limit:0.#} min used today" : $" as {name}";
    }

    MultipartFormDataContent Form(byte[] wav, DictationContext ctx)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(wav);
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(file, "file", "audio.wav");
        form.Add(new StringContent(JsonSerializer.Serialize(ctx, Json.Options)), "context");
        return form;
    }

    public async Task<DictationResult> DictateAsync(byte[] wav, DictationContext ctx, CancellationToken ct = default) =>
        JsonSerializer.Deserialize<DictationResult>(await Send(Req(HttpMethod.Post, "/v1/dictate", Form(wav, ctx)), ct), Json.Options)!;

    public async Task<DictationResult> CommandAsync(byte[] wav, DictationContext ctx, CancellationToken ct = default) =>
        JsonSerializer.Deserialize<DictationResult>(await Send(Req(HttpMethod.Post, "/v1/command", Form(wav, ctx)), ct), Json.Options)!;

    public Task<List<DictionaryEntry>> GetDictionaryAsync() => Get<List<DictionaryEntry>>("/v1/dictionary");
    public Task AddTermAsync(string term) => PostJson("/v1/dictionary", new { term });
    public Task RemoveTermAsync(string term) => Send(Req(HttpMethod.Delete, "/v1/dictionary/" + Uri.EscapeDataString(term)));
    public Task<Dictionary<string, string>> GetSnippetsAsync() => Get<Dictionary<string, string>>("/v1/snippets");
    public Task SetSnippetAsync(string cue, string text) => PostJson("/v1/snippets", new { cue, text });
    public Task RemoveSnippetAsync(string cue) => Send(Req(HttpMethod.Delete, "/v1/snippets/" + Uri.EscapeDataString(cue)));
    public Task<Dictionary<string, string>> GetStylesAsync() => Get<Dictionary<string, string>>("/v1/styles");
    public Task SetStyleAsync(string category, string style) => PostJson("/v1/styles", new { category, style }, HttpMethod.Put);

    public Task<List<HistoryItem>> GetHistoryAsync(string? query, int limit = 100) =>
        Get<List<HistoryItem>>($"/v1/history?limit={limit}" + (string.IsNullOrWhiteSpace(query) ? "" : "&q=" + Uri.EscapeDataString(query)));

    public Task ClearHistoryAsync() => Send(Req(HttpMethod.Delete, "/v1/history"));
    public Task<UsageStats> GetStatsAsync() => Get<UsageStats>("/v1/stats");

    public async Task<List<string>> LearnAsync(string original, string corrected)
    {
        var body = await PostJson("/v1/learn", new { original, corrected });
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("learned").EnumerateArray().Select(e => e.GetString() ?? "").ToList();
    }
}

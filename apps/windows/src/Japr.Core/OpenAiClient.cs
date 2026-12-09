using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Japr.Core;

/// <summary>Minimal OpenAI-compatible client: /audio/transcriptions and /chat/completions. Works with Groq, OpenAI,
/// OpenRouter, llama-server, the Spark's Parakeet server and any other compatible endpoint.</summary>
public sealed class OpenAiClient : ISpeechToText
{
    readonly HttpClient _http;
    readonly string _base;
    readonly string? _key;
    readonly IReadOnlyDictionary<string, string> _headers;
    bool _noTemperature;
    bool _noReasoningEffort;

    public OpenAiClient(HttpClient http, string baseUrl, string? apiKey, IReadOnlyDictionary<string, string>? headers = null)
    {
        _http = http;
        _base = Endpoint.Normalise(baseUrl);
        _key = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim();
        _headers = headers ?? new Dictionary<string, string>();
        // Local small models (Qwen3.5-based OpenWhispr, qwen3) think by default, which costs seconds per dictation.
        _noReasoningEffort = !Endpoint.IsLoopback(_base);
    }

    HttpRequestMessage Request(HttpMethod method, string path)
    {
        var req = new HttpRequestMessage(method, _base + path);
        if (_key != null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _key);
        foreach (var (k, v) in _headers) req.Headers.TryAddWithoutValidation(k, v);
        return req;
    }

    public async Task<(string Text, double Ms)> TranscribeAsync(byte[] wav, string model, string? language, CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(wav);
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(file, "file", "audio.wav");
        form.Add(new StringContent(model), "model");
        form.Add(new StringContent("json"), "response_format");
        if (!string.IsNullOrWhiteSpace(language)) form.Add(new StringContent(language), "language");

        using var req = Request(HttpMethod.Post, "/audio/transcriptions");
        req.Content = form;
        var sw = Stopwatch.StartNew();
        var body = await Send(req, "speech-to-text", ct);
        try
        {
            var text = JsonNode.Parse(body)?["text"]?.GetValue<string>() ?? "";
            return (text.Trim(), sw.Elapsed.TotalMilliseconds);
        }
        catch (JsonException)
        {
            return (body.Trim(), sw.Elapsed.TotalMilliseconds);
        }
    }

    public async Task<(string Text, double Ms)> ChatAsync(IEnumerable<ChatMessage> messages, string model, int maxTokens = 1024,
        CancellationToken ct = default)
    {
        var msgs = messages.Select(m => new { role = m.Role, content = m.Content }).ToArray();
        var sw = Stopwatch.StartNew();
        for (var attempt = 0; ; attempt++)
        {
            var payload = new Dictionary<string, object> { ["model"] = model, ["max_tokens"] = maxTokens, ["messages"] = msgs };
            if (!_noTemperature) payload["temperature"] = 0;
            if (!_noReasoningEffort) payload["reasoning_effort"] = "none";
            using var req = Request(HttpMethod.Post, "/chat/completions");
            req.Content = JsonContent.Create(payload);
            try
            {
                var body = await Send(req, "clean-up model", ct);
                var content = JsonNode.Parse(body)?["choices"]?[0]?["message"]?["content"]?.GetValue<string>() ?? "";
                return (TextRules.StripThink(content), sw.Elapsed.TotalMilliseconds);
            }
            // Some reasoning models reject temperature=0; retry once without it.
            catch (BackendException e) when (attempt < 2 && !_noTemperature && e.Status == 400 && e.Message.Contains("temperature", StringComparison.OrdinalIgnoreCase))
            {
                _noTemperature = true;
            }
            catch (BackendException e) when (attempt < 2 && !_noReasoningEffort && e.Status == 400 && e.Message.Contains("reasoning", StringComparison.OrdinalIgnoreCase))
            {
                _noReasoningEffort = true;
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException)
            {
                throw new BackendException($"clean-up model returned an unexpected response: {e.Message}", null, e);
            }
        }
    }

    public async Task<string> ListModelsAsync(CancellationToken ct = default)
    {
        using var req = Request(HttpMethod.Get, "/models");
        return await Send(req, "model list", ct);
    }

    async Task<string> Send(HttpRequestMessage req, string what, CancellationToken ct)
    {
        HttpResponseMessage res;
        try
        {
            res = await _http.SendAsync(req, ct);
        }
        catch (HttpRequestException e)
        {
            throw new BackendException($"{what}: cannot reach {_base} ({e.Message})", null, e);
        }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new BackendException($"{what}: timed out talking to {_base}", null, e);
        }
        using (res)
        {
            var body = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode)
                throw new BackendException($"{what}: HTTP {(int)res.StatusCode} {Shorten(body)}", (int)res.StatusCode);
            return body;
        }
    }

    internal static string Shorten(string s) => s.Length > 300 ? s[..300] + "…" : s;
}

public static class Endpoint
{
    /// <summary>Trims the trailing slash and swaps "localhost" for 127.0.0.1: on Windows, localhost tries IPv6 ::1 first and
    /// Ollama and llama-server listen on IPv4 only, which adds about 2 s to every request.</summary>
    public static string Normalise(string url)
    {
        url = url.Trim().TrimEnd('/');
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !u.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return url;
        return new UriBuilder(u) { Host = "127.0.0.1" }.Uri.ToString().TrimEnd('/');
    }

    public static bool IsLoopback(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.IsLoopback || u.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase));
}

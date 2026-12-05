using System.Text.Json;
using System.Text.Json.Serialization;

namespace Japr.Core;

/// <summary>What the user is typing into. Same fields as the engine's Context.</summary>
public sealed class DictationContext
{
    public string App { get; set; } = "";
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public string FieldText { get; set; } = "";
    public string SelectedText { get; set; } = "";
    public string? Language { get; set; }
    public string? Style { get; set; }
}

public sealed class DictationResult
{
    public string Text { get; set; } = "";
    public string Raw { get; set; } = "";
    public string Category { get; set; } = "other";
    public string Style { get; set; } = "casual";
    public string? Action { get; set; }
    public double SttMs { get; set; }
    public double LlmMs { get; set; }
    public bool UsedLlm { get; set; }
    public List<string> Snippets { get; set; } = new();
    public bool ReplaceSelection { get; set; }
}

public sealed class DictionaryEntry
{
    public string Term { get; set; } = "";
    public string Source { get; set; } = "manual";
}

public sealed class HistoryItem
{
    public long Id { get; set; }
    public double Ts { get; set; }
    public string Kind { get; set; } = "dictation";
    public string? App { get; set; }
    public string? Category { get; set; }
    public string? Raw { get; set; }
    public string? Clean { get; set; }
    public int Words { get; set; }
    public double? SttMs { get; set; }
    public double? LlmMs { get; set; }

    [JsonIgnore]
    public DateTime When => DateTimeOffset.FromUnixTimeMilliseconds((long)(Ts * 1000)).LocalDateTime;
}

public sealed class AppCount
{
    public string App { get; set; } = "";
    public int N { get; set; }
}

public sealed class UsageStats
{
    public int Dictations { get; set; }
    public int Words { get; set; }
    public double? AvgSttMs { get; set; }
    public double? AvgLlmMs { get; set; }
    public List<AppCount> TopApps { get; set; } = new();
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };
}

public sealed class BackendException : Exception
{
    public int? Status { get; }
    public BackendException(string message, int? status = null, Exception? inner = null) : base(message, inner) => Status = status;
}

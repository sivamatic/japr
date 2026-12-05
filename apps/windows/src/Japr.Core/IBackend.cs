namespace Japr.Core;

/// <summary>Everything the app needs from "the brain". Two implementations: the Spark engine over HTTP,
/// or direct BYOK calls to OpenAI-compatible providers with a local store.</summary>
public interface IBackend
{
    string Describe { get; }
    Task<string> CheckAsync(CancellationToken ct = default);
    Task<DictationResult> DictateAsync(byte[] wav, DictationContext ctx, CancellationToken ct = default);
    Task<DictationResult> CommandAsync(byte[] wav, DictationContext ctx, CancellationToken ct = default);
    Task<List<DictionaryEntry>> GetDictionaryAsync();
    Task AddTermAsync(string term);
    Task RemoveTermAsync(string term);
    Task<Dictionary<string, string>> GetSnippetsAsync();
    Task SetSnippetAsync(string cue, string text);
    Task RemoveSnippetAsync(string cue);
    Task<Dictionary<string, string>> GetStylesAsync();
    Task SetStyleAsync(string category, string style);
    Task<List<HistoryItem>> GetHistoryAsync(string? query, int limit = 100);
    Task ClearHistoryAsync();
    Task<UsageStats> GetStatsAsync();
    Task<List<string>> LearnAsync(string original, string corrected);
}
